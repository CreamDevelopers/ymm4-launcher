using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.Storage;

namespace YMM4Launcher.Core.Settings;

public enum AppTheme
{
    System,
    Light,
    Dark,
}

// GitHubのトークンはここに入れず、Windowsの資格情報マネージャーに保存する
public sealed record LauncherSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public string IndexUrl { get; init; } = AppInfo.DefaultIndexUrl;

    public bool CheckUpdatesOnStartup { get; init; } = true;

    public bool AutoUpdate { get; init; }

    public bool IncludePrerelease { get; init; }

    public AppTheme Theme { get; init; } = AppTheme.System;

    public bool CheckAppUpdates { get; init; } = true;

    // 「この版は通知しない」を選んだ版。これより新しい版が出たらまた通知する
    public string? SkippedAppVersion { get; init; }

    public LauncherSettings Normalize()
    {
        var url = string.IsNullOrWhiteSpace(IndexUrl) ? AppInfo.DefaultIndexUrl : IndexUrl.Trim();
        return this with { IndexUrl = url, Theme = Enum.IsDefined(Theme) ? Theme : AppTheme.System };
    }

    public static bool IsValidIndexUrl(string? url)
    {
        return Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
    }
}

public sealed class SettingsStore
{
    private readonly string path;

    public SettingsStore(string path)
    {
        this.path = path;
    }

    public LauncherSettings Current { get; private set; } = new();

    public event EventHandler<LauncherSettings>? Changed;

    // 壊れた設定ファイルで起動できなくならないよう、読めないときは既定値で続ける
    public async Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            Current = (await JsonFileStore.ReadAsync<LauncherSettings>(path, cancellationToken).ConfigureAwait(false) ?? new LauncherSettings()).Normalize();
        }
        catch (LauncherException exception)
        {
            Log.Warning("設定ファイルを読めなかったため、既定の設定を使います。", exception);
            Current = new LauncherSettings();
        }

        return Current;
    }

    public async Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken = default)
    {
        if (!LauncherSettings.IsValidIndexUrl(settings.IndexUrl))
        {
            throw new LauncherException("プラグイン一覧のURLが正しくありません。http:// か https:// で始まるURLを入力してください。");
        }

        var normalized = settings.Normalize();
        await JsonFileStore.WriteAsync(path, normalized, cancellationToken).ConfigureAwait(false);
        Current = normalized;
        Changed?.Invoke(this, normalized);
    }
}
