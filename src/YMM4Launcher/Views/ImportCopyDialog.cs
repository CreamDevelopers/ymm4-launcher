using YMM4Launcher.Core;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.FileSystem;
using YMM4Launcher.Core.Instances;
using YMM4Launcher.Services;

namespace YMM4Launcher.Views;

// 既存のYMM4を別の場所へコピーして登録する。コピーが終わるまでダイアログを閉じない
public sealed class ImportCopyDialog
{
    private readonly DialogService dialogs;
    private readonly TextBox sourceBox = new() { IsReadOnly = true, PlaceholderText = "コピー元のYMM4フォルダ" };
    private readonly TextBox parentBox = new() { IsReadOnly = true, PlaceholderText = "コピー先の親フォルダ" };
    private readonly TextBox nameBox = new() { PlaceholderText = "フォルダ名" };
    private readonly TextBlock messageText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar progressBar = new() { Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed };
    private CancellationTokenSource? copyCancellation;
    private (string Destination, string Name)? result;

    public ImportCopyDialog(DialogService dialogs)
    {
        this.dialogs = dialogs;
    }

    public async Task<(string Destination, string Name)?> RunAsync()
    {
        var dialog = dialogs.CreateDialog("既存のYMM4をコピーして登録", BuildContent());
        dialog.PrimaryButtonText = "コピー";
        dialog.CloseButtonText = "キャンセル";
        dialog.DefaultButton = ContentDialogButton.Primary;
        dialog.PrimaryButtonClick += async (sender, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                args.Cancel = !await CopyAsync(sender);
            }
            finally
            {
                deferral.Complete();
            }
        };
        dialog.CloseButtonClick += (_, args) =>
        {
            if (copyCancellation is not null)
            {
                copyCancellation.Cancel();
                args.Cancel = true;
            }
        };

        await dialogs.ShowAsync(dialog);
        return result;
    }

    private Grid BuildContent()
    {
        var grid = new Grid { Width = 520, RowSpacing = 6, ColumnSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var i = 0; i < 5; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        AddRow(grid, 0, "コピー元", sourceBox, CreatePickButton(async () =>
        {
            var folder = await dialogs.PickFolderAsync();
            if (folder is null)
            {
                return;
            }

            if (!Ymm4Folder.IsYmm4Folder(folder))
            {
                messageText.Text = $"{Ymm4Folder.ExecutableName} がないフォルダです。";
                return;
            }

            sourceBox.Text = folder;
            if (string.IsNullOrWhiteSpace(nameBox.Text))
            {
                nameBox.Text = $"{InstanceRepository.CreateDefaultName(folder)} - コピー";
            }

            if (string.IsNullOrWhiteSpace(parentBox.Text))
            {
                parentBox.Text = Path.GetDirectoryName(Ymm4Folder.NormalizePath(folder)) ?? string.Empty;
            }

            messageText.Text = string.Empty;
        }));
        AddRow(grid, 1, "コピー先", parentBox, CreatePickButton(async () =>
        {
            var folder = await dialogs.PickFolderAsync();
            if (folder is not null)
            {
                parentBox.Text = folder;
            }
        }));
        AddRow(grid, 2, "フォルダ名", nameBox, null);

        Grid.SetRow(progressBar, 3);
        Grid.SetColumnSpan(progressBar, 3);
        grid.Children.Add(progressBar);
        Grid.SetRow(messageText, 4);
        Grid.SetColumnSpan(messageText, 3);
        grid.Children.Add(messageText);
        return grid;
    }

    private async Task<bool> CopyAsync(ContentDialog dialog)
    {
        var source = sourceBox.Text;
        var name = nameBox.Text.Trim();
        if (!Ymm4Folder.IsYmm4Folder(source))
        {
            messageText.Text = "コピー元のYMM4フォルダを選んでください。";
            return false;
        }

        if (string.IsNullOrWhiteSpace(parentBox.Text) || !Directory.Exists(parentBox.Text))
        {
            messageText.Text = "コピー先の親フォルダを選んでください。";
            return false;
        }

        if (string.IsNullOrEmpty(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or "..")
        {
            messageText.Text = "フォルダ名に使えない文字が含まれています。";
            return false;
        }

        var destination = Path.Combine(parentBox.Text, name);
        copyCancellation = new CancellationTokenSource();
        dialog.IsPrimaryButtonEnabled = false;
        progressBar.Visibility = Visibility.Visible;
        try
        {
            var progress = new Progress<CopyProgress>(value =>
            {
                progressBar.Value = value.Ratio;
                messageText.Text = $"コピー中 {value.CopiedBytes / 1024 / 1024} / {value.TotalBytes / 1024 / 1024} MB  {value.CurrentFile}";
            });
            var copied = await InstanceImporter.CopyAsync(source, destination, progress, copyCancellation.Token);
            result = (copied, name);
            return true;
        }
        catch (OperationCanceledException)
        {
            messageText.Text = "コピーを中止しました。コピー先には何も残していません。";
            return false;
        }
        catch (LauncherException exception)
        {
            Log.Warning(exception.Message, exception.InnerException);
            messageText.Text = exception.Message;
            return false;
        }
        finally
        {
            copyCancellation = null;
            dialog.IsPrimaryButtonEnabled = true;
            progressBar.Visibility = Visibility.Collapsed;
        }
    }

    private static void AddRow(Grid grid, int row, string label, FrameworkElement input, Button? button)
    {
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(text, row);
        grid.Children.Add(text);
        Grid.SetRow(input, row);
        Grid.SetColumn(input, 1);
        Grid.SetColumnSpan(input, button is null ? 2 : 1);
        grid.Children.Add(input);
        if (button is not null)
        {
            Grid.SetRow(button, row);
            Grid.SetColumn(button, 2);
            grid.Children.Add(button);
        }
    }

    private static Button CreatePickButton(Func<Task> onClick)
    {
        var button = new Button { Content = "選択..." };
        button.Click += async (_, _) => await onClick();
        return button;
    }
}
