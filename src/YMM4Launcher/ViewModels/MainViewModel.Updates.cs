using YMM4Launcher.Core;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.Instances;
using YMM4Launcher.Core.Plugins;

namespace YMM4Launcher.ViewModels;

public sealed record PluginUpdatePlan(InstanceItemViewModel Instance, InstalledPluginRecord Record, PluginEntry Entry, PluginRelease Release)
{
    public bool IsCompatible => UpdateChecker.IsCompatible(Entry, Instance.Model.Version);

    public string Name => string.IsNullOrWhiteSpace(Record.Name) ? Entry.Name : Record.Name;
}

// 更新・固定・有効と無効・前の版に戻す
public partial class MainViewModel
{
    private bool startupCheckDone;

    [RelayCommand(CanExecute = nameof(CanUpdateSelectedPlugin))]
    private Task UpdatePluginAsync() => RunAsync(async () =>
    {
        var plugin = SelectedInstalledPlugin!;
        var plan = new PluginUpdatePlan(SelectedInstance!, plugin.Plugin.Record!, plugin.Entry!, plugin.Available!);
        await ApplyUpdatesAsync([plan], interactive: true);
    });

    private bool CanUpdateSelectedPlugin() => SelectedInstalledPlugin is { HasUpdate: true, Entry: not null, Plugin.Record: not null } && SelectedInstance is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task UpdateAllInSelectedAsync() => RunAsync(async () =>
    {
        var plans = await BuildUpdatePlansAsync([SelectedInstance!]);
        if (plans.Count == 0)
        {
            StatusText = $"更新はありません: {SelectedInstance!.Name}";
            return;
        }

        await ApplyUpdatesAsync(plans, interactive: true);
    });

    [RelayCommand]
    private Task UpdateAllInstancesAsync() => RunAsync(async () =>
    {
        var plans = await BuildUpdatePlansAsync(Instances);
        if (plans.Count == 0)
        {
            StatusText = "更新はありません";
            return;
        }

        var lines = plans.Select(plan => $"{plan.Instance.Name}: {plan.Name} {PluginText.Version(plan.Record.Version)} → {PluginText.Label(plan.Release.Version)}");
        var confirmed = await Dialogs.ConfirmAsync("すべて更新", $"次の {plans.Count} 件を更新します。{Environment.NewLine}{string.Join(Environment.NewLine, lines)}", "更新");
        if (confirmed)
        {
            await ApplyUpdatesAsync(plans, interactive: true);
        }
    });

    [RelayCommand(CanExecute = nameof(CanUninstall))]
    private Task TogglePinAsync() => RunAsync(async () =>
    {
        var plugin = SelectedInstalledPlugin!;
        var pinned = !plugin.IsPinned;
        await Services.Installer.SetPinnedAsync(SelectedInstance!.Path, plugin.Key, pinned);
        await RefreshInstalledPluginsAsync();
        StatusText = pinned ? $"バージョンを固定しました: {plugin.Name}" : $"バージョンの固定を解除しました: {plugin.Name}";
    });

    [RelayCommand(CanExecute = nameof(CanUninstall))]
    private Task ToggleDisabledAsync() => RunAsync(async () =>
    {
        var plugin = SelectedInstalledPlugin!;
        var disabled = !plugin.IsDisabled;
        await Services.Installer.SetDisabledAsync(SelectedInstance!.Path, plugin.Key, disabled);
        await RefreshInstalledPluginsAsync();
        StatusText = disabled ? $"無効にしました: {plugin.Name}（次にYMM4を起動したときから読み込まれません）" : $"有効にしました: {plugin.Name}";
    });

    [RelayCommand(CanExecute = nameof(CanRollback))]
    private Task RollbackPluginAsync() => RunAsync(async () =>
    {
        var instance = SelectedInstance!;
        var plugin = SelectedInstalledPlugin!;
        var backup = PluginInstaller.ListBackups(instance.Path, plugin.Key).FirstOrDefault()
            ?? throw new LauncherException("戻せる前の版がありません。");
        var confirmed = await Dialogs.ConfirmAsync(
            "前の版に戻す",
            $"「{plugin.Name}」を {PluginText.Version(backup.Version)}（{backup.CreatedAt:yyyy/MM/dd HH:mm} に退避）に戻します。{Environment.NewLine}戻したあとは、勝手に更新されないようバージョンを固定します。",
            "戻す");
        if (!confirmed)
        {
            return;
        }

        var restored = await Services.Installer.RollbackAsync(instance.Path, plugin.Key);
        await RefreshInstalledPluginsAsync();
        StatusText = $"{plugin.Name} を {PluginText.Version(restored.Version)} に戻しました";
    });

    private bool CanRollback() =>
        SelectedInstalledPlugin?.IsManaged == true
        && SelectedInstance is not null
        && PluginInstaller.ListBackups(SelectedInstance.Path, SelectedInstalledPlugin.Key).Count > 0;

