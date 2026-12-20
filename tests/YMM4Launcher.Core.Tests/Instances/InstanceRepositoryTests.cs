using YMM4Launcher.Core.Instances;
using YMM4Launcher.Core.Tests.TestSupport;

namespace YMM4Launcher.Core.Tests.Instances;

public class InstanceRepositoryTests
{
    [Fact]
    public async Task AddPersistsAndReloads()
    {
        using var temp = new TempDirectory();
        var folder = temp.CreateYmm4("YMM4-A");
        var repository = new InstanceRepository(temp.Combine("instances.json"));

        var added = await repository.AddAsync(folder, memo: "横動画用", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("YMM4-A", added.Name);
        Assert.Equal("横動画用", added.Memo);

        var reloaded = new InstanceRepository(temp.Combine("instances.json"));
        await reloaded.LoadAsync(TestContext.Current.CancellationToken);
        var single = Assert.Single(reloaded.Instances);
        Assert.Equal(added.Id, single.Id);
        Assert.Equal(Ymm4Folder.NormalizePath(folder), single.Path);
    }

    [Fact]
    public async Task AddReadsFileVersion()
    {
        using var temp = new TempDirectory();
        var folder = temp.CreateYmm4("YMM4-V", withVersion: true);
        var repository = new InstanceRepository(temp.Combine("instances.json"));

        var added = await repository.AddAsync(folder, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(string.IsNullOrEmpty(added.Version));
    }

    [Fact]
    public async Task AddRejectsFolderWithoutExe()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("not-ymm4"));
        var repository = new InstanceRepository(temp.Combine("instances.json"));

        var exception = await Assert.ThrowsAsync<LauncherException>(() => repository.AddAsync(temp.Combine("not-ymm4"), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Contains(Ymm4Folder.ExecutableName, exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AddRejectsEmptyPath(string path)
    {
        using var temp = new TempDirectory();
        var repository = new InstanceRepository(temp.Combine("instances.json"));

        await Assert.ThrowsAsync<LauncherException>(() => repository.AddAsync(path, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AddRejectsDuplicateIgnoringCaseAndTrailingSeparator()
    {
        using var temp = new TempDirectory();
        var folder = temp.CreateYmm4("Dup");
        var repository = new InstanceRepository(temp.Combine("instances.json"));
        await repository.AddAsync(folder, cancellationToken: TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<LauncherException>(() => repository.AddAsync(folder.ToUpperInvariant() + Path.DirectorySeparatorChar, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Single(repository.Instances);
    }

    [Fact]
    public async Task UpdateChangesNameAndMemo()
    {
        using var temp = new TempDirectory();
        var repository = new InstanceRepository(temp.Combine("instances.json"));
        var added = await repository.AddAsync(temp.CreateYmm4("A"), cancellationToken: TestContext.Current.CancellationToken);

        var updated = await repository.UpdateAsync(added.Id, "  ショート用 ", "メモ", TestContext.Current.CancellationToken);

        Assert.Equal("ショート用", updated.Name);
        Assert.Equal("メモ", updated.Memo);
        await Assert.ThrowsAsync<LauncherException>(() => repository.UpdateAsync(added.Id, " ", "", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RemoveKeepsFiles()
    {
        using var temp = new TempDirectory();
        var folder = temp.CreateYmm4("Keep");
        var repository = new InstanceRepository(temp.Combine("instances.json"));
        var added = await repository.AddAsync(folder, cancellationToken: TestContext.Current.CancellationToken);

        await repository.RemoveAsync(added.Id, TestContext.Current.CancellationToken);

        Assert.Empty(repository.Instances);
        Assert.True(File.Exists(Ymm4Folder.GetExecutablePath(folder)));
        await Assert.ThrowsAsync<LauncherException>(() => repository.RemoveAsync(added.Id, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task LoadWithoutFileGivesEmptyList()
    {
        using var temp = new TempDirectory();
        var repository = new InstanceRepository(temp.Combine("missing", "instances.json"));

        await repository.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Empty(repository.Instances);
    }

    [Fact]
    public async Task LoadBrokenJsonThrowsLauncherException()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("instances.json", "{ not json");
        var repository = new InstanceRepository(path);

        await Assert.ThrowsAsync<LauncherException>(() => repository.LoadAsync(TestContext.Current.CancellationToken));
    }
}
