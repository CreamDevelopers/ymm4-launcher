using YMM4Launcher.Core.Instances;
using YMM4Launcher.Core.Plugins;
using YMM4Launcher.Core.Tests.TestSupport;

namespace YMM4Launcher.Core.Tests.Plugins;

public class InstallTests : IDisposable
{
    private readonly TempDirectory temp = new();
    private readonly FakeProcessInspector inspector = new();
    private readonly PluginInstaller installer;
    private readonly string ymm4;

    public InstallTests()
    {
        installer = new PluginInstaller(new Ymm4ProcessService(inspector));
        ymm4 = temp.CreateYmm4("ymm4");
    }

    public void Dispose() => temp.Dispose();

    private CancellationToken Token => TestContext.Current.CancellationToken;

    private string PluginDirectory => Ymm4Folder.GetPluginDirectory(ymm4);

    [Fact]
    public async Task 一つのフォルダに入ったymmeを展開してIDのフォルダに置く()
    {
        var package = ZipBuilder.Create(temp.Combine("pkg", "a.ymme"), ("Sample/", ""), ("Sample/Sample.dll", "dll"), ("Sample/README.md", "readme"));

        var record = await installer.InstallAsync(ymm4, package, Info("owner.sample", "1.0.0"), Token);

        Assert.True(File.Exists(Path.Combine(PluginDirectory, "owner.sample", "Sample.dll")));
        Assert.Equal(["owner.sample/README.md", "owner.sample/Sample.dll"], record.Files);
        var manifest = await InstalledManifestStore.LoadAsync(ymm4, Token);
        var saved = Assert.Single(manifest.Plugins);
        Assert.Equal("1.0.0", saved.Version);
        Assert.Equal(PluginSource.Github, saved.Source);
        Assert.Equal("abc", saved.Sha256);
        Assert.False(Directory.Exists(PluginFolders.GetStagingRoot(ymm4)));
    }

    [Fact]
    public async Task 直下にファイルがあるzipはそのまま置く()
    {
        var package = ZipBuilder.Create(temp.Combine("pkg", "b.zip"), ("A.dll", "a"), ("lib/B.dll", "b"));

        await installer.InstallAsync(ymm4, package, Info("flat", "1"), Token);

        Assert.True(File.Exists(Path.Combine(PluginDirectory, "flat", "A.dll")));
        Assert.True(File.Exists(Path.Combine(PluginDirectory, "flat", "lib", "B.dll")));
    }

    [Fact]
    public async Task zipの中のymmeを展開する()
    {
        var inner = ZipBuilder.CreateBytes(("Inner.dll", "inner"));
        var innerPath = temp.Combine("pkg", "inner.ymme");
        Directory.CreateDirectory(Path.GetDirectoryName(innerPath)!);
        File.WriteAllBytes(innerPath, inner);
        var outer = temp.Combine("pkg", "outer.zip");
        using (var archive = System.IO.Compression.ZipFile.Open(outer, System.IO.Compression.ZipArchiveMode.Create))
        {
            System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(archive, innerPath, "Plugin/inner.ymme");
            using var writer = new StreamWriter(archive.CreateEntry("Plugin/readme.txt").Open());
            writer.Write("readme");
        }

        await installer.InstallAsync(ymm4, outer, Info("nested", "1"), Token);

        Assert.True(File.Exists(Path.Combine(PluginDirectory, "nested", "Inner.dll")));
    }

    [Fact]
    public async Task dllはそのまま置く()
    {
        var dll = temp.WriteFile("pkg/Single.dll", "dll");

        await installer.InstallAsync(ymm4, dll, Info("single", "1"), Token);

        Assert.True(File.Exists(Path.Combine(PluginDirectory, "single", "Single.dll")));
    }

    [Fact]
    public async Task 展開先の外を指すzipは中止して何も残さない()
    {
        var package = ZipBuilder.Create(temp.Combine("pkg", "evil.zip"), ("../../evil.dll", "x"), ("ok.dll", "y"));

        var exception = await Assert.ThrowsAsync<LauncherException>(() => installer.InstallAsync(ymm4, package, Info("evil", "1"), Token));

        Assert.Contains("展開先の外", exception.Message);
        Assert.False(Directory.Exists(Path.Combine(PluginDirectory, "evil")));
        Assert.False(File.Exists(Path.Combine(ymm4, "user", "evil.dll")));
        Assert.Empty((await InstalledManifestStore.LoadAsync(ymm4, Token)).Plugins);
        Assert.False(Directory.Exists(PluginFolders.GetStagingRoot(ymm4)));
    }

