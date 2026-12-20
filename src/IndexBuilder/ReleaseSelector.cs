using YMM4Launcher.Core.GitHub;
using YMM4Launcher.Core.Plugins;

namespace IndexBuilder;

internal sealed record SelectedRelease(GitHubRelease Release, GitHubAsset? Asset);

internal sealed record ReleaseSelection(SelectedRelease? Latest, SelectedRelease? Prerelease);

internal static class ReleaseSelector
{
    // 最新の正式版と、それより新しいプレリリースを選ぶ。
    // 入れられるファイルが付いていないリリースより、付いている少し古いリリースを優先する
    public static ReleaseSelection Select(IEnumerable<GitHubRelease> releases, string? assetPattern)
    {
        var published = releases
            .Where(release => !release.Draft && !string.IsNullOrWhiteSpace(release.TagName))
            .OrderByDescending(release => release.PublishedAt ?? DateTimeOffset.MinValue)
            .Select(release => new SelectedRelease(release, AssetSelector.Select(release.Assets, asset => asset.Name, assetPattern)))
            .ToList();

        var stable = published.Where(item => !item.Release.Prerelease).ToList();
        var latest = stable.FirstOrDefault(item => item.Asset is not null) ?? stable.FirstOrDefault();

        var preview = published.Where(item => item.Release.Prerelease).ToList();
        var prerelease = preview.FirstOrDefault(item => item.Asset is not null) ?? preview.FirstOrDefault();
        if (prerelease is not null && latest is not null
            && (prerelease.Release.PublishedAt ?? DateTimeOffset.MinValue) <= (latest.Release.PublishedAt ?? DateTimeOffset.MinValue))
        {
            prerelease = null;
        }

        return new ReleaseSelection(latest, prerelease);
    }

    public static string NormalizeVersion(string tagName)
    {
        var text = tagName.Trim();
        if (text.Length > 1 && (text[0] == 'v' || text[0] == 'V') && char.IsAsciiDigit(text[1]))
        {
            return text[1..];
        }

        return text;
    }
}