    // 起動して最初に一覧を取れたときだけ確認する。手動の再読み込みでは知らせない
    private async Task OnIndexLoadedAsync()
    {
        if (startupCheckDone)
        {
            return;
        }

        startupCheckDone = true;
        var settings = Services.Settings.Current;
        if (!settings.CheckUpdatesOnStartup)
        {
            return;
        }

        var plans = await BuildUpdatePlansAsync(Instances);
        if (plans.Count == 0)
        {
            return;
        }

        if (settings.AutoUpdate)
        {
            await ApplyUpdatesAsync(plans, interactive: false);
            return;
        }

        StatusText = $"プラグインの更新が {plans.Count} 件あります。「ツール」→「すべてのYMM4のプラグインを更新」で更新できます";
    }

    private async Task<List<PluginUpdatePlan>> BuildUpdatePlansAsync(IEnumerable<InstanceItemViewModel> instances)
    {
        var plans = new List<PluginUpdatePlan>();
        foreach (var instance in instances.Where(instance => instance.Exists).ToArray())
        {
            InstalledManifest manifest;
            try
            {
                manifest = await InstalledManifestStore.LoadAsync(instance.Path);
            }
            catch (LauncherException exception)
            {
                Log.Warning($"インストールの記録を読めませんでした: {instance.Path}", exception);
                continue;
            }

            foreach (var record in manifest.Plugins)
            {
                if (indexById.TryGetValue(record.Id, out var entry)
                    && UpdateChecker.GetAvailableRelease(record, entry, IncludePrerelease) is { } release)
                {
                    plans.Add(new PluginUpdatePlan(instance, record, entry, release));
                }
            }
        }

        return plans;
    }

    // interactive でないとき（起動時の自動更新）は、対応範囲外のものと起動中のYMM4は飛ばして結果だけ知らせる
    private async Task ApplyUpdatesAsync(IReadOnlyList<PluginUpdatePlan> plans, bool interactive)
    {
        var targets = plans.ToList();
        var incompatible = targets.Where(plan => !plan.IsCompatible).ToList();
        if (incompatible.Count > 0)
        {
            var include = false;
            if (interactive)
            {
                var lines = incompatible.Select(plan =>
                    $"{plan.Name}: 対応 {plan.Entry.Ymm4?.Min ?? "指定なし"} 〜 {plan.Entry.Ymm4?.Max ?? "指定なし"} / {plan.Instance.Name} は {plan.Instance.VersionText}");
                include = await Dialogs.ConfirmAsync(
                    "対応範囲外のYMM4があります",
                    $"作者が示す対応バージョンに入っていません。動かない場合は「前の版に戻す」で戻せます。{Environment.NewLine}{string.Join(Environment.NewLine, lines)}{Environment.NewLine}{Environment.NewLine}このまま更新しますか。「しない」を選ぶと、これらだけ飛ばします。",
                    "更新する",
                    "しない");
            }

            if (!include)
            {
                targets = targets.Except(incompatible).ToList();
            }
        }

        var skippedRunning = new List<string>();
        if (!interactive)
        {
            foreach (var instance in targets.Select(plan => plan.Instance).Distinct().ToArray())
            {
                if (Services.Processes.IsRunning(instance.Path))
                {
                    skippedRunning.Add(instance.Name);
                    targets.RemoveAll(plan => plan.Instance == instance);
                }
            }
        }

        var failures = new List<string>();
        var updated = 0;
        foreach (var plan in targets)
        {
            try
            {
                var asset = plan.Release.Asset!;
                var package = await DownloadAsync(asset, string.IsNullOrWhiteSpace(asset.Sha256) ? null : asset.Sha256);
                StatusText = $"更新中: {plan.Name} -> {plan.Instance.Name}";
                IsBusy = true;
                try
                {
                    var info = new PluginPackageInfo
                    {
                        Id = plan.Record.Id,
                        Name = plan.Name,
                        Version = plan.Release.Version,
                        Source = plan.Entry.Source,
                        Repository = plan.Entry.Repository ?? plan.Record.Repository,
                        PageUrl = plan.Entry.PageUrl ?? plan.Record.PageUrl,
                        AssetName = asset.Name,
                        Sha256 = package.Sha256,
                    };
                    await Task.Run(() => Services.Installer.InstallAsync(plan.Instance.Path, package.Path, info));
                    updated++;
                }
                finally
                {
                    IsBusy = false;
                }
            }
            catch (OperationCanceledException)
            {
                failures.Add("ユーザーが中止しました。残りは更新していません。");
                break;
            }
            catch (LauncherException exception)
            {
                Log.Warning(exception.Message, exception.InnerException);
                failures.Add($"{plan.Instance.Name} / {plan.Name}: {exception.Message}");
            }
        }

        await RefreshInstalledPluginsAsync();
        await RefreshUpdateCountsAsync();

        var summary = $"{updated} 件を更新しました";
        if (skippedRunning.Count > 0)
        {
            summary += $"。起動中のため飛ばしたYMM4: {string.Join("、", skippedRunning)}";
        }

        if (!interactive && incompatible.Count > 0)
        {
            summary += $"。対応範囲外のため {incompatible.Count} 件を飛ばしました";
        }

        StatusText = summary;
        Log.Info($"{summary}（対象 {plans.Count} 件）");
        if (failures.Count > 0)
        {
            await Dialogs.ShowMessageAsync("更新できなかったプラグイン", $"{string.Join(Environment.NewLine, failures)}{Environment.NewLine}{Environment.NewLine}失敗したものは更新前の状態に戻しています。");
        }
    }
}
