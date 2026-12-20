using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using YMM4Launcher.Core;

namespace IndexBuilder.Sources;

internal sealed class ManjuboxEntry
{
    public string? Type { get; set; }

    public string? Date { get; set; }

    public string? Name { get; set; }

    public string? Url { get; set; }

    public string? Author { get; set; }

    public string? AuthorUrl { get; set; }

    public string? Description { get; set; }

    public List<string>? Links { get; set; }

    public bool? IsEnabled { get; set; }

    // manjuboxでは「映像エフェクト, 動画出力」のように1つの文字列に複数の種類が入っている
    public IReadOnlyList<string> GetTypes()
    {
        if (string.IsNullOrWhiteSpace(Type))
        {
            return [];
        }

        return Type
            .Split([',', '、', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }
}

internal static class Manjubox
{
    public const string DefaultUrl = "https://manjubox.net/ymm4plugins.yml";

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    public static IReadOnlyList<ManjuboxEntry> Parse(string yaml)
    {
        try
        {
            return Deserializer.Deserialize<List<ManjuboxEntry>?>(yaml) ?? [];
        }
        catch (YamlException exception)
        {
            throw new LauncherException($"manjuboxのプラグイン一覧を読み取れませんでした（{exception.Start.Line}行目）。", exception);
        }
    }

    // manjuboxへの負荷を避けるため、1回の実行で1度だけ取得する
    public static async Task<IReadOnlyList<ManjuboxEntry>> FetchAsync(HttpClient httpClient, string url, CancellationToken cancellationToken)
    {
        // 動作確認用にローカルのファイルも受け付ける
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return Parse(await File.ReadAllTextAsync(url, cancellationToken).ConfigureAwait(false));
        }

        string yaml;
        try
        {
            yaml = await httpClient.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            throw new LauncherException($"manjuboxのプラグイン一覧を取得できませんでした: {url}", exception);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LauncherException($"manjuboxのプラグイン一覧の取得がタイムアウトしました: {url}", exception);
        }

        return Parse(yaml);
    }
}
