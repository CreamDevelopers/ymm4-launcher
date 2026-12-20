using System.Globalization;
using IndexBuilder.Sources;

namespace IndexBuilder;

internal sealed record BuilderOptions
{
    public const string Usage = """
        使い方: IndexBuilder [オプション]
          --output <path>        出力する index.json（既定: index-output/index.json）
          --overrides <path>     overrides.yml（既定: index/overrides.yml）
          --cache <path>         アセットのハッシュのキャッシュ（既定: index-cache/assets.json）
          --previous <url|path>  前回の index.json。取得に失敗したリポジトリはこの値を使う
          --manjubox-url <url>   manjuboxのプラグイン一覧（既定: https://manjubox.net/ymm4plugins.yml。ファイルのパスも可）
          --topic <name>         検索するGitHubのTopic（既定: ymm4-plugin）
          --no-topic             Topicで検索しない（動作確認用）
          --concurrency <n>      同時に処理するリポジトリの数（既定: 4）
          --max-asset-mb <n>     ハッシュを計算するアセットの上限サイズ（既定: 500）
        環境変数 GITHUB_TOKEN（または GH_TOKEN）があればGitHubのAPIに使う。
        """;

    public string OutputPath { get; init; } = Path.Combine("index-output", "index.json");

    public string OverridesPath { get; init; } = Path.Combine("index", "overrides.yml");

    public string CachePath { get; init; } = Path.Combine("index-cache", "assets.json");

    public string? Previous { get; init; }

    public string ManjuboxUrl { get; init; } = Manjubox.DefaultUrl;

    public string Topic { get; init; } = "ymm4-plugin";

    public int Concurrency { get; init; } = 4;

    public long MaxAssetBytes { get; init; } = 500L * 1024 * 1024;

    public bool ShowHelp { get; init; }

    public static BuilderOptions Parse(IReadOnlyList<string> args)
    {
        var options = new BuilderOptions();
        for (var index = 0; index < args.Count; index++)
        {
            var name = args[index];
            if (name == "--no-topic")
            {
                options = options with { Topic = "" };
                continue;
            }

            if (name is "-h" or "--help")
            {
                options = options with { ShowHelp = true };
                continue;
            }

            if (index + 1 >= args.Count)
            {
                throw new ArgumentException($"{name} の値がありません。");
            }

            var value = args[++index];
            options = name switch
            {
                "--output" => options with { OutputPath = value },
                "--overrides" => options with { OverridesPath = value },
                "--cache" => options with { CachePath = value },
                "--previous" => options with { Previous = value },
                "--manjubox-url" => options with { ManjuboxUrl = value },
                "--topic" => options with { Topic = value },
                "--concurrency" => options with { Concurrency = ParsePositive(name, value, 32) },
                "--max-asset-mb" => options with { MaxAssetBytes = ParsePositive(name, value, 4096) * 1024L * 1024 },
                _ => throw new ArgumentException($"不明なオプションです: {name}"),
            };
        }

        return options;
    }

    private static int ParsePositive(string name, string value, int max)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number < 1 || number > max)
        {
            throw new ArgumentException($"{name} には 1〜{max} の整数を指定してください。");
        }

        return number;
    }
}
