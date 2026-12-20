using YMM4Launcher.Core;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.Settings;
using YMM4Launcher.Services;

namespace YMM4Launcher.Views;

// 設定は別ウィンドウ。左にカテゴリ、右に項目。OKか適用で保存する。トークンだけはボタンを押した時点で資格情報マネージャーに書く
public sealed class SettingsWindow : Window
{
    private static SettingsWindow? current;

    private readonly AppServices services;
    private readonly ListView categories = new() { SelectionMode = ListViewSelectionMode.Single };
    private readonly ContentControl body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    // 色はテーマごとに切り替わるよう、ThemeResource を使うXAMLから作る
    private readonly Grid root = ThemedXaml.Create<Grid>("<Grid Background=\"{ThemeResource YmmBackgroundBrush}\" />");
    private readonly TextBlock errorText = ThemedXaml.Create<TextBlock>("<TextBlock TextWrapping=\"Wrap\" VerticalAlignment=\"Center\" Foreground=\"{ThemeResource YmmErrorBrush}\" />");

    private readonly CheckBox checkOnStartupBox = new() { Content = "起動時に更新を確認する" };
    private readonly CheckBox autoUpdateBox = new() { Content = "更新があれば自動で入れる" };
    private readonly CheckBox prereleaseBox = new() { Content = "プレリリースも対象にする" };
    private readonly CheckBox appUpdateBox = new() { Content = "起動時にYMM4 Launcherの新しい版を確認する" };
    private readonly TextBox indexUrlBox = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly RadioButton systemThemeButton = new() { Content = "システムに合わせる", GroupName = "SettingsTheme" };
    private readonly RadioButton lightThemeButton = new() { Content = "ライト", GroupName = "SettingsTheme" };
    private readonly RadioButton darkThemeButton = new() { Content = "ダーク", GroupName = "SettingsTheme" };
    private readonly PasswordBox tokenBox = new() { PlaceholderText = "ghp_... または github_pat_...", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock tokenStatusText = new();

    private readonly List<(string Name, FrameworkElement Page)> pages = [];

    private SettingsWindow(AppServices services)
    {
        this.services = services;
        Title = "設定 - YMM4 Launcher";
        AppWindow.Resize(new Windows.Graphics.SizeInt32(760, 500));
        WindowChrome.SetIcon(AppWindow);
        if (App.MainWindow is { } main)
        {
            root.RequestedTheme = main.MainPage.RequestedTheme;
        }

        BuildPages();
        Content = BuildLayout();
        LoadValues(services.Settings.Current);
        root.ActualThemeChanged += (_, _) => WindowChrome.ApplyTitleBarColors(AppWindow, root.ActualTheme);
        WindowChrome.ApplyTitleBarColors(AppWindow, root.ActualTheme);
        Closed += (_, _) => current = null;
    }

    public static void ShowSingle(AppServices services)
    {
        current ??= new SettingsWindow(services);
        current.Activate();
    }

    private Grid BuildLayout()
    {
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        foreach (var (name, _) in pages)
        {
            categories.Items.Add(new ListViewItem { Content = name, Padding = new Thickness(10, 0, 10, 0) });
        }

        categories.SelectionChanged += (_, _) =>
        {
            var index = categories.SelectedIndex;
            body.Content = index >= 0 && index < pages.Count ? pages[index].Page : null;
        };
        var left = ThemedXaml.Create<Border>("<Border Background=\"{ThemeResource YmmPanelBrush}\" Padding=\"0,4,0,4\" />");
        left.Child = categories;
        root.Children.Add(left);

        var separator = ThemedXaml.Create<Border>("<Border Width=\"1\" Background=\"{ThemeResource YmmSeparatorBrush}\" />");
        Grid.SetColumn(separator, 1);
        root.Children.Add(separator);

        var scroll = new ScrollViewer { Content = body, Padding = new Thickness(16, 12, 16, 12) };
        Grid.SetColumn(scroll, 2);
        root.Children.Add(scroll);

        var footer = ThemedXaml.Create<Grid>("<Grid Padding=\"10,6,10,6\" ColumnSpacing=\"6\" BorderThickness=\"0,1,0,0\" BorderBrush=\"{ThemeResource YmmSeparatorBrush}\" />");
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        footer.Children.Add(errorText);
        AddFooterButton(footer, 1, "OK", accent: true, async () =>
        {
            if (await SaveAsync())
            {
                Close();
            }
        });
        AddFooterButton(footer, 2, "キャンセル", accent: false, () =>
        {
            Close();
            return Task.CompletedTask;
        });
        AddFooterButton(footer, 3, "適用", accent: false, async () => await SaveAsync());
        Grid.SetRow(footer, 1);
        Grid.SetColumnSpan(footer, 3);
        root.Children.Add(footer);

        categories.SelectedIndex = 0;
        return root;
    }

    private void BuildPages()
    {
        var update = Page("更新");
        update.Children.Add(checkOnStartupBox);
        update.Children.Add(autoUpdateBox);
        update.Children.Add(Note("自動で入れるときも、起動中のYMM4と、作者が示す対応バージョンに入らないものは飛ばします。"));
        update.Children.Add(prereleaseBox);
        update.Children.Add(Note("プレリリースは試験的な版です。不具合があることがあります。プラグインとYMM4 Launcher自身の両方に効きます。"));
        update.Children.Add(appUpdateBox);
        update.Children.Add(Note("新しい版があれば、画面の右上に知らせます。"));
        checkOnStartupBox.Checked += (_, _) => autoUpdateBox.IsEnabled = true;
        checkOnStartupBox.Unchecked += (_, _) => autoUpdateBox.IsEnabled = false;
        pages.Add(("更新", update));

        var index = Page("プラグイン一覧");
        index.Children.Add(new TextBlock { Text = "プラグイン一覧のURL" });
        index.Children.Add(indexUrlBox);
        var reset = new Button { Content = "既定に戻す" };
        reset.Click += (_, _) => indexUrlBox.Text = AppInfo.DefaultIndexUrl;
        index.Children.Add(reset);
        index.Children.Add(Note($"既定: {AppInfo.DefaultIndexUrl}"));
        index.Children.Add(Note("自分で用意した一覧を使うときだけ変えてください。形式は index.json（schemaVersion 1）です。"));
        pages.Add(("プラグイン一覧", index));

        var appearance = Page("表示");
        appearance.Children.Add(new TextBlock { Text = "テーマ" });
        appearance.Children.Add(systemThemeButton);
        appearance.Children.Add(lightThemeButton);
        appearance.Children.Add(darkThemeButton);
        pages.Add(("表示", appearance));

        var github = Page("GitHub");
        github.Children.Add(new TextBlock { Text = "アクセストークン（任意）" });
        github.Children.Add(Note("GitHubのAPIは、トークンなしだと1時間に60回までしか使えません。トークンを入れると上限が増えます。公開リポジトリを読むだけなので、権限を何も付けていないトークンで足ります。"));
        github.Children.Add(tokenBox);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var save = new Button { Content = "保存" };
        save.Click += (_, _) => SaveToken();
        var delete = new Button { Content = "削除" };
        delete.Click += (_, _) => DeleteToken();
        buttons.Children.Add(save);
        buttons.Children.Add(delete);
        github.Children.Add(buttons);
        github.Children.Add(tokenStatusText);
        github.Children.Add(Note("トークンはWindowsの資格情報マネージャーに保存します。設定ファイルには書きません。"));
        pages.Add(("GitHub", github));
    }

    private void LoadValues(LauncherSettings settings)
    {
        checkOnStartupBox.IsChecked = settings.CheckUpdatesOnStartup;
        autoUpdateBox.IsChecked = settings.AutoUpdate;
        autoUpdateBox.IsEnabled = settings.CheckUpdatesOnStartup;
        prereleaseBox.IsChecked = settings.IncludePrerelease;
        appUpdateBox.IsChecked = settings.CheckAppUpdates;
        indexUrlBox.Text = settings.IndexUrl;
        systemThemeButton.IsChecked = settings.Theme == AppTheme.System;
        lightThemeButton.IsChecked = settings.Theme == AppTheme.Light;
        darkThemeButton.IsChecked = settings.Theme == AppTheme.Dark;
        UpdateTokenStatus();
    }

    private async Task<bool> SaveAsync()
    {
        errorText.Text = string.Empty;
        var theme = lightThemeButton.IsChecked == true ? AppTheme.Light : darkThemeButton.IsChecked == true ? AppTheme.Dark : AppTheme.System;
        var settings = services.Settings.Current with
        {
            CheckUpdatesOnStartup = checkOnStartupBox.IsChecked == true,
            AutoUpdate = autoUpdateBox.IsChecked == true,
            IncludePrerelease = prereleaseBox.IsChecked == true,
            CheckAppUpdates = appUpdateBox.IsChecked == true,
            IndexUrl = indexUrlBox.Text.Trim(),
            Theme = theme,
        };
        try
        {
            await services.Settings.SaveAsync(settings);
            root.RequestedTheme = WindowChrome.ToElementTheme(theme);
            return true;
        }
        catch (LauncherException exception)
        {
            Log.Warning(exception.Message, exception.InnerException);
            errorText.Text = exception.Message;
            categories.SelectedIndex = exception.Message.Contains("URL", StringComparison.Ordinal) ? 1 : categories.SelectedIndex;
            return false;
        }
    }

    private void SaveToken()
    {
        try
        {
            CredentialStore.SaveGitHubToken(tokenBox.Password);
            tokenBox.Password = string.Empty;
            errorText.Text = string.Empty;
            Log.Info("GitHubのトークンを保存しました");
        }
        catch (LauncherException exception)
        {
            errorText.Text = exception.Message;
        }

        UpdateTokenStatus();
    }

    private void DeleteToken()
    {
        try
        {
            CredentialStore.DeleteGitHubToken();
            errorText.Text = string.Empty;
            Log.Info("GitHubのトークンを削除しました");
        }
        catch (LauncherException exception)
        {
            errorText.Text = exception.Message;
        }

        UpdateTokenStatus();
    }

    private void UpdateTokenStatus()
    {
        tokenStatusText.Text = CredentialStore.HasGitHubToken() ? "保存されています" : "保存されていません";
    }

    private static StackPanel Page(string title)
    {
        var panel = new StackPanel { Spacing = 8, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        return panel;
    }

    private static TextBlock Note(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Style = (Style)Application.Current.Resources["YmmSecondaryTextStyle"],
    };

    private static void AddFooterButton(Grid footer, int column, string text, bool accent, Func<Task> onClick)
    {
        var button = new Button
        {
            Content = text,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Style = (Style)Application.Current.Resources[accent ? "YmmAccentButtonStyle" : "YmmButtonStyle"],
        };
        button.Click += async (_, _) => await onClick();
        Grid.SetColumn(button, column);
        footer.Children.Add(button);
    }
}
