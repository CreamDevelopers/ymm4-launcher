using System.Collections.ObjectModel;
using System.Diagnostics;
using YMM4Launcher.Core;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.Net;
using YMM4Launcher.Core.Plugins;
using YMM4Launcher.Services;
using YMM4Launcher.Views;

namespace YMM4Launcher.ViewModels;

public partial class MainViewModel
{
    public const string AllTypesLabel = "すべての種類";

    private List<CatalogItemViewModel> allCatalog = [];
    private Dictionary<string, PluginEntry> indexById = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? operationCancellation;
    private int installedRefreshVersion;

    public ObservableCollection<CatalogItemViewModel> CatalogItems { get; } = [];

    public ObservableCollection<string> CatalogTypes { get; } = [AllTypesLabel];

    public ObservableCollection<InstalledPluginItemViewModel> InstalledPlugins { get; } = [];

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SelectedType { get; set; } = AllTypesLabel;

    [ObservableProperty]
    public partial bool InstallableOnly { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCatalogSelection), nameof(NoCatalogSelection))]
    [NotifyCanExecuteChangedFor(nameof(InstallCatalogItemCommand), nameof(OpenCatalogPageCommand), nameof(OpenCatalogRepositoryCommand), nameof(OpenCatalogAuthorCommand))]
    public partial CatalogItemViewModel? SelectedCatalogItem { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UninstallPluginCommand), nameof(AdoptPluginCommand), nameof(OpenInstalledPluginFolderCommand), nameof(UpdatePluginCommand), nameof(TogglePinCommand), nameof(ToggleDisabledCommand), nameof(RollbackPluginCommand))]
    public partial InstalledPluginItemViewModel? SelectedInstalledPlugin { get; set; }

    [ObservableProperty]
    public partial string IndexStatusText { get; set; } = "プラグイン一覧を読み込んでいません";

    [ObservableProperty]
    public partial string IndexWarning { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIndexReady))]
    public partial bool IsIndexLoading { get; set; }

    [ObservableProperty]
    public partial bool CanCancelOperation { get; set; }

    public bool IsIndexReady => !IsIndexLoading;

    public bool HasCatalogSelection => SelectedCatalogItem is not null;

    public bool NoCatalogSelection => SelectedCatalogItem is null;

    public bool HasInstalledPlugins => InstalledPlugins.Count > 0;

    public bool HasNoInstalledPlugins => InstalledPlugins.Count == 0;

    public bool HasIndexWarning => IndexWarning.Length > 0;

    public bool HasCatalogItems => CatalogItems.Count > 0;

    public bool HasNoCatalogItems => CatalogItems.Count == 0 && !IsIndexLoading;

    public string CatalogCountText => $"{CatalogItems.Count} / {allCatalog.Count} 件";

    private bool IncludePrerelease => Services.Settings.Current.IncludePrerelease;

    partial void OnSearchTextChanged(string value) => ApplyCatalogFilter();

    partial void OnSelectedTypeChanged(string value) => ApplyCatalogFilter();

    partial void OnInstallableOnlyChanged(bool value) => ApplyCatalogFilter();

    partial void OnIndexWarningChanged(string value) => OnPropertyChanged(nameof(HasIndexWarning));

    partial void OnIsIndexLoadingChanged(bool value) => OnPropertyChanged(nameof(HasNoCatalogItems));

    private async Task InitializePluginsAsync()
    {
        InstalledPlugins.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasInstalledPlugins));
            OnPropertyChanged(nameof(HasNoInstalledPlugins));
        };
        CatalogItems.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasCatalogItems));
            OnPropertyChanged(nameof(HasNoCatalogItems));
            OnPropertyChanged(nameof(CatalogCountText));
        };

        // 前回の一覧をすぐに出してから、裏で新しい一覧を取りに行く
        var cached = await Services.IndexClient.LoadCachedAsync(Services.Settings.Current.IndexUrl);
        if (cached is not null)
        {
            ApplyIndex(cached);
        }

        await RefreshInstalledPluginsAsync();
        await RunAsync(() => LoadIndexAsync(showErrors: cached is null));
    }

    [RelayCommand]
    private Task ReloadIndexAsync() => RunAsync(() => LoadIndexAsync(showErrors: true));

    private async Task LoadIndexAsync(bool showErrors)
    {
        IsIndexLoading = true;
        try
        {
            var result = await Services.IndexClient.FetchAsync(Services.Settings.Current.IndexUrl);
            ApplyIndex(result);
            await RefreshInstalledPluginsAsync();
            await RefreshUpdateCountsAsync();
            await OnIndexLoadedAsync();
        }
        catch (LauncherException exception) when (!showErrors)
        {
            Log.Warning(exception.Message, exception.InnerException);
            IndexWarning = exception.Message;
        }
        finally
        {
            IsIndexLoading = false;
        }
    }

    private void ApplyIndex(IndexFetchResult result)
    {
        indexById = result.Index.Plugins
            .GroupBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        allCatalog = result.Index.Plugins
            .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(entry => new CatalogItemViewModel(entry))
            .ToList();

        var previousType = SelectedType;
        var types = result.Index.Plugins.SelectMany(entry => entry.Types)
            .GroupBy(type => type, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count())
            .Select(group => group.Key)
            .ToList();
        CatalogTypes.Clear();
        CatalogTypes.Add(AllTypesLabel);
        foreach (var type in types)
        {
            CatalogTypes.Add(type);
        }

        SelectedType = CatalogTypes.Contains(previousType) ? previousType : AllTypesLabel;
        IndexWarning = result.Warning ?? string.Empty;
        IndexStatusText = $"{result.Index.Plugins.Count} 件・{result.FetchedAt.ToLocalTime():yyyy/MM/dd HH:mm} に取得";
        ApplyCatalogFilter();
        UpdateCatalogInstalledMarks();
    }

    private void ApplyCatalogFilter()
    {
        var keep = SelectedCatalogItem?.Id;
        var words = SearchText.Trim().ToLowerInvariant().Split(' ', '　', StringSplitOptions.RemoveEmptyEntries);
        var filtered = allCatalog.Where(item =>
            (SelectedType == AllTypesLabel || item.Entry.Types.Contains(SelectedType, StringComparer.Ordinal))
            && (!InstallableOnly || item.CanInstall)
            && words.All(word => item.SearchText.Contains(word, StringComparison.Ordinal)));

        CatalogItems.Clear();
        foreach (var item in filtered)
        {
            CatalogItems.Add(item);
        }

        SelectedCatalogItem = CatalogItems.FirstOrDefault(item => item.Id == keep);
        OnPropertyChanged(nameof(CatalogCountText));
    }

    private void UpdateCatalogInstalledMarks()
    {
        var installed = InstalledPlugins.Where(item => item.IsManaged).ToDictionary(item => item.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var item in allCatalog)
        {
            item.InstalledText = installed.TryGetValue(item.Id, out var plugin) ? $"導入済み {plugin.VersionText}" : string.Empty;
        }
    }

    private void OnSelectedInstanceChangedForPlugins()
    {
        _ = RunAsync(RefreshInstalledPluginsAsync);
    }

    [RelayCommand]
    private Task RefreshInstalledAsync() => RunAsync(async () =>
    {
        await RefreshInstalledPluginsAsync();
        await RefreshUpdateCountsAsync();
    });

    private async Task RefreshInstalledPluginsAsync()
    {
        // 選択を素早く切り替えたとき、古い読み込み結果で上書きしないようにする
        var version = ++installedRefreshVersion;
        var instance = SelectedInstance;
        var keep = SelectedInstalledPlugin?.Key;
        IReadOnlyList<InstalledPlugin> plugins = [];
        if (instance is not null && instance.Exists)
        {
            plugins = await Task.Run(() => PluginInventory.ScanAsync(instance.Path));
        }

        if (version != installedRefreshVersion)
        {
            return;
        }

        InstalledPlugins.Clear();
        foreach (var plugin in plugins)
        {
            indexById.TryGetValue(plugin.Key, out var entry);
            InstalledPlugins.Add(new InstalledPluginItemViewModel(plugin, entry, IncludePrerelease));
        }

        SelectedInstalledPlugin = InstalledPlugins.FirstOrDefault(item => item.Key == keep);
        if (instance is not null)
        {
            instance.UpdateCount = InstalledPlugins.Count(item => item.HasUpdate);
        }

        UpdateCatalogInstalledMarks();
    }

    private async Task RefreshUpdateCountsAsync()
    {
        foreach (var instance in Instances.ToArray())
        {
            if (!instance.Exists || instance == SelectedInstance)
            {
                continue;
            }

            try
            {
                var manifest = await InstalledManifestStore.LoadAsync(instance.Path);
                instance.UpdateCount = manifest.Plugins.Count(record =>
                    indexById.TryGetValue(record.Id, out var entry) && UpdateChecker.GetAvailableRelease(record, entry, IncludePrerelease) is not null);
            }
            catch (LauncherException exception)
            {
                Log.Warning($"インストールの記録を読めませんでした: {instance.Path}", exception);
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanInstallSelectedCatalog))]
    private Task InstallCatalogItemAsync() => RunAsync(async () =>
    {
        var item = SelectedCatalogItem!;
        var release = UpdateChecker.GetInstallRelease(item.Entry, IncludePrerelease)
            ?? throw new LauncherException("このプラグインには入れられるファイルがありません。配布ページを確認してください。");
        var targets = await BuildInstallTargetsAsync(item.Id);
        var selected = await new InstallTargetDialog(Dialogs, "プラグインのインストール", item.Name, release, item.Entry.Ymm4, targets, SelectedInstance?.Id).RunAsync();
        if (selected.Count == 0)
        {
            return;
        }

        var package = await DownloadAsync(release.Asset!, release.Asset!.Sha256);
        var info = new PluginPackageInfo
        {
            Id = item.Id,
            Name = item.Name,
            Version = release.Version,
            Source = item.Entry.Source,
            Repository = item.Entry.Repository,
            PageUrl = item.Entry.PageUrl,
            AssetName = release.Asset.Name,
            Sha256 = package.Sha256,
        };
        await InstallIntoAsync(selected, package.Path, info);
    });

    private bool CanInstallSelectedCatalog() => SelectedCatalogItem?.CanInstall == true && HasInstances;

    [RelayCommand(CanExecute = nameof(HasCatalogSelection))]
    private Task OpenCatalogPageAsync() => RunAsync(() =>
    {
        var entry = SelectedCatalogItem!.Entry;
        ShellService.OpenUrl(entry.PageUrl ?? entry.Repository ?? throw new LauncherException("配布ページのURLがありません。"));
        return Task.CompletedTask;
    });

    [RelayCommand(CanExecute = nameof(HasCatalogSelection))]
    private Task OpenCatalogRepositoryAsync() => RunAsync(() =>
    {
        ShellService.OpenUrl(SelectedCatalogItem!.Entry.Repository ?? throw new LauncherException("リポジトリのURLがありません。"));
        return Task.CompletedTask;
    });

    [RelayCommand(CanExecute = nameof(HasCatalogSelection))]
    private Task OpenCatalogAuthorAsync() => RunAsync(() =>
    {
        ShellService.OpenUrl(SelectedCatalogItem!.Entry.AuthorUrl ?? throw new LauncherException("作者のURLがありません。"));
        return Task.CompletedTask;
    });

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task InstallFromFileAsync() => RunAsync(async () =>
    {
        var path = await Dialogs.PickFileAsync(".ymme", ".zip", ".dll");
        if (path is not null)
        {
            await InstallLocalFilesCoreAsync([path]);
        }
    });

    public Task InstallDroppedFilesAsync(IReadOnlyList<string> paths) => RunAsync(() => InstallLocalFilesCoreAsync(paths));

    private async Task InstallLocalFilesCoreAsync(IReadOnlyList<string> paths)
    {
        var instance = SelectedInstance ?? throw new LauncherException("プラグインを入れるYMM4を左の一覧から選んでください。");
        var files = paths.Where(path => File.Exists(path) && PackageExtractor.IsSupported(path)).ToList();
        if (files.Count == 0)
        {
            throw new LauncherException("対応していない形式です。.ymme、.zip、.dll のファイルを選んでください。");
        }

        var names = string.Join(Environment.NewLine, files.Select(Path.GetFileName));
        var confirmed = await Dialogs.ConfirmAsync("ファイルから追加", $"「{instance.Name}」に次のファイルを入れます。{Environment.NewLine}{names}", "追加");
        if (!confirmed)
        {
            return;
        }

        var failures = new List<string>();
        foreach (var file in files)
        {
            try
            {
                var version = file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                    ? FileVersionInfo.GetVersionInfo(file).FileVersion?.Trim()
                    : null;
                var info = new PluginPackageInfo
                {
                    Id = PluginInstaller.CreateLocalId(Path.GetFileName(file)),
                    Name = Path.GetFileNameWithoutExtension(file),
                    Version = string.IsNullOrWhiteSpace(version) ? null : version,
                    Source = PluginSource.Local,
                    AssetName = Path.GetFileName(file),
                    Sha256 = await PackageDownloader.ComputeSha256Async(file),
                };
                await Services.Installer.InstallAsync(instance.Path, file, info);
            }
            catch (LauncherException exception)
            {
                Log.Warning(exception.Message, exception.InnerException);
                failures.Add($"{Path.GetFileName(file)}: {exception.Message}");
            }
        }

        await RefreshInstalledPluginsAsync();
        StatusText = $"{files.Count - failures.Count} 件を追加しました: {instance.Name}";
        if (failures.Count > 0)
        {
            await Dialogs.ShowMessageAsync("追加できなかったファイル", string.Join(Environment.NewLine, failures));
        }
    }

    [RelayCommand]
    private Task InstallFromGitHubAsync() => RunAsync(async () =>
    {
        if (!HasInstances)
        {
            throw new LauncherException("先にYMM4を登録してください。");
        }

        var repository = await new GitHubUrlDialog(Dialogs).RunAsync();
        if (repository is null)
        {
            return;
        }

        StatusText = $"GitHubから情報を取得しています: {repository.Url}";
        var client = Services.CreateGitHubClient();
        var info = await client.GetRepositoryAsync(repository)
            ?? throw new LauncherException($"リポジトリが見つかりません。URLが正しいか、公開されているか確認してください: {repository.Url}");
        var releases = await client.GetReleasesAsync(repository) ?? [];
        var selection = ReleaseSelector.Select(releases, null);
        var chosen = IncludePrerelease && selection.Prerelease?.Asset is not null ? selection.Prerelease
            : selection.Latest?.Asset is not null ? selection.Latest
            : selection.Prerelease?.Asset is not null ? selection.Prerelease
            : throw new LauncherException("このリポジトリのリリースに、入れられるファイル（.ymme、.zip、.dll）がありません。配布ページを確認してください。");

        var asset = chosen.Asset!;
        var expected = string.IsNullOrWhiteSpace(asset.Digest) ? null : FileDownloader.NormalizeSha256(asset.Digest);
        var release = new PluginRelease
        {
            Version = ReleaseSelector.NormalizeVersion(chosen.Release.TagName),
            PublishedAt = chosen.Release.PublishedAt,
            Prerelease = chosen.Release.Prerelease,
            Asset = new PluginAsset { Name = asset.Name, Url = asset.BrowserDownloadUrl, Sha256 = expected ?? string.Empty, Size = asset.Size },
        };
        indexById.TryGetValue(repository.Id, out var entry);
        var name = entry?.Name ?? info.Name;
        StatusText = string.Empty;

        var targets = await BuildInstallTargetsAsync(repository.Id);
        var selected = await new InstallTargetDialog(Dialogs, "GitHubのURLから追加", name, release, entry?.Ymm4, targets, SelectedInstance?.Id).RunAsync();
        if (selected.Count == 0)
        {
            return;
        }

        var package = await DownloadAsync(release.Asset, expected);
        await InstallIntoAsync(selected, package.Path, new PluginPackageInfo
        {
            Id = repository.Id,
            Name = name,
            Version = release.Version,
            Source = PluginSource.Github,
            Repository = repository.Url,
            PageUrl = repository.Url,
            AssetName = asset.Name,
            Sha256 = package.Sha256,
        });
    });

    [RelayCommand(CanExecute = nameof(CanUninstall))]
    private Task UninstallPluginAsync() => RunAsync(async () =>
    {
        var instance = SelectedInstance!;
        var plugin = SelectedInstalledPlugin!;
        var confirmed = await Dialogs.ConfirmAsync(
            "プラグインの削除",
            $"「{plugin.Name}」を「{instance.Name}」から削除します。ファイルは user\\plugin\\{PluginFolders.BackupDirectoryName} に移します。",
            "削除");
        if (!confirmed)
        {
            return;
        }

        await Services.Installer.UninstallAsync(instance.Path, plugin.Key);
        await RefreshInstalledPluginsAsync();
        StatusText = $"削除しました: {plugin.Name}";
    });

    private bool CanUninstall() => SelectedInstalledPlugin?.IsManaged == true;

    [RelayCommand(CanExecute = nameof(CanAdopt))]
    private Task AdoptPluginAsync() => RunAsync(async () =>
    {
        var instance = SelectedInstance!;
        var plugin = SelectedInstalledPlugin!;
        var request = await new AdoptDialog(Dialogs, plugin.Plugin, indexById.Values.OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase).ToList()).RunAsync();
        if (request is null)
        {
            return;
        }

        await Services.Installer.AdoptAsync(instance.Path, plugin.Plugin, request);
        await RefreshInstalledPluginsAsync();
        StatusText = $"管理下に入れました: {plugin.Name}";
    });

    private bool CanAdopt() => SelectedInstalledPlugin?.IsUnmanaged == true;

    [RelayCommand(CanExecute = nameof(CanOpenInstalledFolder))]
    private Task OpenInstalledPluginFolderAsync() => RunAsync(() =>
    {
        var plugin = SelectedInstalledPlugin!.Plugin;
        ShellService.OpenFolder(plugin.IsFile ? Path.GetDirectoryName(plugin.Path)! : plugin.Path);
        return Task.CompletedTask;
    });

    private bool CanOpenInstalledFolder() => SelectedInstalledPlugin is { Plugin.IsMissing: false };

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task OpenPluginDirectoryAsync() => RunAsync(() =>
    {
        var directory = PluginFolders.GetPluginDirectory(SelectedInstance!.Path);
        Directory.CreateDirectory(directory);
        ShellService.OpenFolder(directory);
        return Task.CompletedTask;
    });

    [RelayCommand]
    private void CancelOperation() => operationCancellation?.Cancel();

    private async Task<IReadOnlyList<InstallTarget>> BuildInstallTargetsAsync(string id)
    {
        var targets = new List<InstallTarget>();
        foreach (var instance in Instances.Where(instance => instance.Exists))
        {
            string? installed = null;
            try
            {
                installed = (await InstalledManifestStore.LoadAsync(instance.Path)).Find(id)?.Version;
            }
            catch (LauncherException exception)
            {
                Log.Warning($"インストールの記録を読めませんでした: {instance.Path}", exception);
            }

            targets.Add(new InstallTarget(instance, installed));
        }

        return targets;
    }

    private async Task<DownloadedPackage> DownloadAsync(PluginAsset asset, string? expectedSha256)
    {
        using var cancellation = BeginCancelableOperation();
        var progress = new Progress<DownloadProgress>(value =>
        {
            StatusText = value.TotalBytes is > 0
                ? $"ダウンロード中: {asset.Name} {value.BytesReceived * 100 / value.TotalBytes.Value}%"
                : $"ダウンロード中: {asset.Name} {PluginText.Size(value.BytesReceived)}";
        });
        try
        {
            return await Services.Downloader.DownloadAsync(asset.Url, asset.Name, expectedSha256, progress, cancellation.Token);
        }
        finally
        {
            EndCancelableOperation();
        }
    }

    private async Task InstallIntoAsync(IReadOnlyList<InstanceItemViewModel> targets, string packagePath, PluginPackageInfo info)
    {
        IsBusy = true;
        var failures = new List<string>();
        try
        {
            foreach (var target in targets)
            {
                StatusText = $"インストール中: {info.Name} -> {target.Name}";
                try
                {
                    await Task.Run(() => Services.Installer.InstallAsync(target.Path, packagePath, info));
                }
                catch (LauncherException exception)
                {
                    Log.Warning(exception.Message, exception.InnerException);
                    failures.Add($"{target.Name}: {exception.Message}");
                }
            }
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshInstalledPluginsAsync();
        await RefreshUpdateCountsAsync();
        StatusText = $"{info.Name} {PluginText.Version(info.Version)} を {targets.Count - failures.Count} 件のYMM4に入れました";
        if (failures.Count > 0)
        {
            await Dialogs.ShowMessageAsync("入れられなかったYMM4", string.Join(Environment.NewLine, failures));
        }
    }

    private CancellationTokenSource BeginCancelableOperation()
    {
        operationCancellation = new CancellationTokenSource();
        CanCancelOperation = true;
        IsBusy = true;
        return operationCancellation;
    }

    private void EndCancelableOperation()
    {
        operationCancellation = null;
        CanCancelOperation = false;
        IsBusy = false;
    }
}
