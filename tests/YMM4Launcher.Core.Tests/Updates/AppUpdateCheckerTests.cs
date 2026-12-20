using YMM4Launcher.Core.GitHub;
using YMM4Launcher.Core.Updates;

namespace YMM4Launcher.Core.Tests.Updates;

public class AppUpdateCheckerTests
{
    private static GitHubRelease Release(string tag, bool prerelease = false, bool draft = false, params string[] assets) => new()
    {
        TagName = tag,
        Prerelease = prerelease,
        Draft = draft,
        HtmlUrl = $"https://github.com/CreamDevelopers/ymm4-launcher/releases/tag/{tag}",
        Assets = assets.Select(name => new GitHubAsset { Name = name, BrowserDownloadUrl = $"https://example.test/{name}" }).ToArray(),
    };

    [Fact]
    public void FindNewer_ReturnsHighestNewerVersion()
    {
        var releases = new[] { Release("v0.2.0"), Release("v0.10.0"), Release("v0.3.1") };

        var update = AppUpdateChecker.FindNewer(releases, "0.1.0", includePrerelease: false, "x64");

        Assert.NotNull(update);
        Assert.Equal("0.10.0", update.Version);
        Assert.Equal("v0.10.0", update.TagName);
    }

    [Fact]
    public void FindNewer_ReturnsNullWhenCurrentIsLatest()
    {
        var releases = new[] { Release("v0.1.0"), Release("v0.0.9") };

        Assert.Null(AppUpdateChecker.FindNewer(releases, "0.1.0", includePrerelease: false, "x64"));
    }

    [Fact]
    public void FindNewer_SkipsDraftsAndPrereleasesUnlessIncluded()
    {
        var releases = new[] { Release("v0.3.0", draft: true), Release("v0.2.0", prerelease: true) };

        Assert.Null(AppUpdateChecker.FindNewer(releases, "0.1.0", includePrerelease: false, "x64"));
        Assert.Equal("0.2.0", AppUpdateChecker.FindNewer(releases, "0.1.0", includePrerelease: true, "x64")?.Version);
    }

    [Fact]
    public void FindNewer_IgnoresTagsThatAreNotVersions()
    {
        var releases = new[] { Release("nightly"), Release(""), Release("v0.2.0") };

        Assert.Equal("0.2.0", AppUpdateChecker.FindNewer(releases, "0.1.0", includePrerelease: false, "x64")?.Version);
    }

    [Fact]
    public void FindNewer_PicksAssetsForArchitecture()
    {
        var release = Release(
            "v0.2.0",
            assets: ["YMM4Launcher-0.2.0-x64-setup.exe", "YMM4Launcher-0.2.0-x64.zip", "YMM4Launcher-0.2.0-arm64-setup.exe", "YMM4Launcher-0.2.0-arm64.zip"]);

        var x64 = AppUpdateChecker.FindNewer([release], "0.1.0", includePrerelease: false, "x64");
        var arm64 = AppUpdateChecker.FindNewer([release], "0.1.0", includePrerelease: false, "arm64");

        Assert.Equal("https://example.test/YMM4Launcher-0.2.0-x64-setup.exe", x64?.InstallerUrl);
        Assert.Equal("https://example.test/YMM4Launcher-0.2.0-x64.zip", x64?.ZipUrl);
        Assert.Equal("https://example.test/YMM4Launcher-0.2.0-arm64-setup.exe", arm64?.InstallerUrl);
    }

    [Fact]
    public void FindNewer_LeavesAssetsEmptyWhenMissing()
    {
        var update = AppUpdateChecker.FindNewer([Release("v0.2.0")], "0.1.0", includePrerelease: false, "x64");

        Assert.NotNull(update);
        Assert.Null(update.InstallerUrl);
        Assert.Null(update.ZipUrl);
        Assert.EndsWith("/releases/tag/v0.2.0", update.PageUrl, StringComparison.Ordinal);
    }

    [Fact]
    public void FindNewer_ReturnsNullForNoReleases()
    {
        Assert.Null(AppUpdateChecker.FindNewer([], "0.1.0", includePrerelease: false, "x64"));
    }
}
