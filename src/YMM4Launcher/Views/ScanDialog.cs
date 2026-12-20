using YMM4Launcher.Core;
using YMM4Launcher.Core.Instances;
using YMM4Launcher.Services;

namespace YMM4Launcher.Views;

public sealed class ScanDialog
{
    private readonly string root;
    private readonly DialogService dialogs;
    private readonly CancellationTokenSource cancellation = new();
    private readonly List<(CheckBox Box, string Path)> candidates = [];

    public ScanDialog(string root, DialogService dialogs)
    {
        this.root = root;
        this.dialogs = dialogs;
    }

    public async Task<IReadOnlyList<string>> RunAsync()
    {
        var status = new TextBlock { Text = $"検索中: {root}", TextTrimming = TextTrimming.CharacterEllipsis };
        var progress = new ProgressBar { IsIndeterminate = true, Margin = new Thickness(0, 6, 0, 0) };
        var list = new StackPanel { Spacing = 0 };
        var scroller = new ScrollViewer { Content = list, MaxHeight = 320, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
        var panel = new StackPanel { Width = 520 };
        panel.Children.Add(status);
        panel.Children.Add(progress);
        panel.Children.Add(scroller);

        var dialog = dialogs.CreateDialog("フォルダからYMM4を検出", panel);
        dialog.PrimaryButtonText = "登録";
        dialog.CloseButtonText = "キャンセル";
        dialog.IsPrimaryButtonEnabled = false;
        dialog.DefaultButton = ContentDialogButton.Primary;
        dialog.CloseButtonClick += (_, _) => cancellation.Cancel();

        var showTask = dialogs.ShowAsync(dialog);
        await ScanIntoAsync(status, progress, list, scroller, dialog);
        var result = await showTask;
        if (result != ContentDialogResult.Primary)
        {
            return [];
        }

        return candidates.Where(candidate => candidate.Box.IsChecked == true && candidate.Box.IsEnabled).Select(candidate => candidate.Path).ToList();
    }

    private async Task ScanIntoAsync(TextBlock status, ProgressBar progress, StackPanel list, ScrollViewer scroller, ContentDialog dialog)
    {
        try
        {
            var reporter = new Progress<ScanProgress>(value => status.Text = $"検索中（{value.ScannedDirectories}フォルダ、{value.FoundCount}件）: {value.CurrentDirectory}");
            var found = await Ymm4Scanner.ScanAsync(root, Ymm4Scanner.DefaultMaxDepth, reporter, cancellation.Token);
            progress.Visibility = Visibility.Collapsed;
            if (found.Count == 0)
            {
                status.Text = "YMM4は見つかりませんでした";
                return;
            }

            var newCount = 0;
            foreach (var path in found)
            {
                var registered = AppServices.Current.Instances.IsRegistered(path);
                var version = Ymm4Folder.ReadVersion(path);
                var box = new CheckBox
                {
                    Content = registered ? $"{path}（登録済み）" : version is null ? path : $"{path}（v{version}）",
                    IsChecked = !registered,
                    IsEnabled = !registered,
                };
                if (!registered)
                {
                    newCount++;
                }

                candidates.Add((box, path));
                list.Children.Add(box);
            }

            status.Text = $"{found.Count}件見つかりました。登録するものを選んでください。";
            scroller.Visibility = Visibility.Visible;
            dialog.IsPrimaryButtonEnabled = newCount > 0;
        }
        catch (OperationCanceledException)
        {
            status.Text = "中止しました";
        }
        catch (LauncherException exception)
        {
            progress.Visibility = Visibility.Collapsed;
            status.Text = exception.Message;
        }
    }
}
