using YMM4Launcher.Core;
using YMM4Launcher.Core.GitHub;
using YMM4Launcher.Core.Plugins;

namespace IndexBuilder.Tests;

public class IndexGeneratorTests
{
    private const string GoodHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public void 正式版はアセット付きのものを選びymmeを優先する()
    {
        GitHubRelease[] releases =
        [
            Release("v1.2.0", day: 3, assets: [Asset(1, "source.txt")]),
            Release("v1.1.0", day: 2, assets: [Asset(2, "Plugin.dll"), Asset(3, "Plugin.zip"), Asset(4, "Plugin.ymme")]),
            Release("v1.0.0", day: 1, assets: [Asset(5, "Plugin.ymme")]),
            Release("v2.0.0-draft", day: 4, draft: true, assets: [Asset(6, "Plugin.ymme")]),
        ];

        var selection = ReleaseSelector.Select(releases, null);

        Assert.Equal("v1.1.0", selection.Latest!.Release.TagName);
        Assert.Equal("Plugin.ymme", selection.Latest.Asset!.Name);
        Assert.Null(selection.Prerelease);
    }

    [Fact]
    public void プレリリースは正式版より新しいときだけ選ぶ()
    {
        var newer = ReleaseSelector.Select(
            [Release("v1.0.0", 1, assets: [Asset(1, "a.zip")]), Release("v1.1.0-beta", 2, prerelease: true, assets: [Asset(2, "a.zip")])], null);
        Assert.Equal("v1.1.0-beta", newer.Prerelease!.Release.TagName);

        var older = ReleaseSelector.Select(
            [Release("v1.0.0", 2, assets: [Asset(1, "a.zip")]), Release("v1.0.0-beta", 1, prerelease: true, assets: [Asset(2, "a.zip")])], null);
        Assert.Null(older.Prerelease);

        var onlyPreview = ReleaseSelector.Select([Release("v0.1.0-alpha", 1, prerelease: true, assets: [Asset(1, "a.ymme")])], null);
        Assert.Null(onlyPreview.Latest);
        Assert.NotNull(onlyPreview.Prerelease);
    }

