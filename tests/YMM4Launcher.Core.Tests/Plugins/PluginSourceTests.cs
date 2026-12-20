using YMM4Launcher.Core.Plugins;

namespace YMM4Launcher.Core.Tests.Plugins;

public class PluginSourceTests
{
    [Theory]
    [InlineData("https://github.com/Owner/Repo", "Owner", "Repo")]
    [InlineData("https://github.com/owner/repo/releases/tag/v1", "owner", "repo")]
    [InlineData("https://github.com/owner/repo.git", "owner", "repo")]
    [InlineData("github.com/owner/repo", "owner", "repo")]
    [InlineData("https://www.github.com/owner/my.repo-1_x/", "owner", "my.repo-1_x")]
    public void GitHubのURLからリポジトリを読み取る(string url, string owner, string name)
    {
        Assert.True(GitHubRepository.TryParse(url, out var repository));
        Assert.Equal(owner, repository.Owner);
        Assert.Equal(name, repository.Name);
        Assert.Equal($"{owner}.{name}".ToLowerInvariant(), repository.Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://github.com/owner")]
    [InlineData("https://gitlab.com/owner/repo")]
    [InlineData("ftp://github.com/owner/repo")]
    [InlineData("https://github.com/owner/re po")]
    [InlineData("https://evilgithub.com/owner/repo")]
    public void GitHubのリポジトリでないURLは受け付けない(string? url)
    {
        Assert.False(GitHubRepository.TryParse(url, out _));
    }

    [Theory]
    [InlineData("https://github.com/a/b", PluginSource.Github)]
    [InlineData("https://someone.booth.pm/items/1", PluginSource.Booth)]
    [InlineData("https://booth.pm/ja/items/1", PluginSource.Booth)]
    [InlineData("https://drive.google.com/x", PluginSource.Other)]
    [InlineData("https://notbooth.pm.example.com/", PluginSource.Other)]
    public void 配布元を判定する(string url, PluginSource expected)
    {
        Assert.Equal(expected, PluginSourceInfo.Classify(url));
    }

    [Fact]
    public void IDはフォルダ名に使える形にする()
    {
        Assert.Equal("owner.repo", PluginSourceInfo.CreateId("https://github.com/Owner/Repo"));
        Assert.Equal("booth.123", PluginSourceInfo.CreateId("https://x.booth.pm/items/123"));
        var web = PluginSourceInfo.CreateId("https://drive.google.com/file/d/abc");
        Assert.Matches("^web\\.[0-9a-f]{12}$", web);
        Assert.Equal(web, PluginSourceInfo.CreateId("https://drive.google.com/file/d/abc"));
        Assert.True(PluginSourceInfo.IsValidId(web));
        Assert.False(PluginSourceInfo.IsValidId(".."));
        Assert.False(PluginSourceInfo.IsValidId("a/b"));
        Assert.False(PluginSourceInfo.IsValidId("A"));
    }

    [Fact]
    public void アセットはymme_zip_dllの順に選ぶ()
    {
        string[] names = ["readme.md", "plugin.DLL", "plugin.zip", "plugin.ymme"];
        Assert.Equal("plugin.ymme", AssetSelector.Select(names, name => name));
        Assert.Equal("plugin.zip", AssetSelector.Select(names[..3], name => name));
        Assert.Equal("plugin.DLL", AssetSelector.Select(names[..2], name => name));
        Assert.Null(AssetSelector.Select(names[..1], name => name));
        Assert.Equal("plugin.zip", AssetSelector.Select(names, name => name, "*.zip"));
        Assert.Null(AssetSelector.Select(names, name => name, "other-*.zip"));
    }
}
