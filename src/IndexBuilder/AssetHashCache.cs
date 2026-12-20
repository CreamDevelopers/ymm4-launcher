using System.Collections.Concurrent;
using YMM4Launcher.Core.GitHub;
using YMM4Launcher.Core.Storage;

namespace IndexBuilder;

internal sealed record CachedHash
{
    public string Url { get; init; } = "";

    public long Size { get; init; }

    public DateTimeOffset? UpdatedAt { get; init; }

    public string Sha256 { get; init; } = "";
}

internal sealed record AssetHashCacheFile
{
    public int SchemaVersion { get; init; } = 1;

    public Dictionary<string, CachedHash> Assets { get; init; } = [];
}

// 同じアセットを毎回ダウンロードしないよう、アセットIDと更新日時とサイズが同じならハッシュを使い回す
internal sealed class AssetHashCache
{
    private readonly ConcurrentDictionary<string, CachedHash> entries;
    private readonly ConcurrentDictionary<string, byte> used = new();

    private AssetHashCache(IEnumerable<KeyValuePair<string, CachedHash>> entries)
    {
        this.entries = new ConcurrentDictionary<string, CachedHash>(entries);
    }

    public int Count => entries.Count;

    public static AssetHashCache Empty() => new([]);

    public static async Task<AssetHashCache> LoadAsync(string path, CancellationToken cancellationToken)
    {
        var file = await JsonFileStore.ReadAsync<AssetHashCacheFile>(path, cancellationToken).ConfigureAwait(false);
        return new AssetHashCache(file?.Assets ?? []);
    }

    public bool TryGet(GitHubAsset asset, out string sha256)
    {
        var key = Key(asset);
        if (entries.TryGetValue(key, out var cached)
            && cached.Size == asset.Size
            && cached.UpdatedAt == asset.UpdatedAt
            && string.Equals(cached.Url, asset.BrowserDownloadUrl, StringComparison.Ordinal))
        {
            used[key] = 0;
            sha256 = cached.Sha256;
            return true;
        }

        sha256 = "";
        return false;
    }

    public void Set(GitHubAsset asset, string sha256)
    {
        var key = Key(asset);
        entries[key] = new CachedHash { Url = asset.BrowserDownloadUrl, Size = asset.Size, UpdatedAt = asset.UpdatedAt, Sha256 = sha256 };
        used[key] = 0;
    }

    // 今回の一覧で使わなかったものは捨て、キャッシュが増え続けないようにする
    public async Task SaveAsync(string path, CancellationToken cancellationToken)
    {
        var assets = entries
            .Where(pair => used.ContainsKey(pair.Key))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        await JsonFileStore.WriteAsync(path, new AssetHashCacheFile { Assets = assets }, cancellationToken).ConfigureAwait(false);
    }

    private static string Key(GitHubAsset asset) => asset.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
