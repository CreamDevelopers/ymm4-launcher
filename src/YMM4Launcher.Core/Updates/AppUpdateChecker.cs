using System.Runtime.InteropServices;
using YMM4Launcher.Core.GitHub;
using YMM4Launcher.Core.Plugins;

namespace YMM4Launcher.Core.Updates;

public sealed record AppUpdateInfo(string Version, string TagName, string PageUrl, string? InstallerUrl, string? ZipUrl, DateTimeOffset? PublishedAt);

// YMM4 Launcher 自身の新しい版を、このリポジトリのGitHubのリリースから探す
public static class AppUpdateChecker
{
    public static readonly GitHubRepository Repository = new("CreamDevelopers", "ymm4-launcher");

    public static async Task<AppUpdateInfo?> CheckAsync(
        GitHubClient client,
        string currentVersion,
        bool includePrerelease,
        CancellationToken cancellationToken = default)
    {
        var releases = await client.GetReleasesAsync(Repository, 30, cancellationToken).ConfigureAwait(false)
            ?? throw new LauncherException($"YMM4 Launcher のリリースが見つかりませんでした: {AppInfo.RepositoryUrl}/releases");
        return FindNewer(releases, currentVersion, includePrerelease, CurrentArchitecture());
    }

    public static AppUpdateInfo? FindNewer(
        IEnumerable<GitHubRelease> releases,
        string currentVersion,
        bool includePrerelease,
        string architecture)
    {
        AppUpdateInfo? newest = null;
        foreach (var release in releases)
        {
            if (release.Draft || (release.Prerelease && !includePrerelease))
            {
                continue;
            }

            var version = release.TagName.Trim().TrimStart('v', 'V');
            if (version.Length == 0 || !char.IsAsciiDigit(version[0]))
            {
                continue;
            }

            if (VersionComparer.Compare(version, currentVersion) <= 0)
            {
                continue;
            }

            if (newest is not null && VersionComparer.Compare(version, newest.Version) <= 0)
            {
                continue;
            }

            newest = new AppUpdateInfo(
                version,
                release.TagName,
                release.HtmlUrl ?? $"{AppInfo.RepositoryUrl}/releases/tag/{Uri.EscapeDataString(release.TagName)}",
                FindAsset(release, $"-{architecture}-setup.exe"),
                FindAsset(release, $"-{architecture}.zip"),
                release.PublishedAt);
        }

        return newest;
    }

    public static string CurrentArchitecture() =>
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";

    private static string? FindAsset(GitHubRelease release, string suffix) =>
        release.Assets.FirstOrDefault(asset => asset.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))?.BrowserDownloadUrl;
}
