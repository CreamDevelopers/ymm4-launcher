using YMM4Launcher.Core.Instances;
using YMM4Launcher.Core.Plugins;
using YMM4Launcher.Core.Tests.TestSupport;

namespace YMM4Launcher.Core.Tests.Plugins;

public class UpdateAndStateTests : IDisposable
{
    private readonly TempDirectory temp = new();
    private readonly FakeProcessInspector inspector = new();
    private readonly PluginInstaller installer;
    private readonly string ymm4;

    public UpdateAndStateTests()
    {
        installer = new PluginInstaller(new Ymm4ProcessService(inspector));
        ymm4 = temp.CreateYmm4("ymm4");
    }

    public void Dispose() => temp.Dispose();

    private CancellationToken Token => TestContext.Current.CancellationToken;

    private string PluginDirectory => Ymm4Folder.GetPluginDirectory(ymm4);

    [Theory]
    [InlineData("1.2.10", "1.2.9", 1)]
    [InlineData("v1.0", "1.0.0", 0)]
    [InlineData("1.0.0-beta", "1.0.0", -1)]
    [InlineData("4.53.0.3", "4.53.0.10", -1)]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.1", 1)]
    [InlineData("", "1.0", -1)]
    public void バージョンを数字の並びとして比べる(string left, string right, int expected)
    {
        Assert.Equal(expected, Math.Sign(VersionComparer.Compare(left, right)));
    }

    [Theory]
    [InlineData("4.50.0.0", "4.40", "4.60", true)]
    [InlineData("4.30.0.0", "4.40", null, false)]
    [InlineData("4.70.0.0", null, "4.60", false)]
    [InlineData(null, "4.40", "4.60", true)]
    public void 対応するYMM4の範囲を判定する(string? version, string? min, string? max, bool expected)
    {
        Assert.Equal(expected, VersionComparer.IsInRange(version, min, max));
    }

    [Fact]
    public void 新しい版があれば更新ありとする()
    {
        var entry = Entry(Release("1.1.0", "bbb"));

        Assert.Equal("1.1.0", UpdateChecker.GetAvailableRelease(Record("1.0.0", "aaa"), entry, includePrerelease: false)?.Version);
        Assert.Null(UpdateChecker.GetAvailableRelease(Record("1.1.0", "bbb"), entry, includePrerelease: false));
        Assert.Null(UpdateChecker.GetAvailableRelease(Record("1.2.0", "ccc"), entry, includePrerelease: false));
    }

    [Fact]
    public void 固定したものとファイルから入れたものは更新しない()
    {
        var entry = Entry(Release("2.0.0", "bbb"));

        Assert.Null(UpdateChecker.GetAvailableRelease(Record("1.0.0", "aaa") with { Pinned = true }, entry, false));
        Assert.Null(UpdateChecker.GetAvailableRelease(Record("1.0.0", "aaa") with { Source = PluginSource.Local }, entry, false));
    }

    [Fact]
    public void プレリリースは設定でオンのときだけ対象にする()
    {
        var entry = Entry(Release("1.0.0", "aaa")) with { Prerelease = Release("1.1.0-beta", "bbb") with { Prerelease = true } };

        Assert.Null(UpdateChecker.GetAvailableRelease(Record("1.0.0", "aaa"), entry, includePrerelease: false));
        Assert.Equal("1.1.0-beta", UpdateChecker.GetAvailableRelease(Record("1.0.0", "aaa"), entry, includePrerelease: true)?.Version);
    }

    [Fact]
    public void 同じ版でファイルが差し替えられたら更新ありとする()
    {
        var entry = Entry(Release("1.0.0", "new"));

        Assert.NotNull(UpdateChecker.GetAvailableRelease(Record("1.0.0", "old"), entry, false));
        Assert.Null(UpdateChecker.GetAvailableRelease(Record("1.0.0", null), entry, false));
    }

    [Fact]
    public void 無効にするとフォルダを移し有効に戻せる()
    {
        RunAsync(async () =>
        {
            await InstallAsync("owner.a", "1.0.0", "A.dll");

            var disabled = await installer.SetDisabledAsync(ymm4, "owner.a", true, Token);

            Assert.True(disabled.Disabled);
            Assert.False(Directory.Exists(Path.Combine(PluginDirectory, "owner.a")));
            Assert.True(File.Exists(Path.Combine(PluginFolders.GetDisabledRoot(ymm4), "owner.a", "A.dll")));
            var listed = Assert.Single(await PluginInventory.ScanAsync(ymm4, Token));
            Assert.True(listed.IsDisabled);
            Assert.False(listed.IsMissing);

            var enabled = await installer.SetDisabledAsync(ymm4, "owner.a", false, Token);

            Assert.False(enabled.Disabled);
            Assert.True(File.Exists(Path.Combine(PluginDirectory, "owner.a", "A.dll")));
            Assert.False(Directory.Exists(PluginFolders.GetDisabledRoot(ymm4)));
        });
    }

