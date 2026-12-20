namespace YMM4Launcher.Core.Tests;

public class AppInfoTests
{
    [Fact]
    public void VersionHasThreeParts()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+$", AppInfo.Version);
    }
}