    [Fact]
    public async Task dllが入っていないパッケージは中止する()
    {
        var package = ZipBuilder.Create(temp.Combine("pkg", "nodll.zip"), ("readme.txt", "x"));

        var exception = await Assert.ThrowsAsync<LauncherException>(() => installer.InstallAsync(ymm4, package, Info("nodll", "1"), Token));

        Assert.Contains(".dll", exception.Message);
        Assert.False(Directory.Exists(Path.Combine(PluginDirectory, "nodll")));
    }

    [Fact]
    public async Task 壊れたzipは中止する()
    {
        var package = temp.WriteFile("pkg/broken.ymme", "not a zip");

        var exception = await Assert.ThrowsAsync<LauncherException>(() => installer.InstallAsync(ymm4, package, Info("broken", "1"), Token));

        Assert.Contains("壊れている", exception.Message);
    }

    [Fact]
    public async Task 入れ直すと前の版をバックアップに移す()
    {
        var first = ZipBuilder.Create(temp.Combine("pkg", "v1.ymme"), ("P.dll", "v1"));
        var second = ZipBuilder.Create(temp.Combine("pkg", "v2.ymme"), ("P.dll", "v2"), ("New.dll", "new"));
        await installer.InstallAsync(ymm4, first, Info("owner.p", "1.0"), Token);

        var record = await installer.InstallAsync(ymm4, second, Info("owner.p", "2.0"), Token);

        Assert.Equal("v2", File.ReadAllText(Path.Combine(PluginDirectory, "owner.p", "P.dll")));
        Assert.Equal("v1", File.ReadAllText(Path.Combine(PluginFolders.GetBackupDirectory(ymm4, "owner.p"), "1.0", "P.dll")));
        Assert.Equal("2.0", record.Version);
        Assert.Single((await InstalledManifestStore.LoadAsync(ymm4, Token)).Plugins);
    }

    [Fact]
    public async Task 同じ名前の管理外フォルダもバックアップしてから置く()
    {
        temp.WriteFile("ymm4/user/plugin/owner.p/Old.dll", "manual");
        var package = ZipBuilder.Create(temp.Combine("pkg", "p.ymme"), ("P.dll", "new"));

        await installer.InstallAsync(ymm4, package, Info("owner.p", "1.0"), Token);

        Assert.False(File.Exists(Path.Combine(PluginDirectory, "owner.p", "Old.dll")));
        Assert.True(File.Exists(Path.Combine(PluginFolders.GetBackupDirectory(ymm4, "owner.p"), "unmanaged", "Old.dll")));
    }

    [Fact]
    public async Task バックアップは新しい3つだけ残す()
    {
        for (var version = 1; version <= 5; version++)
        {
            var package = ZipBuilder.Create(temp.Combine("pkg", $"v{version}.ymme"), ("P.dll", $"v{version}"));
            await installer.InstallAsync(ymm4, package, Info("owner.p", $"{version}.0"), Token);
            Directory.SetLastWriteTime(Path.Combine(PluginDirectory, "owner.p"), DateTime.Now.AddMinutes(version));
        }

        var backups = Directory.GetDirectories(PluginFolders.GetBackupDirectory(ymm4, "owner.p")).Select(Path.GetFileName).Order().ToArray();
        Assert.Equal(["2.0", "3.0", "4.0"], backups);
    }

    [Fact]
    public async Task YMM4が起動中なら入れない()
    {
        inspector.RunningPaths.Add(Ymm4Folder.GetExecutablePath(ymm4));
        var package = ZipBuilder.Create(temp.Combine("pkg", "p.ymme"), ("P.dll", "x"));

        await Assert.ThrowsAsync<Ymm4RunningException>(() => installer.InstallAsync(ymm4, package, Info("owner.p", "1"), Token));

        Assert.False(Directory.Exists(Path.Combine(PluginDirectory, "owner.p")));
    }

    [Fact]
    public async Task 正しくないIDは受け付けない()
    {
        var package = ZipBuilder.Create(temp.Combine("pkg", "p.ymme"), ("P.dll", "x"));

        await Assert.ThrowsAsync<LauncherException>(() => installer.InstallAsync(ymm4, package, Info("../escape", "1"), Token));
    }

