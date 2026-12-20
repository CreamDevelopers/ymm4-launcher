using IndexBuilder.Sources;
using YMM4Launcher.Core;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.GitHub;
using YMM4Launcher.Core.Net;
using YMM4Launcher.Core.Plugins;

namespace IndexBuilder;

internal interface IReleaseSource
{
    Task<IReadOnlyList<GitHubRelease>?> GetReleasesAsync(GitHubRepository repository, CancellationToken cancellationToken);
}

internal interface IAssetHasher
{
    Task<string> ComputeSha256Async(GitHubAsset asset, CancellationToken cancellationToken);
}

internal sealed class GitHubReleaseSource(GitHubClient client) : IReleaseSource
{
    public Task<IReadOnlyList<GitHubRelease>?> GetReleasesAsync(GitHubRepository repository, CancellationToken cancellationToken)
        => client.GetReleasesAsync(repository, 30, cancellationToken);
}

internal sealed class DownloadingAssetHasher(FileDownloader downloader, long maxBytes) : IAssetHasher
{
    public async Task<string> ComputeSha256Async(GitHubAsset asset, CancellationToken cancellationToken)
    {
        var result = await downloader.DownloadAsync(asset.BrowserDownloadUrl, Stream.Null, maxBytes, null, cancellationToken).ConfigureAwait(false);
        if (asset.Size > 0 && result.Size != asset.Size)
        {
            throw new LauncherException($"ダウンロードしたサイズ（{result.Size}）がGitHubの記録（{asset.Size}）と違います。");
        }

        return result.Sha256;
    }
}

internal sealed record GeneratorResult(PluginIndex Index, int FailedRepositories, int GitHubRepositories);

internal sealed class IndexGenerator
{
    private readonly IReleaseSource releases;
    private readonly IAssetHasher hasher;
    private readonly AssetHashCache cache;
    private readonly int concurrency;

    public IndexGenerator(IReleaseSource releases, IAssetHasher hasher, AssetHashCache cache, int concurrency)
    {
        this.releases = releases;
        this.hasher = hasher;
        this.cache = cache;
        this.concurrency = Math.Max(1, concurrency);
    }

    public async Task<GeneratorResult> GenerateAsync(
        IReadOnlyList<Candidate> candidates,
        PluginIndex? previous,
        DateTimeOffset generatedAt,
        CancellationToken cancellationToken)
    {
        var previousById = previous?.Plugins
            .GroupBy(plugin => plugin.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase)
            ?? new Dictionary<string, PluginEntry>(StringComparer.OrdinalIgnoreCase);

        var entries = new PluginEntry[candidates.Count];
        var failed = 0;
        using var gate = new SemaphoreSlim(concurrency);
        var tasks = candidates.Select(async (candidate, index) =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var (entry, ok) = await BuildEntryAsync(candidate, previousById, cancellationToken).ConfigureAwait(false);
                entries[index] = entry;
                if (!ok)
                {
                    Interlocked.Increment(ref failed);
                }
            }
            finally
            {
                gate.Release();
            }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);

        var index = new PluginIndex
        {
            GeneratedAt = generatedAt,
            Plugins = entries.OrderBy(entry => entry.Id, StringComparer.Ordinal).ToArray(),
        };
        return new GeneratorResult(index, failed, candidates.Count(candidate => candidate.Repository is not null));
    }

    private async Task<(PluginEntry Entry, bool Ok)> BuildEntryAsync(
        Candidate candidate,
        IReadOnlyDictionary<string, PluginEntry> previousById,
        CancellationToken cancellationToken)
    {
        var entry = new PluginEntry
        {
            Id = candidate.Id,
            Name = candidate.Name,
            Author = candidate.Author,
            AuthorUrl = candidate.AuthorUrl,
            Description = candidate.Description,
            Types = candidate.Types.ToArray(),
            Source = candidate.Source,
            PageUrl = candidate.PageUrl,
            Repository = candidate.Repository?.Url,
            Ymm4 = candidate.Ymm4,
        };

        if (candidate.Repository is not { } repository)
        {
            return (entry, true);
        }

        try
        {
            var list = await releases.GetReleasesAsync(repository, cancellationToken).ConfigureAwait(false);
            if (list is null)
            {
                Log.Warning($"リポジトリが見つかりません: {repository.Url}");
                return (entry, true);
            }

            var selection = ReleaseSelector.Select(list, candidate.AssetPattern);
            return (entry with
            {
                Latest = await ToPluginReleaseAsync(selection.Latest, cancellationToken).ConfigureAwait(false),
                Prerelease = await ToPluginReleaseAsync(selection.Prerelease, cancellationToken).ConfigureAwait(false),
            }, true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (GitHubRateLimitException)
        {
            throw;
        }
        catch (Exception exception) when (exception is LauncherException or HttpRequestException or IOException)
        {
            // 一時的な失敗で一覧から最新版が消えないよう、前回の一覧の値を使う
            if (previousById.TryGetValue(candidate.Id, out var old))
            {
                Log.Warning($"{repository.Url} のリリースを取得できなかったため前回の値を使います: {exception.Message}");
                return (entry with { Latest = old.Latest, Prerelease = old.Prerelease }, false);
            }

            Log.Warning($"{repository.Url} のリリースを取得できませんでした: {exception.Message}");
            return (entry, false);
        }
    }

    private async Task<PluginRelease?> ToPluginReleaseAsync(SelectedRelease? selected, CancellationToken cancellationToken)
    {
        if (selected is null)
        {
            return null;
        }

        return new PluginRelease
        {
            Version = ReleaseSelector.NormalizeVersion(selected.Release.TagName),
            PublishedAt = selected.Release.PublishedAt,
            Prerelease = selected.Release.Prerelease,
            Asset = selected.Asset is null ? null : await ToPluginAssetAsync(selected.Asset, cancellationToken).ConfigureAwait(false),
        };
    }

    private async Task<PluginAsset?> ToPluginAssetAsync(GitHubAsset asset, CancellationToken cancellationToken)
    {
        if (!cache.TryGet(asset, out var sha256))
        {
            Log.Info($"ハッシュを計算します: {asset.BrowserDownloadUrl}");
            sha256 = await hasher.ComputeSha256Async(asset, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(asset.Digest) && FileDownloader.NormalizeSha256(asset.Digest) != sha256)
            {
                // GitHubの記録と合わないファイルは配らない
                Log.Warning($"SHA-256がGitHubの記録と一致しないため、アセットを載せません: {asset.BrowserDownloadUrl}");
                return null;
            }

            cache.Set(asset, sha256);
        }

        return new PluginAsset
        {
            Name = asset.Name,
            Url = asset.BrowserDownloadUrl,
            Sha256 = sha256,
            Size = asset.Size,
        };
    }
}
