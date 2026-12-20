using YMM4Launcher.Core.Plugins;
using YMM4Launcher.Services;
using YMM4Launcher.ViewModels;

namespace YMM4Launcher.Views;

public sealed record InstallTarget(InstanceItemViewModel Instance, string? InstalledVersion);

// 入れる先のYMM4を選ぶ。入っている版と、対応バージョンの範囲外であることを並べて出す
public sealed class InstallTargetDialog
{
    private readonly DialogService dialogs;
    private readonly string title;
    private readonly string pluginName;
    private readonly PluginRelease release;
    private readonly Ymm4Compatibility? compatibility;
    private readonly IReadOnlyList<InstallTarget> targets;
    private readonly Guid? preselected;
    private readonly string primaryText;

    public InstallTargetDialog(
        DialogService dialogs,
        string title,
        string pluginName,
        PluginRelease release,
        Ymm4Compatibility? compatibility,
        IReadOnlyList<InstallTarget> targets,
        Guid? preselected,
        string primaryText = "インストール")
    {
        this.dialogs = dialogs;
        this.title = title;
        this.pluginName = pluginName;
        this.release = release;
        this.compatibility = compatibility;
        this.targets = targets;
        this.preselected = preselected;
        this.primaryText = primaryText;
    }

    public async Task<IReadOnlyList<InstanceItemViewModel>> RunAsync()
    {
        var panel = new StackPanel { Width = 480, Spacing = 4 };
        panel.Children.Add(new TextBlock { Text = $"{pluginName}  {PluginText.Label(release.Version)}{(release.Prerelease ? "（プレリリース）" : string.Empty)}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        if (release.Asset is { } asset)
        {
            panel.Children.Add(new TextBlock { Text = $"{asset.Name}（{PluginText.Size(asset.Size)}）", Style = (Style)Application.Current.Resources["YmmSecondaryTextStyle"] });
        }

        panel.Children.Add(new TextBlock { Text = "入れる先", Style = (Style)Application.Current.Resources["YmmSectionHeaderStyle"] });

        var boxes = new List<(CheckBox Box, InstanceItemViewModel Instance)>();
        var list = new StackPanel();
        foreach (var target in targets)
        {
            var details = new List<string>();
            if (target.InstalledVersion is { } installed)
            {
                details.Add($"導入済み {PluginText.Version(installed)}");
            }

            var compatible = compatibility is null || VersionComparer.IsInRange(target.Instance.Model.Version, compatibility.Min, compatibility.Max);
            if (!compatible)
            {
                details.Add($"YMM4 {target.Instance.VersionText} は対応範囲外です");
            }

            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            label.Children.Add(new TextBlock { Text = target.Instance.Name });
            if (details.Count > 0)
            {
                label.Children.Add(new TextBlock
                {
                    Text = string.Join("・", details),
                    Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[compatible ? "YmmTextSecondaryBrush" : "YmmWarningBrush"],
                });
            }

            var box = new CheckBox { Content = label, IsChecked = target.Instance.Id == preselected };
            ToolTipService.SetToolTip(box, target.Instance.Path);
            boxes.Add((box, target.Instance));
            list.Children.Add(box);
        }

        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 280 });
        if (compatibility is not null && (compatibility.Min is not null || compatibility.Max is not null))
        {
            panel.Children.Add(new TextBlock
            {
                Text = $"対応するYMM4: {compatibility.Min ?? "指定なし"} 〜 {compatibility.Max ?? "指定なし"}",
                Style = (Style)Application.Current.Resources["YmmSecondaryTextStyle"],
            });
        }

        var dialog = dialogs.CreateDialog(title, panel);
        dialog.PrimaryButtonText = primaryText;
        dialog.CloseButtonText = "キャンセル";
        dialog.DefaultButton = ContentDialogButton.Primary;
        void UpdateEnabled() => dialog.IsPrimaryButtonEnabled = boxes.Any(item => item.Box.IsChecked == true);
        foreach (var (box, _) in boxes)
        {
            box.Checked += (_, _) => UpdateEnabled();
            box.Unchecked += (_, _) => UpdateEnabled();
        }

        UpdateEnabled();
        if (await dialogs.ShowAsync(dialog) != ContentDialogResult.Primary)
        {
            return [];
        }

        return boxes.Where(item => item.Box.IsChecked == true).Select(item => item.Instance).ToArray();
    }
}

public sealed class GitHubUrlDialog
{
    private readonly DialogService dialogs;

    public GitHubUrlDialog(DialogService dialogs)
    {
        this.dialogs = dialogs;
    }

    public async Task<GitHubRepository?> RunAsync()
    {
        var input = new TextBox { PlaceholderText = "https://github.com/owner/repo", Width = 440 };
        var error = new TextBlock
        {
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["YmmErrorBrush"],
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = "GitHubのリポジトリのURLを入力してください。最新のリリースから入れます。", TextWrapping = TextWrapping.Wrap, MaxWidth = 440 });
        panel.Children.Add(input);
        panel.Children.Add(error);