    [Fact]
    public async Task 削除するとバックアップに移して記録から消す()
    {
        var package = ZipBuilder.Create(temp.Combine("pkg", "p.ymme"), ("P.dll", "x"));
        await installer.InstallAsync(ymm4, package, Info("owner.p", "1.0"), Token);

        await installer.UninstallAsync(ymm4, "owner.p", Token);

        Assert.False(Directory.Exists(Path.Combine(PluginDirectory, "owner.p")));
        Assert.True(File.Exists(Path.Combine(PluginFolders.GetBackupDirectory(ymm4, "owner.p"), "1.0", "P.dll")));
        Assert.Empty((await InstalledManifestStore.LoadAsync(ymm4, Token)).Plugins);
    }

    [Fact]
    public async Task 管理外のフォルダとDLLを一覧に出し管理下に取り込める()
    {
        temp.WriteFile("ymm4/user/plugin/Manual/Manual.dll", "m");
        temp.WriteFile("ymm4/user/plugin/Loose.dll", "l");
        var package = ZipBuilder.Create(temp.Combine("pkg", "p.ymme"), ("P.dll", "x"));
        await installer.InstallAsync(ymm4, package, Info("owner.p", "1.0"), Token);

        var plugins = await PluginInventory.ScanAsync(ymm4, Token);
        Assert.Equal(3, plugins.Count);
        Assert.True(plugins[0].IsManaged);
        var manual = plugins.Single(plugin => plugin.Key == "Manual");
        var loose = plugins.Single(plugin => plugin.Key == "Loose.dll");
        Assert.False(manual.IsManaged);
        Assert.True(loose.IsFile);
        Assert.DoesNotContain(plugins, plugin => plugin.Key.StartsWith('.'));

        await installer.AdoptAsync(ymm4, manual, new AdoptRequest { Id = "someone.manual", Name = "手動", Version = "0.5", Source = PluginSource.Github }, Token);
        await installer.AdoptAsync(ymm4, loose, new AdoptRequest { Id = "local.loose", Source = PluginSource.Local }, Token);

        Assert.True(File.Exists(Path.Combine(PluginDirectory, "someone.manual", "Manual.dll")));
        Assert.True(File.Exists(Path.Combine(PluginDirectory, "local.loose", "Loose.dll")));
        var after = await PluginInventory.ScanAsync(ymm4, Token);
        Assert.All(after, plugin => Assert.True(plugin.IsManaged));
        Assert.Equal("0.5", after.Single(plugin => plugin.Key == "someone.manual").Version);
    }

    [Fact]
    public async Task 取り込み先に同じ名前があれば中止する()
    {
        temp.WriteFile("ymm4/user/plugin/Manual/Manual.dll", "m");
        temp.WriteFile("ymm4/user/plugin/taken/Other.dll", "o");
        var manual = (await PluginInventory.ScanAsync(ymm4, Token)).Single(plugin => plugin.Key == "Manual");

        await Assert.ThrowsAsync<LauncherException>(() => installer.AdoptAsync(ymm4, manual, new AdoptRequest { Id = "taken" }, Token));

        Assert.True(File.Exists(Path.Combine(PluginDirectory, "Manual", "Manual.dll")));
    }

    [Fact]
    public async Task 記録にあってフォルダがないものは見つからないと表示する()
    {
        var record = new InstalledPluginRecord { Id = "gone", Version = "1" };
        await InstalledManifestStore.SaveAsync(ymm4, new InstalledManifest().With(record), Token);

        var plugin = Assert.Single(await PluginInventory.ScanAsync(ymm4, Token));

        Assert.True(plugin.IsMissing);
    }

    [Theory]
    [InlineData("MyPlugin.dll", "local.myplugin")]
    [InlineData("Cool Effect v2.ymme", "local.cool-effect-v2")]
    public void 手元のファイルのIDを作る(string fileName, string expected)
    {
        Assert.Equal(expected, PluginInstaller.CreateLocalId(fileName));
    }

    [Fact]
    public void 英数字のないファイル名はハッシュのIDにする()
    {
        var id = PluginInstaller.CreateLocalId("あいう.dll");
        Assert.Matches("^local\\.[0-9a-f]{8}$", id);
        Assert.True(PluginSourceInfo.IsValidId(id));
    }

    private static PluginPackageInfo Info(string id, string version) => new()
    {
        Id = id,
        Name = id,
        Version = version,
        Source = PluginSource.Github,
        Sha256 = "abc",
    };
}
