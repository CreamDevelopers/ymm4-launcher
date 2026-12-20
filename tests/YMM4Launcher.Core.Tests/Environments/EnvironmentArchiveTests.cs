using System.IO.Compression;
using System.Net;
using System.Text;
using YMM4Launcher.Core.Environments;
using YMM4Launcher.Core.GitHub;
using YMM4Launcher.Core.Instances;
using YMM4Launcher.Core.Plugins;
using YMM4Launcher.Core.Tests.TestSupport;

namespace YMM4Launcher.Core.Tests.Environments;

public class EnvironmentArchiveTests : IDisposable
{
    private readonly TempDirectory temp = new();
    private readonly string source;
    private readonly string target;

    public EnvironmentArchiveTests()
    {
        source = temp.CreateYmm4("source");
        target = temp.CreateYmm4("target");
    }

    public void Dispose() => temp.Dispose();

    private CancellationToken Token => TestContext.Current.CancellationToken;

    private string ArchivePath => temp.Combine("out", "env.ymm4env");

    [Fact]
    public async Task 選んだものだけを書き出しプラグインは規則どおりに扱う()
    {
        await SeedSourceAsync();

        var manifest = await EnvironmentArchive.ExportAsync(source, "元", "4.50.0.0", new ExportOptions
        {
            SelectedPaths = ["user/setting", "user/plugin", "user/layout"],
        }, ArchivePath, null, Token);

        var names = ReadEntryNames(ArchivePath);
        Assert.Contains("user/setting/YukkuriMovieMaker.Settings.json", names);
        Assert.Contains("user/layout/a.json", names);
        Assert.DoesNotContain("user/dictionary/words.txt", names);
        Assert.DoesNotContain("user/plugin/owner.gh/Gh.dll", names);
        Assert.DoesNotContain("user/plugin/booth.1/Booth.dll", names);
        Assert.DoesNotContain("user/plugin/Manual.dll", names);
        Assert.DoesNotContain(names, name => name.Contains(".ymm4launcher-backup") || name.EndsWith(PluginFolders.ManifestFileName));
        Assert.Contains(EnvironmentManifest.FileName, names);

        Assert.Equal(PluginRestoreMode.Redownload, manifest.Plugins.Single(plugin => plugin.Id == "owner.gh").Mode);
        Assert.Equal(PluginRestoreMode.Skipped, manifest.Plugins.Single(plugin => plugin.Id == "booth.1").Mode);
        var manual = manifest.Plugins.Single(plugin => !plugin.Managed);
        Assert.Equal(PluginRestoreMode.Skipped, manual.Mode);
        Assert.Equal("元", manifest.SourceName);
        Assert.Equal(2, manifest.FileCount);
    }

    [Fact]
    public async Task 取り直さない設定ならプラグインのファイルも入れる()
    {
        await SeedSourceAsync();

        var manifest = await EnvironmentArchive.ExportAsync(source, null, null, new ExportOptions
        {
            SelectedPaths = ["user/plugin"],
            RedownloadGitHubPlugins = false,
            IncludeOtherPlugins = true,
        }, ArchivePath, null, Token);

        var names = ReadEntryNames(ArchivePath);
        Assert.Contains("user/plugin/owner.gh/Gh.dll", names);
        Assert.Contains("user/plugin/booth.1/Booth.dll", names);
        Assert.Contains("user/plugin/Manual.dll", names);
        Assert.All(manifest.Plugins, plugin => Assert.Equal(PluginRestoreMode.Included, plugin.Mode));
    }

    [Fact]
    public async Task 設定フォルダを選んだかを判定する()
    {
        await Task.CompletedTask;
        Assert.True(EnvironmentArchive.ContainsSettings(["user"]));
        Assert.True(EnvironmentArchive.ContainsSettings(["user/setting/x.json"]));
        Assert.False(EnvironmentArchive.ContainsSettings(["user/layout", "user/settings2"]));
    }

    [Fact]
    public async Task 何も選ばないかuserの外を選ぶと書き出さない()
    {
        await Assert.ThrowsAsync<LauncherException>(() =>
            EnvironmentArchive.ExportAsync(source, null, null, new ExportOptions { SelectedPaths = [] }, ArchivePath, null, Token));
        await Assert.ThrowsAsync<LauncherException>(() =>
            EnvironmentArchive.ExportAsync(source, null, null, new ExportOptions { SelectedPaths = ["user/../secret"] }, ArchivePath, null, Token));
        Assert.False(File.Exists(ArchivePath));
    }

