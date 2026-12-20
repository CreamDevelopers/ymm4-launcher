using IndexBuilder.Sources;
using YMM4Launcher.Core.GitHub;
using YMM4Launcher.Core.Plugins;

namespace IndexBuilder.Tests;

public class CatalogTests
{
    private const string ManjuboxYaml = """
        - type: 映像エフェクト, 動画出力
          date: 2026-12-16
          name: カラー
          url: https://github.com/Owner/ColorPlugin
          author: そら
          authorUrl: https://x.com/sora
          description: 色を変えます。
          links:
          - https://x.com/sora/status/1

        - type: ツール
          date: 2026-12-10
          name: カラー（別記事）
          url: https://github.com/owner/colorplugin/releases
          author: そら
          authorUrl: https://x.com/sora
          description: 重複

        - type: 映像エフェクト
          date: 2026-12-20
          name: ぼかし
          url: https://someone.booth.pm/items/9444978
          author: いしにみ
          authorUrl: https://x.com/isinimi
          description: ぼかします。

        - type: その他
          date: 2026-12-09
          name: 非表示
          url: https://github.com/hidden/Lib
          author: a
          authorUrl: https://github.com/hidden
          description: 隠し
          isEnabled: false

        - type: 図形
          date: 2026-12-01
          name: ドライブ
          url: https://drive.google.com/file/d/abc/view?usp=sharing
          author: b
          authorUrl: https://x.com/b
          description: ドライブ配布
        """;

    [Fact]
    public void Manjuboxの重複をまとめて非表示の項目を除く()
    {
        var candidates = Catalog.Build(Manjubox.Parse(ManjuboxYaml), [], new OverridesFile());

        Assert.Equal(3, candidates.Count);
        var color = candidates[0];
        Assert.Equal("owner.colorplugin", color.Id);
        Assert.Equal("カラー", color.Name);
        Assert.Equal(PluginSource.Github, color.Source);
        Assert.Equal("https://github.com/Owner/ColorPlugin", color.Repository!.Url);
        Assert.Equal(["映像エフェクト", "動画出力", "ツール"], color.Types);
        Assert.DoesNotContain(candidates, candidate => candidate.Name == "非表示");
    }

    [Fact]
    public void GitHub以外は配布元を判定しリポジトリを持たない()
    {
        var candidates = Catalog.Build(Manjubox.Parse(ManjuboxYaml), [], new OverridesFile());

        var booth = Assert.Single(candidates, candidate => candidate.Name == "ぼかし");
        Assert.Equal(PluginSource.Booth, booth.Source);
        Assert.Equal("booth.9444978", booth.Id);
        Assert.Null(booth.Repository);

        var drive = Assert.Single(candidates, candidate => candidate.Name == "ドライブ");
        Assert.Equal(PluginSource.Other, drive.Source);
        Assert.StartsWith("web.", drive.Id);
        Assert.True(PluginSourceInfo.IsValidId(drive.Id));
    }

    [Fact]
    public void Topicのリポジトリは未登録のものだけ追加しフォークは除く()
    {
        GitHubRepositoryInfo[] topic =
        [
            Repo("Owner", "ColorPlugin", "Topic側の説明"),
            Repo("newbie", "NewPlugin", "新しい"),
            Repo("forker", "ColorPlugin", "フォーク", fork: true),
        ];

        var candidates = Catalog.Build(Manjubox.Parse(ManjuboxYaml), topic, new OverridesFile());

        Assert.Equal(4, candidates.Count);
        Assert.Equal("色を変えます。", candidates.Single(candidate => candidate.Id == "owner.colorplugin").Description);
        var added = candidates.Single(candidate => candidate.Id == "newbie.newplugin");
        Assert.Equal("NewPlugin", added.Name);
        Assert.Equal("newbie", added.Author);
        Assert.Empty(added.Types);
    }

    [Fact]
    public void Overridesで除外と上書きと追加ができる()
    {
        var overrides = Overrides.Parse("""
            plugins:
              - id: owner.colorplugin
                name: カラー管理
                types: [映像エフェクト]
                assetPattern: "*-x64.zip"
                ymm4:
                  min: 4.40.0.0
              - url: https://someone.booth.pm/items/9444978
                exclude: true
              - repository: https://github.com/extra/ExtraPlugin
                name: 追加分
                description: overridesで追加
            """);

        var candidates = Catalog.Build(Manjubox.Parse(ManjuboxYaml), [], overrides);

        var color = candidates.Single(candidate => candidate.Id == "owner.colorplugin");
        Assert.Equal("カラー管理", color.Name);
        Assert.Equal(["映像エフェクト"], color.Types);
        Assert.Equal("*-x64.zip", color.AssetPattern);
        Assert.Equal("4.40.0.0", color.Ymm4!.Min);
        Assert.Null(color.Ymm4.Max);
        Assert.DoesNotContain(candidates, candidate => candidate.Source == PluginSource.Booth);
        var extra = candidates.Single(candidate => candidate.Id == "extra.extraplugin");
        Assert.Equal("追加分", extra.Name);
        Assert.Equal("extra", extra.Author);
        Assert.Equal(PluginSource.Github, extra.Source);
    }

    [Fact]
    public void Overridesの項目に特定する値がなければエラーにする()
    {
        var exception = Assert.Throws<YMM4Launcher.Core.LauncherException>(() => Overrides.Parse("""
            plugins:
              - name: 名前だけ
            """));
        Assert.Contains("1 件目", exception.Message);
    }

    [Fact]
    public void 空のOverridesも読める()
    {
        Assert.Empty(Overrides.Parse("plugins: []").Plugins);
        Assert.Empty(Overrides.Parse("").Plugins);
    }

    [Fact]
    public void 壊れたYAMLは行番号付きで知らせる()
    {
        var exception = Assert.Throws<YMM4Launcher.Core.LauncherException>(() => Manjubox.Parse("- type: [a\n  name: b"));
        Assert.Contains("行目", exception.Message);
    }

    private static GitHubRepositoryInfo Repo(string owner, string name, string description, bool fork = false) => new()
    {
        Name = name,
        FullName = $"{owner}/{name}",
        Description = description,
        HtmlUrl = $"https://github.com/{owner}/{name}",
        Fork = fork,
        Owner = new GitHubOwner { Login = owner, HtmlUrl = $"https://github.com/{owner}" },
    };
}
