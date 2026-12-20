using YMM4Launcher.Core;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.Updates;
using YMM4Launcher.Services;

namespace YMM4Launcher.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAppUpdateVisible), nameof(AppUpdateTitle), nameof(AppUpdateDetail))]
    public partial AppUpdateInfo? AvailableAppUpdate { get; set; }

    public bool IsAppUpdateVisible => AvailableAppUpdate is not null;

    public string AppUpdateTitle => AvailableAppUpdate is { } update ? $"YMM4 Launcher {update.Version} があります" : string.Empty;

    public string AppUpdateDetail => AvailableAppUpdate is { } update
        ? update.PublishedAt is { } published
            ? $"今の版は {AppInfo.Version} です。{published.ToLocalTime():yyyy/MM/dd} 公開"
            : $"今の版は {AppInfo.Version} です。"
        : string.Empty;

    // 起動時の確認は失敗しても邪魔をしないよう、ログに残すだけにする
    private async Task CheckAppUpdateOnStartupAsync()
    {
        var settings = Services.Settings.Current;
        if (!settings.CheckAppUpdates)
        {
            return;
        }

        try
        {
            var update = await AppUpdateChecker.CheckAsync(Services.CreateGitHubClient(), AppInfo.Version, settings.IncludePrerelease);
            if (update is null)
            {
                Log.Debug($"YMM4 Launcher は最新です: {AppInfo.Version}");
                return;
            }

            if (string.Equals(update.Version, settings.SkippedAppVersion, StringComparison.OrdinalIgnoreCase))
            {
                Log.Debug($"通知しない版に指定されています: {update.Version}");
                return;
            }

            Log.Info($"YMM4 Launcher の新しい版があります: {update.Version}（今は {AppInfo.Version}）");
            AvailableAppUpdate = update;
        }
        catch (Exception exception) when (exception is LauncherException or HttpRequestException or TaskCanceledException)
        {
            Log.Warning($"YMM4 Launcher の更新を確認できませんでした: {exception.Message}");
        }
    }

    [RelayCommand]
    private Task CheckAppUpdateAsync() => RunAsync(async () =>
    {
        StatusText = "YMM4 Launcher の更新を確認しています...";
        var update = await AppUpdateChecker.CheckAsync(Services.CreateGitHubClient(), AppInfo.Version, Services.Settings.Current.IncludePrerelease);
        AvailableAppUpdate = update;
        StatusText = update is null ? $"YMM4 Launcher は最新です（{AppInfo.Version}）" : $"YMM4 Launcher {update.Version} があります";
    });

    [RelayCommand]
    private void DownloadAppUpdate()
    {
        if (AvailableAppUpdate is not { } update)
        {
            return;
        }

        // インストーラーがあればそれを、なければリリースのページを開く。ダウンロードと実行はブラウザーに任せる
        ShellService.OpenUrl(update.InstallerUrl ?? update.PageUrl);
        AvailableAppUpdate = null;
    }

    [RelayCommand]
    private void OpenAppUpdatePage()
    {
        if (AvailableAppUpdate is { } update)
        {
            ShellService.OpenUrl(update.PageUrl);
        }
    }

    [RelayCommand]
    private void DismissAppUpdate() => AvailableAppUpdate = null;

    [RelayCommand]
    private Task SkipAppUpdateAsync() => RunAsync(async () =>
    {
        if (AvailableAppUpdate is not { } update)
        {
            return;
        }

        AvailableAppUpdate = null;
        await Services.Settings.SaveAsync(Services.Settings.Current with { SkippedAppVersion = update.Version });
        StatusText = $"{update.Version} は通知しません";
    });
}