    [Fact]
    public async Task ツリーにはランチャーの作業フォルダを出さない()
    {
        await SeedSourceAsync();

        var tree = EnvironmentArchive.BuildTree(source);

        var plugin = tree.Children.Single(child => child.Name == "plugin");
        Assert.DoesNotContain(plugin.Children, child => child.Name.StartsWith(".ymm4launcher", StringComparison.Ordinal) && child.Name != PluginFolders.DisabledDirectoryName);
        Assert.Contains(plugin.Children, child => child.Name == "owner.gh");
        Assert.True(tree.Size > 0);
    }

    [Fact]
    public async Task 復元すると上書き前のファイルを退避してから書く()
    {
        await SeedSourceAsync();
        await EnvironmentArchive.ExportAsync(source, null, null, new ExportOptions { SelectedPaths = ["user/setting", "user/layout"] }, ArchivePath, null, Token);
        temp.WriteFile("target/user/setting/YukkuriMovieMaker.Settings.json", "target-old");
        temp.WriteFile("target/user/setting/keep.json", "keep");

        var plan = await EnvironmentArchive.PlanRestoreAsync(ArchivePath, target, Token);
        Assert.Equal(["user/setting/YukkuriMovieMaker.Settings.json"], plan.Overwrites);
        Assert.Equal(2, plan.Files.Count);

        var result = await EnvironmentArchive.RestoreFilesAsync(ArchivePath, target, null, Token);

        Assert.Equal(2, result.Written);
        Assert.Equal("settings", File.ReadAllText(Path.Combine(target, "user", "setting", "YukkuriMovieMaker.Settings.json")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(target, "user", "setting", "keep.json")));
        Assert.Equal("target-old", File.ReadAllText(Path.Combine(result.BackupDirectory!, "user", "setting", "YukkuriMovieMaker.Settings.json")));
        Assert.False(File.Exists(Path.Combine(target, "user", "setting", "YukkuriMovieMaker.Settings.json.ymm4launcher-part")));
    }

    [Fact]
    public async Task 上書きしないときは退避フォルダを作らない()
    {
        await SeedSourceAsync();
        await EnvironmentArchive.ExportAsync(source, null, null, new ExportOptions { SelectedPaths = ["user/layout"] }, ArchivePath, null, Token);

        var result = await EnvironmentArchive.RestoreFilesAsync(ArchivePath, target, null, Token);

        Assert.Null(result.BackupDirectory);
        Assert.False(Directory.Exists(Path.Combine(target, EnvironmentArchive.RestoreBackupDirectoryName)));
    }

    [Fact]
    public async Task userの外を指すファイルや記録ファイルは復元しない()
    {
        var archive = temp.Combine("evil.ymm4env");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            Write(zip, EnvironmentManifest.FileName, "{\"schemaVersion\":1,\"plugins\":[]}");
            Write(zip, "user/../../escape.txt", "x");
            Write(zip, "YukkuriMovieMaker.exe", "x");
            Write(zip, "user/plugin/.ymm4launcher.json", "{}");
            Write(zip, "user/plugin/.ymm4launcher-backup/a/b.dll", "x");
            Write(zip, "user/ok.txt", "ok");
        }

        var result = await EnvironmentArchive.RestoreFilesAsync(archive, target, null, Token);