    [Fact]
    public void 無効のまま更新しても無効の場所に入る()
    {
        RunAsync(async () =>
        {
            await InstallAsync("owner.a", "1.0.0", "A.dll");
            await installer.SetDisabledAsync(ymm4, "owner.a", true, Token);

            var record = await InstallAsync("owner.a", "1.1.0", "A2.dll");

            Assert.True(record.Disabled);
            Assert.True(File.Exists(Path.Combine(PluginFolders.GetDisabledRoot(ymm4), "owner.a", "A2.dll")));
            Assert.False(Directory.Exists(Path.Combine(PluginDirectory, "owner.a")));
        });
    }

    [Fact]
    public void 起動中は無効にしない()
    {
        RunAsync(async () =>
        {
            await InstallAsync("owner.a", "1.0.0", "A.dll");
            inspector.RunningPaths.Add(Ymm4Folder.GetExecutablePath(ymm4));

            await Assert.ThrowsAsync<Ymm4RunningException>(() => installer.SetDisabledAsync(ymm4, "owner.a", true, Token));

            Assert.True(File.Exists(Path.Combine(PluginDirectory, "owner.a", "A.dll")));
        });
    }

    [Fact]
    public void 固定を記録する()
    {
        RunAsync(async () =>
        {
            await InstallAsync("owner.a", "1.0.0", "A.dll");

            await installer.SetPinnedAsync(ymm4, "owner.a", true, Token);

            Assert.True((await InstalledManifestStore.LoadAsync(ymm4, Token)).Find("owner.a")!.Pinned);
        });
    }

    [Fact]
    public void 前の版に戻すと記録も戻り固定される()
    {
        RunAsync(async () =>
        {
            await InstallAsync("owner.a", "1.0.0", "Old.dll", sha: "sha-old");
            await InstallAsync("owner.a", "1.1.0", "New.dll", sha: "sha-new");

            var restored = await installer.RollbackAsync(ymm4, "owner.a", Token);

            Assert.Equal("1.0.0", restored.Version);
            Assert.Equal("sha-old", restored.Sha256);
            Assert.True(restored.Pinned);
            Assert.Equal(["owner.a/Old.dll"], restored.Files);
            Assert.True(File.Exists(Path.Combine(PluginDirectory, "owner.a", "Old.dll")));
            Assert.False(File.Exists(Path.Combine(PluginDirectory, "owner.a", "New.dll")));

            // 戻す前の版はバックアップに残り、もう一度戻せばそちらに戻る
            var backups = PluginInstaller.ListBackups(ymm4, "owner.a");
            Assert.Equal("1.1.0", Assert.Single(backups).Version);
            var again = await installer.RollbackAsync(ymm4, "owner.a", Token);
            Assert.Equal("1.1.0", again.Version);
            Assert.True(File.Exists(Path.Combine(PluginDirectory, "owner.a", "New.dll")));
        });
    }

    [Fact]
    public void バックアップがなければ戻さない()
    {
        RunAsync(async () =>
        {
            await InstallAsync("owner.a", "1.0.0", "A.dll");

            var exception = await Assert.ThrowsAsync<LauncherException>(() => installer.RollbackAsync(ymm4, "owner.a", Token));

            Assert.Contains("前の版", exception.Message);
            Assert.True(File.Exists(Path.Combine(PluginDirectory, "owner.a", "A.dll")));
        });
    }

    [Fact]
    public void 記録のないバックアップはフォルダ名を版として戻す()
    {
        RunAsync(async () =>
        {
            temp.WriteFile("ymm4/user/plugin/owner.a/Manual.dll", "manual");
            await InstallAsync("owner.a", "2.0.0", "A.dll");
            var backup = Assert.Single(PluginInstaller.ListBackups(ymm4, "owner.a"));
            Assert.Null(backup.Version);
            Directory.Move(backup.Path, Path.Combine(Path.GetDirectoryName(backup.Path)!, "1.5"));

            var restored = await installer.RollbackAsync(ymm4, "owner.a", Token);

            Assert.Equal("1.5", restored.Version);
            Assert.Null(restored.Sha256);
            Assert.True(File.Exists(Path.Combine(PluginDirectory, "owner.a", "Manual.dll")));
        });
    }

    private void RunAsync(Func<Task> test) => test().GetAwaiter().GetResult();

    private async Task<InstalledPluginRecord> InstallAsync(string id, string version, string dll, string sha = "abc")
    {
        var package = ZipBuilder.Create(temp.Combine("pkg", $"{id}-{version}.zip"), (dll, version));
        return await installer.InstallAsync(ymm4, package, new PluginPackageInfo
        {
            Id = id,
            Name = id,
            Version = version,
            Source = PluginSource.Github,
            Sha256 = sha,
        }, Token);
    }

    private static InstalledPluginRecord Record(string version, string? sha) => new()
    {
        Id = "owner.a",
        Version = version,
        Source = PluginSource.Github,
        Sha256 = sha,
    };

    private static PluginRelease Release(string version, string sha) => new()
    {
        Version = version,
        Asset = new PluginAsset { Name = "a.zip", Url = "https://example.com/a.zip", Sha256 = sha, Size = 1 },
    };

    private static PluginEntry Entry(PluginRelease latest) => new()
    {
        Id = "owner.a",
        Name = "A",
        Source = PluginSource.Github,
        Latest = latest,
    };
}
