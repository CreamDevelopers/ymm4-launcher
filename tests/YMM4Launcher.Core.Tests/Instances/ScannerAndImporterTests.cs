using YMM4Launcher.Core.Instances;
using YMM4Launcher.Core.Tests.TestSupport;

namespace YMM4Launcher.Core.Tests.Instances;

public class ScannerAndImporterTests
{
    [Fact]
    public async Task ScanFindsNestedFoldersAndDoesNotDescendIntoFound()
    {
        using var temp = new TempDirectory();
        var a = temp.CreateYmm4(Path.Combine("videos", "A"));
        var b = temp.CreateYmm4(Path.Combine("deep", "x", "y", "B"));
        temp.CreateYmm4(Path.Combine("videos", "A", "nested"));

        var found = await Ymm4Scanner.ScanAsync(temp.Path, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(new[] { a, b }.Select(Ymm4Folder.NormalizePath).Order(StringComparer.OrdinalIgnoreCase), found);
    }

    [Fact]
    public async Task ScanRespectsMaxDepth()
    {
        using var temp = new TempDirectory();
        temp.CreateYmm4(Path.Combine("1", "2", "3", "Deep"));

        var shallow = await Ymm4Scanner.ScanAsync(temp.Path, maxDepth: 2, cancellationToken: TestContext.Current.CancellationToken);
        var deep = await Ymm4Scanner.ScanAsync(temp.Path, maxDepth: 4, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Empty(shallow);
        Assert.Single(deep);
    }

    [Fact]
    public async Task ScanMissingRootThrows()
    {
        await Assert.ThrowsAsync<LauncherException>(() => Ymm4Scanner.ScanAsync(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ScanHonorsCancellation()
    {
        using var temp = new TempDirectory();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ymm4Scanner.ScanAsync(temp.Path, cancellationToken: cts.Token));
    }

    [Fact]
    public async Task ImportCopiesEverythingAndKeepsSource()
    {
        using var temp = new TempDirectory();
        var source = temp.CreateYmm4("src");
        temp.WriteFile(Path.Combine("src", "user", "setting", "a.json"), "{}");
        temp.WriteFile(Path.Combine("src", "user", "plugin", "P", "P.dll"), "dll");
        var destination = temp.Combine("dest", "copy");

        var result = await InstanceImporter.CopyAsync(source, destination, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Ymm4Folder.NormalizePath(destination), result);
        Assert.True(Ymm4Folder.IsYmm4Folder(result));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(result, "user", "setting", "a.json")));
        Assert.Equal("dll", File.ReadAllText(Path.Combine(result, "user", "plugin", "P", "P.dll")));
        Assert.True(File.Exists(Path.Combine(source, "user", "plugin", "P", "P.dll")));
        Assert.Empty(Directory.GetDirectories(temp.Combine("dest"), ".*"));
    }

    [Fact]
    public async Task ImportRejectsNonEmptyDestination()
    {
        using var temp = new TempDirectory();
        var source = temp.CreateYmm4("src");
        temp.WriteFile(Path.Combine("dest", "existing.txt"), "x");

        await Assert.ThrowsAsync<LauncherException>(() => InstanceImporter.CopyAsync(source, temp.Combine("dest"), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("x", File.ReadAllText(temp.Combine("dest", "existing.txt")));
    }

    [Fact]
    public async Task ImportRejectsDestinationInsideSource()
    {
        using var temp = new TempDirectory();
        var source = temp.CreateYmm4("src");

        await Assert.ThrowsAsync<LauncherException>(() => InstanceImporter.CopyAsync(source, Path.Combine(source, "inner"), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ImportCancelledLeavesNoDestination()
    {
        using var temp = new TempDirectory();
        var source = temp.CreateYmm4("src");
        temp.WriteFile(Path.Combine("src", "big.bin"), new string('a', 10000));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => InstanceImporter.CopyAsync(source, temp.Combine("dest"), cancellationToken: cts.Token));

        Assert.False(Directory.Exists(temp.Combine("dest")));
        Assert.Empty(Directory.GetDirectories(temp.Path, ".*"));
    }

    [Fact]
    public void ProcessServiceMatchesByExecutablePath()
    {
        using var temp = new TempDirectory();
        var running = temp.CreateYmm4("running");
        var idle = temp.CreateYmm4("idle");
        var service = new Ymm4ProcessService(new FakeInspector([Ymm4Folder.GetExecutablePath(running).ToUpperInvariant()]));

        Assert.True(service.IsRunning(running));
        Assert.False(service.IsRunning(idle));
        Assert.Throws<Ymm4RunningException>(() => service.EnsureNotRunning(running));
    }

    private sealed class FakeInspector(IReadOnlyList<string> paths) : IProcessInspector
    {
        public IReadOnlyList<string> GetRunningExecutablePaths(string processName) => paths;
    }
}
