using System.Security.Cryptography;
using YMM4Launcher.Core.GitHub;
using YMM4Launcher.Core.Instances;
using YMM4Launcher.Core.Net;
using YMM4Launcher.Core.Plugins;
using YMM4Launcher.Core.Tests.TestSupport;

namespace YMM4Launcher.Core.Tests.Instances;

public class Ymm4InstallTests : IDisposable
{
    private readonly TempDirectory temp = new();

    public void Dispose() => temp.Dispose();

    private CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void リリースから通常版とLite版を読み取る()
    {
        var release = Ymm4Distribution.FromGitHub(new GitHubRelease
        {
            TagName = "v4.58.0.0",
            PublishedAt = DateTimeOffset.UnixEpoch,
            Assets =
            [
                new GitHubAsset { Name = "YukkuriMovieMaker_v4.58.0.0.zip", BrowserDownloadUrl = "https://example.com/full.zip", Size = 10, Digest = "sha256:AA" },
                new GitHubAsset { Name = "YukkuriMovieMaker_v4.58.0.0_Lite.zip", BrowserDownloadUrl = "https://example.com/lite.zip", Size = 9 },
                new GitHubAsset { Name = "source.txt", BrowserDownloadUrl = "https://example.com/source.txt" },
            ],
        });

        Assert.NotNull(release);
        Assert.Equal("4.58.0.0", release.Version);
        Assert.Equal("https://example.com/full.zip", release.Get(Ymm4Edition.Full)!.Url);
        Assert.Equal("aa", release.Full!.Sha256);
        Assert.Equal("https://example.com/lite.zip", release.Get(Ymm4Edition.Lite)!.Url);
        Assert.Null(release.Lite!.Sha256);
    }

    [Fact]
    public void 下書きやzipのないリリースは除く()
    {
        Assert.Null(Ymm4Distribution.FromGitHub(new GitHubRelease { TagName = "v1", Draft = true, Assets = [new GitHubAsset { Name = "YukkuriMovieMaker.zip" }] }));
        Assert.Null(Ymm4Distribution.FromGitHub(new GitHubRelease { TagName = "v1", Assets = [new GitHubAsset { Name = "notes.txt" }] }));
    }

    [Fact]
    public async Task ダウンロードして展開しzipは消す()
    {
        var zip = ZipBuilder.CreateBytes(("YMM4/YukkuriMovieMaker.exe", "exe"), ("YMM4/Lib.dll", "lib"));
        var (installer, downloads) = CreateInstaller(zip);
        var destination = temp.Combine("apps", "YMM4-test");
        var reports = new List<Ymm4InstallProgress>();

        var result = await installer.InstallAsync(Package(zip), destination, new SyncProgress<Ymm4InstallProgress>(reports.Add), Token);

        Assert.Equal(Ymm4Folder.NormalizePath(destination), result);
        Assert.True(Ymm4Folder.IsYmm4Folder(destination));
        Assert.True(File.Exists(Path.Combine(destination, "Lib.dll")));
        Assert.Empty(Directory.GetFiles(downloads, "*", SearchOption.AllDirectories));
        Assert.Single(Directory.GetDirectories(temp.Combine("apps")));
    }

    [Fact]
    public async Task 空のフォルダにはインストールできる()
    {
        var zip = ZipBuilder.CreateBytes(("YukkuriMovieMaker.exe", "exe"));
        var (installer, _) = CreateInstaller(zip);
        var destination = temp.Combine("empty");
        Directory.CreateDirectory(destination);

        await installer.InstallAsync(Package(zip), destination, null, Token);

        Assert.True(Ymm4Folder.IsYmm4Folder(destination));
    }

    [Fact]
    public async Task 空でないフォルダにはインストールしない()
    {
        var zip = ZipBuilder.CreateBytes(("YukkuriMovieMaker.exe", "exe"));
        var (installer, _) = CreateInstaller(zip);
        var destination = temp.Combine("used");
        temp.WriteFile("used/keep.txt", "keep");

        await Assert.ThrowsAsync<LauncherException>(() => installer.InstallAsync(Package(zip), destination, null, Token));

        Assert.True(File.Exists(Path.Combine(destination, "keep.txt")));
    }

    [Fact]
    public async Task 実行ファイルがないzipは中止して何も残さない()
    {
        var zip = ZipBuilder.CreateBytes(("readme.txt", "x"));
        var (installer, _) = CreateInstaller(zip);
        var destination = temp.Combine("apps", "broken");

        var exception = await Assert.ThrowsAsync<LauncherException>(() => installer.InstallAsync(Package(zip), destination, null, Token));

        Assert.Contains(Ymm4Folder.ExecutableName, exception.Message);
        Assert.False(Directory.Exists(destination));
        Assert.Empty(Directory.GetDirectories(temp.Combine("apps")));
    }

    [Fact]
    public async Task ハッシュが違えば展開しない()
    {
        var zip = ZipBuilder.CreateBytes(("YukkuriMovieMaker.exe", "exe"));
        var (installer, _) = CreateInstaller(zip);
        var destination = temp.Combine("apps", "tampered");

        await Assert.ThrowsAsync<LauncherException>(() =>
            installer.InstallAsync(Package(zip) with { Sha256 = new string('0', 64) }, destination, null, Token));

        Assert.False(Directory.Exists(destination));
    }

    private (Ymm4Installer Installer, string Downloads) CreateInstaller(byte[] zip)
    {
        var downloads = temp.Combine("downloads");
        var handler = new FakeHttpHandler(_ => FakeHttpHandler.Bytes(zip));
        return (new Ymm4Installer(new PackageDownloader(new FileDownloader(new HttpClient(handler)), downloads)), downloads);
    }

    private static Ymm4Package Package(byte[] zip) =>
        new("YukkuriMovieMaker_v4.0.0.0.zip", "https://example.com/ymm4.zip", Convert.ToHexStringLower(SHA256.HashData(zip)), zip.Length);

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
