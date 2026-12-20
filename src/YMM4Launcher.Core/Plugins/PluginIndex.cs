using System.Text.Json.Serialization;

namespace YMM4Launcher.Core.Plugins;

public sealed record PluginIndex
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public DateTimeOffset GeneratedAt { get; init; }

    public IReadOnlyList<PluginEntry> Plugins { get; init; } = [];
}

public sealed record PluginEntry
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public string? Author { get; init; }

    public string? AuthorUrl { get; init; }

    public string? Description { get; init; }

    public IReadOnlyList<string> Types { get; init; } = [];

    public PluginSource Source { get; init; }

    public string? PageUrl { get; init; }

    public string? Repository { get; init; }

    public PluginRelease? Latest { get; init; }

    public PluginRelease? Prerelease { get; init; }

    public Ymm4Compatibility? Ymm4 { get; init; }
}

public sealed record PluginRelease
{
    public required string Version { get; init; }

    public DateTimeOffset? PublishedAt { get; init; }

    public PluginAsset? Asset { get; init; }

    public bool Prerelease { get; init; }
}

public sealed record PluginAsset
{
    public required string Name { get; init; }

    public required string Url { get; init; }

    public required string Sha256 { get; init; }

    public long Size { get; init; }
}

public sealed record Ymm4Compatibility
{
    public string? Min { get; init; }

    public string? Max { get; init; }
}

public enum PluginSource
{
    [JsonStringEnumMemberName("github")]
    Github,

    [JsonStringEnumMemberName("booth")]
    Booth,

    [JsonStringEnumMemberName("other")]
    Other,

    // 手元のファイルから入れたもの。index.json には出てこない
    [JsonStringEnumMemberName("local")]
    Local,
}
