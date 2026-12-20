namespace YMM4Launcher.Core.Instances;

public sealed record Ymm4Instance
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public required string Path { get; init; }

    public string Memo { get; init; } = string.Empty;

    public string? Version { get; init; }

    public DateTimeOffset AddedAt { get; init; } = DateTimeOffset.UtcNow;
}

public sealed class InstanceList
{
    public int SchemaVersion { get; set; } = 1;

    public List<Ymm4Instance> Instances { get; set; } = [];
}
