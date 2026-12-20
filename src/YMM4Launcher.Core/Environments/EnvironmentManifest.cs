using YMM4Launcher.Core.Plugins;

namespace YMM4Launcher.Core.Environments;

public enum PluginRestoreMode
{
    // ファイルを .ymm4env に入れてある
    Included,

    // GitHubのリリースから同じ版を取り直す
    Redownload,

    // 入れていない。復元先で手動で入れる
    Skipped,
}

public sealed record EnvironmentPlugin
{
    public required string Id { get; init; }

    public string? Name { get; init; }

    public string? Version { get; init; }

    public PluginSource Source { get; init; }

    public string? Repository { get; init; }

    public string? PageUrl { get; init; }

    public string? AssetName { get; init; }

    public string? Sha256 { get; init; }

    public bool Pinned { get; init; }

    public bool Disabled { get; init; }

    // 管理外のプラグインは記録がないため false
    public bool Managed { get; init; } = true;

    public PluginRestoreMode Mode { get; init; }

    public InstalledPluginRecord ToRecord(IReadOnlyList<string> files) => new()
    {
        Id = Id,
        Name = Name,
        Version = Version,
        Source = Source,
        Repository = Repository,
        PageUrl = PageUrl,
        AssetName = AssetName,
        Sha256 = Sha256,
        Files = files,
        InstalledAt = DateTimeOffset.Now,
        Pinned = Pinned,
        Disabled = Disabled,
    };
}

public sealed record EnvironmentManifest
{
    public const int CurrentSchemaVersion = 1;
    public const string FileName = "manifest.json";
    public const string Extension = ".ymm4env";

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public DateTimeOffset CreatedAt { get; init; }

    public string? LauncherVersion { get; init; }

    public string? SourceName { get; init; }

    public string? Ymm4Version { get; init; }

    // 書き出したときに選んだ user\ 以下のパス（/ 区切り）
    public IReadOnlyList<string> Paths { get; init; } = [];

    public IReadOnlyList<EnvironmentPlugin> Plugins { get; init; } = [];

    public int FileCount { get; init; }

    public long TotalBytes { get; init; }
}
