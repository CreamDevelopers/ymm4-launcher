using YMM4Launcher.Core;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.Instances;
using YMM4Launcher.Services;

namespace YMM4Launcher.Views;

// 作者のGitHubのリリースからYMM4を選んでダウンロードし、展開して登録する。終わるまでダイアログを閉じない
public sealed class Ymm4InstallDialog
{
    private readonly DialogService dialogs;
    private readonly AppServices services;
    private readonly ComboBox versionBox = new() { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "読み込み中..." };
    private readonly RadioButton fullButton = new() { Content = "通常版", GroupName = "Ymm4Edition", IsChecked = true };
    private readonly RadioButton liteButton = new() { Content = "Lite版", GroupName = "Ymm4Edition" };
    private readonly TextBlock sizeText = new() { Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["YmmTextSecondaryBrush"] };
    private readonly TextBox parentBox = new() { PlaceholderText = "インストール先の親フォルダ" };
    private readonly TextBox nameBox = new() { PlaceholderText = "フォルダ名" };
    private readonly TextBlock messageText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar progressBar = new() { Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed };
    private IReadOnlyList<Ymm4Release> releases = [];
    private string? suggestedName;
    private CancellationTokenSource? installCancellation;
    private (string Path, string Name)? result;

    public Ymm4InstallDialog(DialogService dialogs, AppServices services)
    {
        this.dialogs = dialogs;
        this.services = services;
    }

