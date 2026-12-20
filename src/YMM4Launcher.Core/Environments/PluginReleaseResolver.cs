using YMM4Launcher.Core.GitHub;
using YMM4Launcher.Core.Net;
using YMM4Launcher.Core.Plugins;

namespace YMM4Launcher.Core.Environments;

public sealed record ResolvedAsset(string Name, string Url, string? Sha256, bool SameVersion, string Version);

// 書き出したときと同じ版をGitHubのリリースから探す。消されていたら最新の版を使い、そのことを呼び出し元に伝える
public static class PluginReleaseResolver
{
    public static async Task<ResolvedAsset> ResolveAsync(GitHubClient client, EnvironmentPlugin plugin, CancellationToken cancellationToken = default)
    {
        if (plugin.Repository is null || !GitHubRepository.TryParse(plugin.Repository, out var repository))
        {
            throw new LauncherException($"GitHubのリポジトリが分かりません: {plugin.Name ?? plugin.Id}");
        }

        var releases = await client.GetReleasesAsync(repository, 100, cancellationToken).ConfigureAwait(false)
            ?? throw new LauncherException($"リポジトリが見つかりません: {repository.Url}");
        var published = releases.Where(release => !release.Draft).ToList();

        var exact = published.FirstOrDefault(release =>
            string.Equals(ReleaseSelector.NormalizeVersion(release.TagName), plugin.Version, StringComparison.OrdinalIgnoreCase));
        if (exact is not null && PickAsset(exact, plugin.AssetName) is { } exactAsset)
        {
            var sha = string.IsNullOrWhiteSpace(exactAsset.Digest) ? null : FileDownloader.NormalizeSha256(exactAsset.Digest);
            if (sha is not null && plugin.Sha256 is { Length: 64 } recorded && !string.Equals(sha, recorded, StringComparison.OrdinalIgnoreCase))
            {
                // 同じ版のファイルが差し替えられている。書き出し時のハッシュでは照合できないため、GitHubの値で照合する
                return new ResolvedAsset(exactAsset.Name, exactAsset.BrowserDownloadUrl, sha, false, ReleaseSelector.NormalizeVersion(exact.TagName));
            }

            return new ResolvedAsset(exactAsset.Name, exactAsset.BrowserDownloadUrl, sha ?? (plugin.Sha256 is { Length: 64 } ? plugin.Sha256 : null), true, ReleaseSelector.NormalizeVersion(exact.TagName));
        }

        var latest = ReleaseSelector.Select(published, null).Latest;
        if (latest?.Asset is null)
        {
            throw new LauncherException($"入れられるファイルがあるリリースが見つかりません: {repository.Url}");
        }

        var digest = string.IsNullOrWhiteSpace(latest.Asset.Digest) ? null : FileDownloader.NormalizeSha256(latest.Asset.Digest);
        return new ResolvedAsset(latest.Asset.Name, latest.Asset.BrowserDownloadUrl, digest, false, ReleaseSelector.NormalizeVersion(latest.Release.TagName));
    }

    private static GitHubAsset? PickAsset(GitHubRelease release, string? assetName)
    {
        if (assetName is not null)
        {
            var named = release.Assets.FirstOrDefault(asset => string.Equals(asset.Name, assetName, StringComparison.OrdinalIgnoreCase));
            if (named is not null)
            {
                return named;
            }
        }

        return AssetSelector.Select(release.Assets, asset => asset.Name);
    }
}
