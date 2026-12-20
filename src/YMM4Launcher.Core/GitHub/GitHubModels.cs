namespace YMM4Launcher.Core.GitHub;

public sealed record GitHubRelease
{
    public string TagName { get; init; } = "";

    public string? Name { get; init; }

    public bool Draft { get; init; }

    public bool Prerelease { get; init; }

    public DateTimeOffset? PublishedAt { get; init; }

    public string? HtmlUrl { get; init; }

    public IReadOnlyList<GitHubAsset> Assets { get; init; } = [];
}

public sealed record GitHubAsset
{
    public long Id { get; init; }

    public string Name { get; init; } = "";

    public long Size { get; init; }

    public string BrowserDownloadUrl { get; init; } = "";

    public DateTimeOffset? UpdatedAt { get; init; }

    // GitHubが計算した "sha256:..." 。古いアセットには無い
    public string? Digest { get; init; }
}

public sealed record GitHubOwner
{
    public string Login { get; init; } = "";

    public string? HtmlUrl { get; init; }
}

public sealed record GitHubRepositoryInfo
{
    public string Name { get; init; } = "";

    public string FullName { get; init; } = "";

    public string? Description { get; init; }

    public string HtmlUrl { get; init; } = "";

    public bool Archived { get; init; }

    public bool Fork { get; init; }

    public GitHubOwner Owner { get; init; } = new();
}

internal sealed record GitHubSearchResult
{
    public int TotalCount { get; init; }

    public IReadOnlyList<GitHubRepositoryInfo> Items { get; init; } = [];
}