        var dialog = dialogs.CreateDialog("GitHubのURLから追加", panel);
        dialog.PrimaryButtonText = "次へ";
        dialog.CloseButtonText = "キャンセル";
        dialog.DefaultButton = ContentDialogButton.Primary;
        GitHubRepository? result = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (GitHubRepository.TryParse(input.Text, out var repository))
            {
                result = repository;
                return;
            }

            error.Text = "GitHubのリポジトリのURLではありません。https://github.com/owner/repo の形で入力してください。";
            error.Visibility = Visibility.Visible;
            args.Cancel = true;
        };

        return await dialogs.ShowAsync(dialog) == ContentDialogResult.Primary ? result : null;
    }
}

// 手動で入れたプラグインを、一覧のどのプラグインとして管理するか選ぶ
public sealed class AdoptDialog
{
    private const int MaxSuggestions = 30;

    private readonly DialogService dialogs;
    private readonly InstalledPlugin plugin;
    private readonly IReadOnlyList<PluginEntry> entries;

    public AdoptDialog(DialogService dialogs, InstalledPlugin plugin, IReadOnlyList<PluginEntry> entries)
    {
        this.dialogs = dialogs;
        this.plugin = plugin;
        this.entries = entries;
    }

    public static PluginEntry? GuessEntry(InstalledPlugin plugin, IEnumerable<PluginEntry> entries)
    {
        var name = Path.GetFileNameWithoutExtension(plugin.Key);
        return entries.FirstOrDefault(entry => entry.Repository is not null
                && GitHubRepository.TryParse(entry.Repository, out var repository)
                && string.Equals(repository.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? entries.FirstOrDefault(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<AdoptRequest?> RunAsync()
    {
        var selected = GuessEntry(plugin, entries);
        var mapRadio = new RadioButton { Content = "一覧のプラグインに対応付ける", GroupName = "adopt", IsChecked = true };
        var localRadio = new RadioButton { Content = "一覧にないプラグインとして管理する（更新の確認はしません）", GroupName = "adopt" };
        var search = new AutoSuggestBox
        {
            PlaceholderText = "プラグインの名前で検索",
            Width = 440,
            HorizontalAlignment = HorizontalAlignment.Left,
            Text = selected?.Name ?? string.Empty,
            DisplayMemberPath = nameof(PluginEntry.Name),
        };
        var selection = new TextBlock { Style = (Style)Application.Current.Resources["YmmSecondaryTextStyle"], TextWrapping = TextWrapping.Wrap, MaxWidth = 440 };
        var version = new TextBox { Header = "入っているバージョン（分かれば）", Width = 200, HorizontalAlignment = HorizontalAlignment.Left, Text = plugin.Version ?? string.Empty };

        void ShowSelection() => selection.Text = selected is null
            ? "対応付けるプラグインが選ばれていません"
            : $"ID: {selected.Id}  作者: {selected.Author ?? "不明"}  最新: {(selected.Latest is { } latest ? PluginText.Label(latest.Version) : "-")}";

        search.TextChanged += (sender, args) =>
        {
            if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
            {
                return;
            }

            var query = sender.Text.Trim();
            sender.ItemsSource = query.Length == 0
                ? null
                : entries.Where(entry => entry.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) || entry.Id.Contains(query, StringComparison.OrdinalIgnoreCase))
                    .Take(MaxSuggestions)
                    .ToList();
        };
        search.SuggestionChosen += (_, args) =>
        {
            selected = args.SelectedItem as PluginEntry;
            ShowSelection();
        };
        mapRadio.Checked += (_, _) => search.IsEnabled = true;
        localRadio.Checked += (_, _) => search.IsEnabled = false;
        ShowSelection();

        var panel = new StackPanel { Spacing = 6, Width = 460 };
        panel.Children.Add(new TextBlock { Text = $"「{plugin.DisplayName}」をランチャーの管理下に入れます。フォルダの名前はIDに変わります。", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(mapRadio);
        panel.Children.Add(search);
        panel.Children.Add(selection);
        panel.Children.Add(localRadio);
        panel.Children.Add(version);

        var dialog = dialogs.CreateDialog("管理下に入れる", panel);
        dialog.PrimaryButtonText = "管理下に入れる";
        dialog.CloseButtonText = "キャンセル";
        dialog.DefaultButton = ContentDialogButton.Primary;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (mapRadio.IsChecked == true && selected is null)
            {
                selection.Text = "一覧から対応するプラグインを選んでください。見つからないときは「一覧にないプラグインとして管理する」を選んでください。";
                args.Cancel = true;
            }
        };

        if (await dialogs.ShowAsync(dialog) != ContentDialogResult.Primary)
        {
            return null;
        }

        var versionText = string.IsNullOrWhiteSpace(version.Text) ? null : version.Text.Trim();
        if (mapRadio.IsChecked == true && selected is not null)
        {
            return new AdoptRequest
            {
                Id = selected.Id,
                Name = selected.Name,
                Version = versionText,
                Source = selected.Source,
                Repository = selected.Repository,
                PageUrl = selected.PageUrl,
            };
        }

        return new AdoptRequest
        {
            Id = PluginInstaller.CreateLocalId(plugin.Key),
            Name = plugin.DisplayName,
            Version = versionText,
            Source = PluginSource.Local,
        };
    }
}
