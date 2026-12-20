using System.Collections.ObjectModel;
using YMM4Launcher.Core;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.Instances;
using YMM4Launcher.Services;

namespace YMM4Launcher.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private DialogService? dialogs;

    public ObservableCollection<InstanceItemViewModel> Instances { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(NoSelection))]
    [NotifyCanExecuteChangedFor(nameof(LaunchCommand), nameof(OpenFolderCommand), nameof(UnregisterCommand), nameof(SaveDetailsCommand), nameof(InstallFromFileCommand), nameof(OpenPluginDirectoryCommand), nameof(UpdateAllInSelectedCommand), nameof(ExportEnvironmentCommand))]
    public partial InstanceItemViewModel? SelectedInstance { get; set; }

    [ObservableProperty]
    public partial string EditName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditMemo { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; set; }

    public bool IsIdle => !IsBusy;

    public bool HasInstances => Instances.Count > 0;

    public bool HasNoInstances => Instances.Count == 0;

    public bool HasSelection => SelectedInstance is not null;

    public bool NoSelection => SelectedInstance is null;

    public string AppVersionText => $"{AppInfo.Name} {AppInfo.Version}";

    public string UnofficialNotice => AppInfo.UnofficialNotice;

    protected DialogService Dialogs => dialogs ?? throw new InvalidOperationException("DialogService が設定されていません。");

    protected static AppServices Services => AppServices.Current;

    public async Task InitializeAsync(DialogService dialogService)
    {
        dialogs = dialogService;
        Instances.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasInstances));
            OnPropertyChanged(nameof(HasNoInstances));
            InstallCatalogItemCommand.NotifyCanExecuteChanged();
        };

        await RunAsync(async () =>
        {
            var settings = await Services.Settings.LoadAsync();
            App.MainWindow?.SetTheme(WindowChrome.ToElementTheme(settings.Theme));
            appliedIndexUrl = settings.IndexUrl;
            appliedIncludePrerelease = settings.IncludePrerelease;
            Services.Settings.Changed += OnSettingsChanged;
            await Services.Instances.LoadAsync();
            ReloadInstances(null);
        });

        _ = CheckAppUpdateOnStartupAsync();
        await RunAsync(InitializePluginsAsync);
    }

    partial void OnSelectedInstanceChanged(InstanceItemViewModel? value)
    {
        EditName = value?.Name ?? string.Empty;
        EditMemo = value?.Memo ?? string.Empty;
        OnSelectedInstanceChangedForPlugins();
    }

    [RelayCommand]
    private Task AddInstanceAsync() => RunAsync(async () =>
    {
        var folder = await Dialogs.PickFolderAsync();
        if (folder is null)
        {
            return;
        }

        var added = await Services.Instances.AddAsync(folder);
        ReloadInstances(added.Id);
        StatusText = $"登録しました: {added.Name}";
    });

    [RelayCommand]
    private Task ScanInstancesAsync() => RunAsync(async () =>
    {
        var root = await Dialogs.PickFolderAsync();
        if (root is null)
        {
            return;
        }

        var dialog = new Views.ScanDialog(root, Dialogs);
        var selected = await dialog.RunAsync();
        if (selected.Count == 0)
        {
            return;
        }

        Guid? last = null;
        var failures = new List<string>();
        foreach (var folder in selected)
        {
            try
            {
                last = (await Services.Instances.AddAsync(folder)).Id;
            }
            catch (LauncherException exception)
            {
                failures.Add(exception.Message);
            }
        }

        ReloadInstances(last);
        StatusText = $"{selected.Count - failures.Count}件を登録しました";
        if (failures.Count > 0)
        {
            await Dialogs.ShowMessageAsync("登録できなかったフォルダ", string.Join(Environment.NewLine, failures));
        }
    });

    [RelayCommand]
    private Task ImportCopyAsync() => RunAsync(async () =>
    {
        var dialog = new Views.ImportCopyDialog(Dialogs);
        var result = await dialog.RunAsync();
        if (result is null)
        {
            return;
        }

        var added = await Services.Instances.AddAsync(result.Value.Destination, result.Value.Name);
        ReloadInstances(added.Id);
        StatusText = $"コピーして登録しました: {added.Name}";
    });

    [RelayCommand]
    private Task DownloadYmm4Async() => RunAsync(async () =>
    {
        var dialog = new Views.Ymm4InstallDialog(Dialogs, Services);
        var result = await dialog.RunAsync();
        if (result is null)
        {
            return;
        }

        var added = await Services.Instances.AddAsync(result.Value.Path, result.Value.Name);
        ReloadInstances(added.Id);
        StatusText = $"インストールして登録しました: {added.Name}";
    });

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task ExportEnvironmentAsync() => RunAsync(async () =>
    {
        var instance = SelectedInstance!;
        if (!instance.Exists)
        {
            throw new LauncherException($"YMM4のフォルダが見つかりません: {instance.Path}");
        }

        var result = await new Views.EnvironmentExportDialog(Dialogs, instance).RunAsync();
        if (result is not null)
        {
            StatusText = $"書き出しました: {result.Value.Path}（{result.Value.Manifest.FileCount} ファイル）";
        }
    });

    [RelayCommand]
    private Task RestoreEnvironmentAsync() => RunAsync(async () =>
    {
        var targets = Instances.Where(instance => instance.Exists).ToList();
        if (targets.Count == 0)
        {
            throw new LauncherException("復元先のYMM4がありません。先にYMM4を登録してください。");
        }

        var path = await Dialogs.PickFileAsync(Core.Environments.EnvironmentManifest.Extension);
        if (path is null)
        {
            return;
        }

        var manifest = await Core.Environments.EnvironmentArchive.ReadManifestAsync(path);
        var outcome = await new Views.EnvironmentRestoreDialog(Dialogs, Services, path, manifest, targets).RunAsync(SelectedInstance);
        if (outcome is null)
        {
            return;
        }

        await RefreshInstalledPluginsAsync();
        await RefreshUpdateCountsAsync();
        StatusText = $"復元しました: {outcome.InstanceName}（{outcome.Files} ファイル）";
        var lines = new List<string> { $"{outcome.Files} 件のファイルを「{outcome.InstanceName}」に戻しました。" };
        if (outcome.BackupDirectory is not null)
        {
            lines.Add($"上書き前のファイル: {outcome.BackupDirectory}");
        }

        lines.AddRange(outcome.Notes);
        if (outcome.Failures.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("入れられなかったプラグイン（配布ページから入れてください）:");
            lines.AddRange(outcome.Failures);
        }

        if (outcome.Skipped.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("ファイルが入っていなかったプラグイン（手動で入れてください）:");
            lines.AddRange(outcome.Skipped);
        }

        await Dialogs.ShowMessageAsync("環境の復元", string.Join(Environment.NewLine, lines));
    });

    [RelayCommand]
    private Task OpenSettingsAsync() => RunAsync(() =>
    {
        Views.SettingsWindow.ShowSingle(Services);
        return Task.CompletedTask;
    });

    private string? appliedIndexUrl;

    private bool appliedIncludePrerelease;

    // 設定ウィンドウで保存されたら、テーマとプラグイン一覧に反映する
    private void OnSettingsChanged(object? sender, Core.Settings.LauncherSettings settings)
    {
        App.MainWindow?.SetTheme(WindowChrome.ToElementTheme(settings.Theme));
        var urlChanged = appliedIndexUrl is not null && !string.Equals(appliedIndexUrl, settings.IndexUrl, StringComparison.Ordinal);
        var prereleaseChanged = appliedIncludePrerelease != settings.IncludePrerelease;
        appliedIndexUrl = settings.IndexUrl;
        appliedIncludePrerelease = settings.IncludePrerelease;
        if (urlChanged)
        {
            _ = RunAsync(() => LoadIndexAsync(showErrors: true));
        }
        else if (prereleaseChanged)
        {
            _ = RunAsync(async () =>
            {
                await RefreshInstalledPluginsAsync();
                await RefreshUpdateCountsAsync();
            });
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task LaunchAsync() => RunAsync(() =>
    {
        var instance = SelectedInstance!;
        Ymm4ProcessService.Start(instance.Path);
        StatusText = $"起動しました: {instance.Name}";
        return Task.CompletedTask;
    });

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task OpenFolderAsync() => RunAsync(() =>
    {
        ShellService.OpenFolder(SelectedInstance!.Path);
        return Task.CompletedTask;
    });

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task UnregisterAsync() => RunAsync(async () =>
    {
        var instance = SelectedInstance!;
        var confirmed = await Dialogs.ConfirmAsync(
            "登録解除",
            $"「{instance.Name}」の登録を解除します。フォルダとファイルは削除しません。{Environment.NewLine}{instance.Path}",
            "登録解除");
        if (!confirmed)
        {
            return;
        }

        await Services.Instances.RemoveAsync(instance.Id);
        ReloadInstances(null);
        StatusText = $"登録を解除しました: {instance.Name}";
    });

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task SaveDetailsAsync() => RunAsync(async () =>
    {
        var updated = await Services.Instances.UpdateAsync(SelectedInstance!.Id, EditName, EditMemo);
        SelectedInstance!.Model = updated;
        StatusText = "保存しました";
    });

    [RelayCommand]
    private Task OpenYmm4DownloadPageAsync() => RunAsync(() =>
    {
        ShellService.OpenUrl(AppInfo.Ymm4DownloadPageUrl);
        return Task.CompletedTask;
    });

    [RelayCommand]
    private Task OpenRepositoryAsync() => RunAsync(() =>
    {
        ShellService.OpenUrl(AppInfo.RepositoryUrl);
        return Task.CompletedTask;
    });

    [RelayCommand]
    private Task OpenLogFolderAsync() => RunAsync(() =>
    {
        ShellService.OpenFolder(Services.Paths.LogDirectory);
        return Task.CompletedTask;
    });

    [RelayCommand]
    private Task ShowAboutAsync() => RunAsync(async () =>
    {
        var message = string.Join(Environment.NewLine, [
            AppVersionText,
            string.Empty,
            AppInfo.UnofficialNotice,
            string.Empty,
            "ライセンス: MIT License",
            "アイコン: Material Symbols（Apache License 2.0、Google）",
            "YAMLの読み込み: YamlDotNet（MIT License）",
            "MVVM: CommunityToolkit.Mvvm（MIT License）",
            string.Empty,
            AppInfo.RepositoryUrl,
        ]);
        await Dialogs.ShowMessageAsync("YMM4 Launcherについて", message);
    });

    [RelayCommand]
    private static void Exit()
    {
        Application.Current.Exit();
    }

    private void ReloadInstances(Guid? selectId)
    {
        var keep = selectId ?? SelectedInstance?.Id;
        Instances.Clear();
        foreach (var instance in Services.Instances.Instances.OrderBy(instance => instance.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            Instances.Add(new InstanceItemViewModel(instance));
        }

        SelectedInstance = Instances.FirstOrDefault(item => item.Id == keep) ?? Instances.FirstOrDefault();
    }

    protected async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            StatusText = "中止しました";
        }
        catch (Ymm4RunningException exception)
        {
            Log.Info(exception.Message);
            await Dialogs.ShowMessageAsync("YMM4が起動中です", exception.Message);
        }
        catch (LauncherException exception)
        {
            Log.Warning(exception.Message, exception.InnerException);
            await Dialogs.ShowMessageAsync("実行できませんでした", exception.Message);
        }
        catch (Exception exception)
        {
            Log.Error("想定していないエラー", exception);
            await Dialogs.ShowMessageAsync("エラー", $"想定していないエラーが起きました。{Environment.NewLine}{exception.Message}{Environment.NewLine}{Environment.NewLine}詳細はログファイルに記録しました: {Log.LogFilePath}");
        }
    }
}
