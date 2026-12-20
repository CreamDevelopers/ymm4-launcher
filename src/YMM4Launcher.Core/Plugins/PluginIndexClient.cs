using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.Storage;

namespace YMM4Launcher.Core.Plugins;

public sealed record IndexCacheMetadata
{
    public string Url { get; init; } = "";

    public string? ETag { get; init; }

    public DateTimeOffset? LastModified { get; init; }

    public DateTimeOffset FetchedAt { get; init; }
}

public sealed record IndexFetchResult(PluginIndex Index, DateTimeOffset FetchedAt, bool FromCache, string? Warning);

public sealed class PluginIndexClient
{
    private readonly HttpClient httpClient;
    private readonly string cacheFile;
    private readonly string metadataFile;

    public PluginIndexClient(HttpClient httpClient, AppPaths paths)
    {
        this.httpClient = httpClient;
        cacheFile = paths.IndexCacheFile;
        metadataFile = paths.IndexCacheMetadataFile;
    }

    public static HttpClient CreateHttpClient(string userAgent)
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        return client;
    }

    // 変更がなければ304で本文を受け取らずに済むよう、前回のETagを送る。
    // 取得に失敗したときは、前回の一覧があればそれを返して警告を付ける
    public async Task<IndexFetchResult> FetchAsync(string url, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new LauncherException($"プラグイン一覧のURLが正しくありません: {url}。設定で確認してください。");
        }

        var metadata = await ReadMetadataAsync(cancellationToken).ConfigureAwait(false);
        var hasCache = metadata is not null && metadata.Url == url && File.Exists(cacheFile);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            if (hasCache && metadata!.ETag is { } etag && EntityTagHeaderValue.TryParse(etag, out var tag))
            {
                request.Headers.IfNoneMatch.Add(tag);
            }
            else if (hasCache && metadata!.LastModified is { } lastModified)
            {
                request.Headers.IfModifiedSince = lastModified;
            }

            using var response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotModified && hasCache)
            {
                var cached = await ReadCacheAsync(cancellationToken).ConfigureAwait(false);
                var refreshed = metadata! with { FetchedAt = DateTimeOffset.Now };
                await JsonFileStore.WriteAsync(metadataFile, refreshed, cancellationToken).ConfigureAwait(false);
                return new IndexFetchResult(cached, refreshed.FetchedAt, true, null);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new LauncherException($"プラグイン一覧を取得できませんでした（エラー {(int)response.StatusCode}）。");
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var index = Parse(json);
            Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
            var temporary = cacheFile + ".tmp";
            await File.WriteAllTextAsync(temporary, json, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, cacheFile, overwrite: true);

            var newMetadata = new IndexCacheMetadata
            {
                Url = url,
                ETag = response.Headers.ETag?.ToString(),
                LastModified = response.Content.Headers.LastModified,
                FetchedAt = DateTimeOffset.Now,
            };
            await JsonFileStore.WriteAsync(metadataFile, newMetadata, cancellationToken).ConfigureAwait(false);
            Log.Info($"プラグイン一覧を取得しました: {index.Plugins.Count} 件");
            return new IndexFetchResult(index, newMetadata.FetchedAt, false, null);
        }
        catch (Exception exception) when (hasCache && IsRecoverable(exception, cancellationToken))
        {
            Log.Warning("プラグイン一覧を取得できなかったため、前回の一覧を使います。", exception);
            var cached = await ReadCacheAsync(cancellationToken).ConfigureAwait(false);
            return new IndexFetchResult(cached, metadata!.FetchedAt, true, $"プラグイン一覧を取得できなかったため、{metadata.FetchedAt.ToLocalTime():yyyy/MM/dd HH:mm} に取得した一覧を表示しています。");
        }
        catch (HttpRequestException exception)
        {
            throw new LauncherException("プラグイン一覧を取得できませんでした。ネットワークの接続を確認してください。", exception);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LauncherException("プラグイン一覧の取得がタイムアウトしました。時間をおいてもう一度試してください。", exception);
        }
    }

    public async Task<IndexFetchResult?> LoadCachedAsync(string url, CancellationToken cancellationToken = default)
    {
        var metadata = await ReadMetadataAsync(cancellationToken).ConfigureAwait(false);
        if (metadata is null || metadata.Url != url || !File.Exists(cacheFile))
        {
            return null;
        }

        try
        {
            return new IndexFetchResult(await ReadCacheAsync(cancellationToken).ConfigureAwait(false), metadata.FetchedAt, true, null);
        }
        catch (LauncherException exception)
        {
            Log.Warning("保存しておいたプラグイン一覧を読めませんでした。", exception);
            return null;
        }
    }

    public static PluginIndex Parse(string json)
    {
        PluginIndex? index;
        try
        {
            index = JsonSerializer.Deserialize<PluginIndex>(json, JsonFileStore.Options);
        }
        catch (JsonException exception)
        {
            throw new LauncherException("プラグイン一覧の形式が正しくありません。設定のURLを確認してください。", exception);
        }

        if (index is null)
        {
            throw new LauncherException("プラグイン一覧が空です。設定のURLを確認してください。");
        }

        if (index.SchemaVersion > PluginIndex.CurrentSchemaVersion)
        {
            throw new LauncherException("プラグイン一覧の形式が新しく、このバージョンでは読めません。YMM4 Launcherを更新してください。");
        }

        // フォルダ名に使えないIDの項目は、インストール先が決められないため除く
        var valid = index.Plugins.Where(plugin => PluginSourceInfo.IsValidId(plugin.Id)).ToArray();
        if (valid.Length != index.Plugins.Count)
        {
            Log.Warning($"IDが正しくない項目を {index.Plugins.Count - valid.Length} 件除きました。");
        }

        return index with { Plugins = valid };
    }

    private static bool IsRecoverable(Exception exception, CancellationToken cancellationToken)
    {
        return exception is HttpRequestException or LauncherException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);
    }

    private async Task<IndexCacheMetadata?> ReadMetadataAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await JsonFileStore.ReadAsync<IndexCacheMetadata>(metadataFile, cancellationToken).ConfigureAwait(false);
        }
        catch (LauncherException exception)
        {
            Log.Warning("プラグイン一覧の取得記録を読めませんでした。", exception);
            return null;
        }
    }

    private async Task<PluginIndex> ReadCacheAsync(CancellationToken cancellationToken)
    {
        return Parse(await File.ReadAllTextAsync(cacheFile, cancellationToken).ConfigureAwait(false));
    }
}
