using System.Text.Json;
using IndexBuilder;
using IndexBuilder.Sources;
using YMM4Launcher.Core;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.GitHub;
using YMM4Launcher.Core.Net;
using YMM4Launcher.Core.Plugins;
using YMM4Launcher.Core.Storage;

const string UserAgent = "YMM4Launcher-IndexBuilder (+https://github.com/CreamDevelopers/ymm4-launcher)";

BuilderOptions options;
try
{
    options = BuilderOptions.Parse(args);
}
catch (ArgumentException exception)
{
    Console.Error.WriteLine(exception.Message);
    Console.Error.WriteLine(BuilderOptions.Usage);
    return 2;
}

if (options.ShowHelp)
{
    Console.WriteLine(BuilderOptions.Usage);
    return 0;
}

Log.Sink = (level, message) =>
{
    var writer = level >= LogLevel.Warning ? Console.Error : Console.Out;
    var prefix = level switch
    {
        LogLevel.Warning => "::warning::",
        LogLevel.Error => "::error::",
        _ => "",
    };
    writer.WriteLine(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" ? prefix + message : $"[{level}] {message}");
};

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

try
{
    var token = Environment.GetEnvironmentVariable("GITHUB_TOKEN") ?? Environment.GetEnvironmentVariable("GH_TOKEN");
    if (string.IsNullOrWhiteSpace(token))
    {
        Log.Warning("GITHUB_TOKEN がないため、GitHubのAPIの利用回数の上限が低くなります。");
    }

    using var apiHttp = GitHubClient.CreateHttpClient(UserAgent);
    using var downloadHttp = FileDownloader.CreateHttpClient(UserAgent);
    var gitHub = new GitHubClient(apiHttp, token);
    var cancellationToken = cancellation.Token;

    var manjubox = await Manjubox.FetchAsync(downloadHttp, options.ManjuboxUrl, cancellationToken);
    Log.Info($"manjubox: {manjubox.Count} 件");

    IReadOnlyList<GitHubRepositoryInfo> topic = string.IsNullOrWhiteSpace(options.Topic)
        ? []
        : await gitHub.SearchRepositoriesByTopicAsync(options.Topic, cancellationToken);
    Log.Info($"Topic {options.Topic}: {topic.Count} 件");

    var overrides = await Overrides.LoadAsync(options.OverridesPath, cancellationToken);
    Log.Info($"overrides.yml: {overrides.Plugins.Count} 件");

    var candidates = Catalog.Build(manjubox, topic, overrides);
    Log.Info($"まとめた結果: {candidates.Count} 件（GitHub {candidates.Count(candidate => candidate.Repository is not null)} 件）");

    var previous = await LoadPreviousAsync(downloadHttp, options.Previous, cancellationToken);
    var cache = await AssetHashCache.LoadAsync(options.CachePath, cancellationToken);
    Log.Info($"ハッシュのキャッシュ: {cache.Count} 件");

    var hasher = new DownloadingAssetHasher(new FileDownloader(downloadHttp), options.MaxAssetBytes);
    var generator = new IndexGenerator(new GitHubReleaseSource(gitHub), hasher, cache, options.Concurrency);
    var result = await generator.GenerateAsync(candidates, previous, DateTimeOffset.UtcNow, cancellationToken);

    // 取得の失敗が多いときは、内容の欠けた一覧で前回の公開分を置き換えないよう失敗させる
    var allowedFailures = Math.Max(10, result.GitHubRepositories / 4);
    if (result.FailedRepositories > allowedFailures)
    {
        Log.Error($"リリースを取得できなかったリポジトリが多すぎます（{result.FailedRepositories} 件）。一覧は出力しません。");
        return 1;
    }

    await cache.SaveAsync(options.CachePath, cancellationToken);
    await WriteIndexAsync(options.OutputPath, result.Index, cancellationToken);
    var withAsset = result.Index.Plugins.Count(plugin => plugin.Latest?.Asset is not null);
    Log.Info($"出力しました: {options.OutputPath}（{result.Index.Plugins.Count} 件、インストールできるもの {withAsset} 件、取得失敗 {result.FailedRepositories} 件）");
    return 0;
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    Log.Error("中止しました。");
    return 130;
}
catch (LauncherException exception)
{
    Log.Error(exception.Message, exception.InnerException);
    return 1;
}

static async Task<PluginIndex?> LoadPreviousAsync(HttpClient httpClient, string? source, CancellationToken cancellationToken)
{
    if (string.IsNullOrWhiteSpace(source))
    {
        return null;
    }

    try
    {
        string json;
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            using var response = await httpClient.GetAsync(uri, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                Log.Info($"前回の一覧はありません（{(int)response.StatusCode}）: {source}");
                return null;
            }

            json = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        else if (File.Exists(source))
        {
            json = await File.ReadAllTextAsync(source, cancellationToken);
        }
        else
        {
            Log.Info($"前回の一覧はありません: {source}");
            return null;
        }

        var index = JsonSerializer.Deserialize<PluginIndex>(json, JsonFileStore.Options);
        Log.Info($"前回の一覧: {index?.Plugins.Count ?? 0} 件");
        return index;
    }
    catch (Exception exception) when (exception is HttpRequestException or JsonException or IOException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
    {
        Log.Warning($"前回の一覧を読み込めませんでした: {exception.Message}");
        return null;
    }
}

static async Task WriteIndexAsync(string path, PluginIndex index, CancellationToken cancellationToken)
{
    var directory = Path.GetDirectoryName(Path.GetFullPath(path));
    if (!string.IsNullOrEmpty(directory))
    {
        Directory.CreateDirectory(directory);
    }

    // 配布用なので改行や字下げを入れずに小さくする
    var compact = new JsonSerializerOptions(JsonFileStore.Options) { WriteIndented = false };
    var temporary = path + ".tmp";
    await using (var stream = File.Create(temporary))
    {
        await JsonSerializer.SerializeAsync(stream, index, compact, cancellationToken);
    }

    File.Move(temporary, path, overwrite: true);
}