    public static string DefaultParentFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "YMM4");

    public async Task<(string Path, string Name)?> RunAsync()
    {
        var dialog = dialogs.CreateDialog("YMM4をダウンロードしてインストール", BuildContent());
        dialog.PrimaryButtonText = "インストール";
        dialog.CloseButtonText = "キャンセル";
        dialog.DefaultButton = ContentDialogButton.Primary;
        dialog.IsPrimaryButtonEnabled = false;
        dialog.Opened += async (sender, _) => await LoadReleasesAsync(sender);
        dialog.PrimaryButtonClick += async (sender, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                args.Cancel = !await InstallAsync(sender);
            }
            finally
            {
                deferral.Complete();
            }
        };
        dialog.CloseButtonClick += (_, args) =>
        {
            if (installCancellation is not null)
            {
                installCancellation.Cancel();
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
        for (var i = 0; i < 8; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        AddRow(grid, 0, "バージョン", versionBox, null);
        var editions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        editions.Children.Add(fullButton);
        editions.Children.Add(liteButton);
        editions.Children.Add(sizeText);
        sizeText.VerticalAlignment = VerticalAlignment.Center;
        AddRow(grid, 1, "種類", editions, null);

        var note = new TextBlock
        {
            Text = "商用利用などでは、通常版・Lite版とも別途ライセンスが必要になる場合があります。公式サイトの案内を確認してください。",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["YmmTextSecondaryBrush"],
        };
        Grid.SetRow(note, 2);
        Grid.SetColumn(note, 1);
        Grid.SetColumnSpan(note, 2);
        grid.Children.Add(note);

        parentBox.Text = DefaultParentFolder;
        AddRow(grid, 3, "インストール先", parentBox, CreatePickButton(async () =>
        {
            var folder = await dialogs.PickFolderAsync();
            if (folder is not null)
            {
                parentBox.Text = folder;
            }
        }));
        AddRow(grid, 4, "フォルダ名", nameBox, null);

        var source = new HyperlinkButton
        {
            Content = "配布元: " + Ymm4Distribution.ReleasesPageUrl,
            NavigateUri = new Uri(Ymm4Distribution.ReleasesPageUrl),
            Padding = new Thickness(0),
        };
        Grid.SetRow(source, 5);
        Grid.SetColumn(source, 1);
        Grid.SetColumnSpan(source, 2);
        grid.Children.Add(source);

        Grid.SetRow(progressBar, 6);
        Grid.SetColumnSpan(progressBar, 3);
        grid.Children.Add(progressBar);
        Grid.SetRow(messageText, 7);
        Grid.SetColumnSpan(messageText, 3);
        grid.Children.Add(messageText);

        versionBox.SelectionChanged += (_, _) => OnSelectionChanged();
        fullButton.Checked += (_, _) => OnSelectionChanged();
        liteButton.Checked += (_, _) => OnSelectionChanged();
        return grid;
    }

    private async Task LoadReleasesAsync(ContentDialog dialog)
    {
        messageText.Text = "バージョンの一覧を取得しています...";
        try
        {
            releases = await Ymm4Distribution.GetReleasesAsync(services.CreateGitHubClient());
        }
        catch (LauncherException exception)
        {
            Log.Warning(exception.Message, exception.InnerException);
            versionBox.PlaceholderText = "取得できませんでした";
            messageText.Text = $"{exception.Message} 配布元のページから手動でダウンロードすることもできます。";
            return;
        }

        if (releases.Count == 0)
        {
            versionBox.PlaceholderText = "見つかりません";
            messageText.Text = "ダウンロードできるバージョンが見つかりませんでした。配布元のページを確認してください。";
            return;
        }

        foreach (var release in releases)
        {
            var label = $"{release.Version}  {release.PublishedAt?.ToLocalTime():yyyy/MM/dd}";
            if (release.Prerelease)
            {
                label += "（プレリリース）";
            }

            versionBox.Items.Add(label);
        }

        var latest = releases.Select((release, index) => (release, index)).FirstOrDefault(item => !item.release.Prerelease);
        versionBox.SelectedIndex = latest.release is null ? 0 : latest.index;
        messageText.Text = string.Empty;
        dialog.IsPrimaryButtonEnabled = true;
    }

    private Ymm4Release? SelectedRelease =>
        versionBox.SelectedIndex >= 0 && versionBox.SelectedIndex < releases.Count ? releases[versionBox.SelectedIndex] : null;

    private Ymm4Edition SelectedEdition => liteButton.IsChecked == true ? Ymm4Edition.Lite : Ymm4Edition.Full;

    private void OnSelectionChanged()
    {
        var release = SelectedRelease;
        if (release is null)
        {
            return;
        }

        var package = release.Get(SelectedEdition);
        fullButton.IsEnabled = release.Full is not null;
        liteButton.IsEnabled = release.Lite is not null;
        sizeText.Text = package is null ? "この種類はありません" : $"{package.Size / 1024 / 1024:N0} MB";

        // ユーザーが自分で書き換えたフォルダ名は、バージョンを選び直しても上書きしない
        var name = SelectedEdition == Ymm4Edition.Lite ? $"YMM4-Lite-{release.Version}" : $"YMM4-{release.Version}";
        if (string.IsNullOrWhiteSpace(nameBox.Text) || nameBox.Text == suggestedName)
        {
            nameBox.Text = name;
        }

        suggestedName = name;
    }

    private async Task<bool> InstallAsync(ContentDialog dialog)
    {
        var release = SelectedRelease;
        var package = release?.Get(SelectedEdition);
        if (release is null || package is null)
        {
            messageText.Text = "バージョンと種類を選んでください。";
            return false;
        }

        var name = nameBox.Text.Trim();
        if (string.IsNullOrEmpty(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or "..")
        {
            messageText.Text = "フォルダ名に使えない文字が含まれています。";
            return false;
        }

        var parent = parentBox.Text.Trim();
        if (string.IsNullOrEmpty(parent) || !Path.IsPathFullyQualified(parent) || parent.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            messageText.Text = "インストール先の親フォルダを正しく指定してください。";
            return false;
        }

        var destination = Path.Combine(parent, name);
        try
        {
            Ymm4Installer.ValidateDestination(destination);
        }
        catch (LauncherException exception)
        {
            messageText.Text = exception.Message;
            return false;
        }

        installCancellation = new CancellationTokenSource();
        dialog.IsPrimaryButtonEnabled = false;
        SetInputsEnabled(false);
        progressBar.Visibility = Visibility.Visible;
        progressBar.IsIndeterminate = true;
        try
        {
            var progress = new Progress<Ymm4InstallProgress>(value =>
            {
                messageText.Text = value.Text;
                progressBar.IsIndeterminate = value.Fraction is null;
                progressBar.Value = value.Fraction ?? 0;
            });
            var installer = new Ymm4Installer(services.Downloader);
            var installed = await installer.InstallAsync(package, destination, progress, installCancellation.Token);
            result = (installed, name);
            return true;
        }
        catch (OperationCanceledException)
        {
            messageText.Text = "中止しました。インストール先には何も残していません。";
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
            installCancellation.Dispose();
            installCancellation = null;
            dialog.IsPrimaryButtonEnabled = true;
            SetInputsEnabled(true);
            progressBar.Visibility = Visibility.Collapsed;
        }
    }

    private void SetInputsEnabled(bool enabled)
    {
        versionBox.IsEnabled = enabled;
        parentBox.IsEnabled = enabled;
        nameBox.IsEnabled = enabled;
        fullButton.IsEnabled = enabled && SelectedRelease?.Full is not null;
        liteButton.IsEnabled = enabled && SelectedRelease?.Lite is not null;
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