    [Fact]
    public void アセット名の指定があればそれに合うものから選ぶ()
    {
        var selection = ReleaseSelector.Select(
            [Release("1.0", 1, assets: [Asset(1, "Plugin-arm64.zip"), Asset(2, "Plugin-x64.zip")])], "*-x64.zip");
        Assert.Equal("Plugin-x64.zip", selection.Latest!.Asset!.Name);
    }

    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("V2.0", "2.0")]
    [InlineData("version1", "version1")]
    [InlineData(" 1.0 ", "1.0")]
    [InlineData("v", "v")]
    public void バージョンの先頭のvを取り除く(string tag, string expected)
    {
        Assert.Equal(expected, ReleaseSelector.NormalizeVersion(tag));
    }

    [Fact]
    public async Task 一覧を作りハッシュをキャッシュする()
    {
        var source = new FakeReleaseSource
        {
            ["owner/plugin"] = [Release("v1.0.0", 1, assets: [Asset(10, "Plugin.ymme", digest: "sha256:" + GoodHash)])],
        };
        var hasher = new FakeHasher { [10] = GoodHash };
        var cache = AssetHashCache.Empty();
        var generator = new IndexGenerator(source, hasher, cache, 2);
        Candidate[] candidates = [GitHubCandidate("owner", "plugin"), BoothCandidate()];

        var first = await generator.GenerateAsync(candidates, null, DateTimeOffset.UnixEpoch, TestContext.Current.CancellationToken);
        var second = await generator.GenerateAsync(candidates, null, DateTimeOffset.UnixEpoch, TestContext.Current.CancellationToken);

        Assert.Equal(1, hasher.Calls);
        Assert.Equal(0, first.FailedRepositories);
        Assert.Equal(first.Index.Plugins, second.Index.Plugins, new EntryComparer());
        var plugin = first.Index.Plugins.Single(entry => entry.Id == "owner.plugin");
        Assert.Equal("1.0.0", plugin.Latest!.Version);
        Assert.Equal(GoodHash, plugin.Latest.Asset!.Sha256);
        Assert.Equal("https://github.com/owner/plugin", plugin.Repository);
        var booth = first.Index.Plugins.Single(entry => entry.Source == PluginSource.Booth);
        Assert.Null(booth.Repository);
        Assert.Null(booth.Latest);
    }

    [Fact]
    public async Task GitHubの記録とハッシュが違うアセットは載せない()
    {
        var source = new FakeReleaseSource
        {
            ["owner/plugin"] = [Release("v1.0.0", 1, assets: [Asset(10, "Plugin.ymme", digest: "sha256:" + new string('b', 64))])],
        };
        var generator = new IndexGenerator(source, new FakeHasher { [10] = GoodHash }, AssetHashCache.Empty(), 1);

        var result = await generator.GenerateAsync([GitHubCandidate("owner", "plugin")], null, DateTimeOffset.UnixEpoch, TestContext.Current.CancellationToken);

        var plugin = Assert.Single(result.Index.Plugins);
        Assert.NotNull(plugin.Latest);
        Assert.Null(plugin.Latest.Asset);
    }

    [Fact]
    public async Task 取得に失敗したら前回の値を使い失敗として数える()
    {
        var source = new FakeReleaseSource { Failing = { "owner/plugin" } };
        var previousRelease = new PluginRelease { Version = "0.9", Asset = new PluginAsset { Name = "a.ymme", Url = "https://example.com/a.ymme", Sha256 = GoodHash } };
        var previous = new PluginIndex
        {
            Plugins = [new PluginEntry { Id = "owner.plugin", Name = "古い名前", Latest = previousRelease }],
        };
        var generator = new IndexGenerator(source, new FakeHasher(), AssetHashCache.Empty(), 1);

        var result = await generator.GenerateAsync([GitHubCandidate("owner", "plugin")], previous, DateTimeOffset.UnixEpoch, TestContext.Current.CancellationToken);

        Assert.Equal(1, result.FailedRepositories);
        var plugin = Assert.Single(result.Index.Plugins);
        Assert.Equal("plugin", plugin.Name);
        Assert.Equal(previousRelease, plugin.Latest);
    }

    [Fact]
    public async Task 消えたリポジトリは最新版なしで残す()
    {
        var generator = new IndexGenerator(new FakeReleaseSource(), new FakeHasher(), AssetHashCache.Empty(), 1);

        var result = await generator.GenerateAsync([GitHubCandidate("gone", "repo")], null, DateTimeOffset.UnixEpoch, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.FailedRepositories);
        Assert.Null(Assert.Single(result.Index.Plugins).Latest);
    }

    [Fact]
    public async Task 利用上限に達したら全体を止める()
    {
        var source = new FakeReleaseSource { RateLimited = true };
        var generator = new IndexGenerator(source, new FakeHasher(), AssetHashCache.Empty(), 1);

        await Assert.ThrowsAsync<GitHubRateLimitException>(() =>
            generator.GenerateAsync([GitHubCandidate("owner", "plugin")], null, DateTimeOffset.UnixEpoch, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task キャッシュは保存と読み込みで使わなかった分を捨てる()
    {
        var directory = Directory.CreateTempSubdirectory("ymm4launcher-test-");
        try
        {
            var path = Path.Combine(directory.FullName, "cache", "assets.json");
            var cache = AssetHashCache.Empty();
            var used = Asset(1, "a.ymme");
            cache.Set(used, GoodHash);
            await cache.SaveAsync(path, TestContext.Current.CancellationToken);

            var loaded = await AssetHashCache.LoadAsync(path, TestContext.Current.CancellationToken);
            Assert.True(loaded.TryGet(used, out var hash));
            Assert.Equal(GoodHash, hash);
            Assert.False(loaded.TryGet(used with { Size = used.Size + 1 }, out _));

            var reloaded = await AssetHashCache.LoadAsync(path, TestContext.Current.CancellationToken);
            await reloaded.SaveAsync(path, TestContext.Current.CancellationToken);
            Assert.Equal(0, (await AssetHashCache.LoadAsync(path, TestContext.Current.CancellationToken)).Count);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static Candidate GitHubCandidate(string owner, string name)
    {
        var repository = new GitHubRepository(owner, name);
        return new Candidate
        {
            Key = "github:" + repository.Key,
            Id = repository.Id,
            Name = name,
            Source = PluginSource.Github,
            PageUrl = repository.Url,
            Repository = repository,
        };
    }

    private static Candidate BoothCandidate() => new()
    {
        Key = "url:https://a.booth.pm/items/1",
        Id = "booth.1",
        Name = "ブース",
        Source = PluginSource.Booth,
        PageUrl = "https://a.booth.pm/items/1",
    };

    private static GitHubRelease Release(string tag, int day, bool prerelease = false, bool draft = false, GitHubAsset[]? assets = null) => new()
    {
        TagName = tag,
        Prerelease = prerelease,
        Draft = draft,
        PublishedAt = DateTimeOffset.UnixEpoch.AddDays(day),
        Assets = assets ?? [],
    };

    private static GitHubAsset Asset(long id, string name, string? digest = null) => new()
    {
        Id = id,
        Name = name,
        Size = 100,
        BrowserDownloadUrl = $"https://github.com/owner/plugin/releases/download/v/{name}",
        UpdatedAt = DateTimeOffset.UnixEpoch,
        Digest = digest,
    };

    private sealed class FakeReleaseSource : Dictionary<string, GitHubRelease[]>, IReleaseSource
    {
        public HashSet<string> Failing { get; } = [];

        public bool RateLimited { get; init; }

        public Task<IReadOnlyList<GitHubRelease>?> GetReleasesAsync(GitHubRepository repository, CancellationToken cancellationToken)
        {
            if (RateLimited)
            {
                throw new GitHubRateLimitException(null);
            }

            if (Failing.Contains(repository.Key))
            {
                throw new GitHubApiException("失敗", System.Net.HttpStatusCode.BadGateway);
            }

            return Task.FromResult<IReadOnlyList<GitHubRelease>?>(TryGetValue(repository.Key, out var releases) ? releases : null);
        }
    }

    private sealed class FakeHasher : Dictionary<long, string>, IAssetHasher
    {
        public int Calls { get; private set; }

        public Task<string> ComputeSha256Async(GitHubAsset asset, CancellationToken cancellationToken)
        {
            Calls++;
            return TryGetValue(asset.Id, out var hash)
                ? Task.FromResult(hash)
                : throw new LauncherException("ダウンロードできませんでした");
        }
    }

    private sealed class EntryComparer : IEqualityComparer<PluginEntry>
    {
        public bool Equals(PluginEntry? x, PluginEntry? y) => x?.Id == y?.Id && x?.Latest == y?.Latest;

        public int GetHashCode(PluginEntry obj) => obj.Id.GetHashCode(StringComparison.Ordinal);
    }
}