        Assert.Equal(1, result.Written);
        Assert.Equal("ok", File.ReadAllText(Path.Combine(target, "user", "ok.txt")));
        Assert.False(File.Exists(temp.Combine("escape.txt")));
        Assert.Equal(string.Empty, File.ReadAllText(Path.Combine(target, "YukkuriMovieMaker.exe")));
        Assert.False(File.Exists(Path.Combine(target, "user", "plugin", ".ymm4launcher.json")));
    }

    [Fact]
    public async Task 入れたプラグインは復元先の記録に加わる()
    {
        await SeedSourceAsync();
        var manifest = await EnvironmentArchive.ExportAsync(source, null, null, new ExportOptions
        {
            SelectedPaths = ["user/plugin"],
            RedownloadGitHubPlugins = false,
        }, ArchivePath, null, Token);
        await EnvironmentArchive.RestoreFilesAsync(ArchivePath, target, null, Token);

        await EnvironmentArchive.RegisterIncludedPluginsAsync(target, manifest, Token);

        var installed = await InstalledManifestStore.LoadAsync(target, Token);
        var record = Assert.Single(installed.Plugins);
        Assert.Equal("owner.gh", record.Id);
        Assert.Equal("1.0.0", record.Version);
        Assert.True(record.Pinned);
        Assert.Equal(["owner.gh/Gh.dll"], record.Files);
    }

    [Fact]
    public async Task 形式の違うファイルや新しい形式は読まない()
    {
        var notZip = temp.WriteFile("bad.ymm4env", "not zip");
        await Assert.ThrowsAsync<LauncherException>(() => EnvironmentArchive.ReadManifestAsync(notZip, Token));

        var noManifest = ZipBuilder.Create(temp.Combine("nomanifest.ymm4env"), ("user/a.txt", "a"));
        await Assert.ThrowsAsync<LauncherException>(() => EnvironmentArchive.ReadManifestAsync(noManifest, Token));

        var future = ZipBuilder.Create(temp.Combine("future.ymm4env"), (EnvironmentManifest.FileName, "{\"schemaVersion\":99}"));
        var exception = await Assert.ThrowsAsync<LauncherException>(() => EnvironmentArchive.ReadManifestAsync(future, Token));
        Assert.Contains("更新", exception.Message);
    }

    [Fact]
    public async Task 同じ版のリリースを探し無ければ最新を返す()
    {
        const string releases = """
            [
              {"tag_name":"v1.1.0","draft":false,"prerelease":false,"published_at":"2026-02-01T00:00:00Z","assets":[{"name":"Gh.ymme","browser_download_url":"https://example.com/1.1.ymme","size":1,"digest":"sha256:BBBB"}]},
              {"tag_name":"v1.0.0","draft":false,"prerelease":false,"published_at":"2026-01-01T00:00:00Z","assets":[{"name":"Gh.ymme","browser_download_url":"https://example.com/1.0.ymme","size":1}]}
            ]
            """;
        var handler = new FakeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(releases, Encoding.UTF8, "application/json") });
        var client = new GitHubClient(new HttpClient(handler) { BaseAddress = new Uri("https://api.github.com/") }, null);
        var plugin = new EnvironmentPlugin { Id = "owner.gh", Version = "1.0.0", Repository = "https://github.com/owner/gh", AssetName = "Gh.ymme", Sha256 = new string('a', 64), Source = PluginSource.Github };

        var exact = await PluginReleaseResolver.ResolveAsync(client, plugin, Token);
        Assert.True(exact.SameVersion);
        Assert.Equal("https://example.com/1.0.ymme", exact.Url);
        Assert.Equal(new string('a', 64), exact.Sha256);

        var missing = await PluginReleaseResolver.ResolveAsync(client, plugin with { Version = "0.9.0" }, Token);
        Assert.False(missing.SameVersion);
        Assert.Equal("1.1.0", missing.Version);
        Assert.Equal("bbbb", missing.Sha256);
    }

    private async Task SeedSourceAsync()
    {
        temp.WriteFile("source/user/setting/YukkuriMovieMaker.Settings.json", "settings");
        temp.WriteFile("source/user/layout/a.json", "layout");
        temp.WriteFile("source/user/dictionary/words.txt", "words");
        temp.WriteFile("source/user/plugin/owner.gh/Gh.dll", "gh");
        temp.WriteFile("source/user/plugin/booth.1/Booth.dll", "booth");
        temp.WriteFile("source/user/plugin/Manual.dll", "manual");
        temp.WriteFile("source/user/plugin/.ymm4launcher-backup/owner.gh/0.9/Gh.dll", "old");
        var manifest = new InstalledManifest()
            .With(new InstalledPluginRecord { Id = "owner.gh", Name = "Gh", Version = "1.0.0", Source = PluginSource.Github, Repository = "https://github.com/owner/gh", Pinned = true, Files = ["owner.gh/Gh.dll"] })
            .With(new InstalledPluginRecord { Id = "booth.1", Name = "Booth", Version = "2", Source = PluginSource.Booth, Files = ["booth.1/Booth.dll"] });
        await InstalledManifestStore.SaveAsync(source, manifest, Token);
    }

    private static List<string> ReadEntryNames(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        return archive.Entries.Select(entry => entry.FullName).ToList();
    }

    private static void Write(ZipArchive zip, string name, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(content);
    }
}
