using YMM4Launcher.Core;
using YMM4Launcher.Core.Diagnostics;
using YMM4Launcher.Core.Environments;
using YMM4Launcher.Core.Plugins;
using YMM4Launcher.Services;
using YMM4Launcher.ViewModels;

namespace YMM4Launcher.Views;

// user\ 以下をツリーで選んで .ymm4env に書き出す
public sealed class EnvironmentExportDialog
{
    private readonly DialogService dialogs;
    private readonly InstanceItemViewModel instance;
    private readonly TreeView tree = new() { SelectionMode = TreeViewSelectionMode.Multiple, Height = 300, CanDragItems = false, CanReorderItems = false };
    private readonly Dictionary<TreeViewNode, string> paths = [];
    private readonly CheckBox redownloadBox = new() { Content = "GitHubのプラグインはファイルを入れず、復元するときにGitHubから取り直す", IsChecked = true };
    private readonly CheckBox otherPluginsBox = new() { Content = "GitHub以外のプラグイン（BOOTHや手動で入れたもの）のファイルも入れる", IsChecked = false };
    private readonly TextBlock warningText = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly TextBlock messageText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar progressBar = new() { Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed };
    private CancellationTokenSource? cancellation;
    private EnvironmentManifest? result;
    private string? savedPath;

    public EnvironmentExportDialog(DialogService dialogs, InstanceItemViewModel instance)
    {
        this.dialogs = dialogs;
        this.instance = instance;
    }

    public async Task<(EnvironmentManifest Manifest, string Path)?> RunAsync()
    {
        var root = await Task.Run(() => EnvironmentArchive.BuildTree(instance.Path));
        var dialog = dialogs.CreateDialog($"環境の書き出し: {instance.Name}", BuildContent(root));
        dialog.PrimaryButtonText = "書き出す...";
        dialog.CloseButtonText = "キャンセル";
        dialog.DefaultButton = ContentDialogButton.Primary;
        dialog.PrimaryButtonClick += async (sender, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                args.Cancel = !await ExportAsync(sender);
            }
            finally
            {
                deferral.Complete();
            }
        };
        dialog.CloseButtonClick += (_, args) =>
        {
            if (cancellation is not null)
            {
                cancellation.Cancel();
                args.Cancel = true;
            }
        };

        await dialogs.ShowAsync(dialog);
        return result is null ? null : (result, savedPath!);
    }

    private StackPanel BuildContent(EnvironmentNode root)
    {
        var panel = new StackPanel { Width = 520, Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = "書き出すものを選んでください（user フォルダの中）", TextWrapping = TextWrapping.Wrap });

        var rootNode = CreateNode(root);
        rootNode.IsExpanded = true;
        tree.RootNodes.Add(rootNode);
        // 表示される前に選ぶと子に反映されないため、読み込まれてから全体を選ぶ
        tree.Loaded += (_, _) =>
        {
            tree.SelectedNodes.Add(rootNode);

            // YMM4が作業中に使う一時フォルダは、移す意味がないため最初は外す
            foreach (var child in rootNode.Children.Where(child => paths[child] == $"{EnvironmentArchive.UserDirectoryName}/temp").ToArray())
            {
                tree.SelectedNodes.Remove(child);
            }

            UpdateWarning();
        };
        tree.SelectionChanged += (_, _) => UpdateWarning();
        var border = ThemedXaml.Create<Border>("<Border BorderThickness=\"1\" BorderBrush=\"{ThemeResource YmmSeparatorBrush}\" />");
        border.Child = tree;
        panel.Children.Add(border);
        panel.Children.Add(redownloadBox);
        panel.Children.Add(otherPluginsBox);
        panel.Children.Add(new TextBlock
        {
            Text = "有料のプラグインなどは、人に渡すと配布の条件に反する場合があります。",
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["YmmSecondaryTextStyle"],
        });
        warningText.Text = "user\\setting には、暗号化して保存したAPIキーやパスワードが含まれます。人に渡すファイルには入れないでください。";
        panel.Children.Add(warningText);
        panel.Children.Add(progressBar);
        panel.Children.Add(messageText);
        UpdateWarning();
        return panel;
    }

    private TreeViewNode CreateNode(EnvironmentNode node)
    {
        var label = node.IsDirectory ? $"{node.Name}  ({PluginText.Size(node.Size)})" : $"{node.Name}  ({PluginText.Size(node.Size)})";
        var treeNode = new TreeViewNode { Content = label };
        paths[treeNode] = node.RelativePath;
        foreach (var child in node.Children)
        {
            treeNode.Children.Add(CreateNode(child));
        }

        return treeNode;
    }

    // 親が選ばれていればその下はまとめて1つのパスにする。一部だけ選ばれた親は子をたどる
    private List<string> CollectSelected()
    {
        var selected = new HashSet<TreeViewNode>(tree.SelectedNodes);
        var result = new List<string>();
        void Walk(TreeViewNode node)
        {
            if (selected.Contains(node))
            {
                result.Add(paths[node]);
                return;
            }

            foreach (var child in node.Children)
            {
                Walk(child);
            }
        }

        foreach (var node in tree.RootNodes)
        {
            Walk(node);
        }

        return result;
    }

    private void UpdateWarning()
    {
        warningText.Visibility = EnvironmentArchive.ContainsSettings(CollectSelected()) ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task<bool> ExportAsync(ContentDialog dialog)
    {
        var selected = CollectSelected();
        if (selected.Count == 0)
        {
            messageText.Text = "書き出すものを1つ以上選んでください。";
            return false;
        }

        var suggested = $"{instance.Name}-{DateTime.Now:yyyyMMdd}";
        var path = await dialogs.PickSaveFileAsync(suggested, "YMM4の環境", EnvironmentManifest.Extension);
        if (path is null)
        {
            return false;
        }

        cancellation = new CancellationTokenSource();
        dialog.IsPrimaryButtonEnabled = false;
        progressBar.Visibility = Visibility.Visible;
        try
        {
            var options = new ExportOptions
            {
                SelectedPaths = selected,
                RedownloadGitHubPlugins = redownloadBox.IsChecked == true,
                IncludeOtherPlugins = otherPluginsBox.IsChecked == true,
            };
            var progress = new Progress<ArchiveProgress>(value =>
            {
                progressBar.Value = value.TotalFiles == 0 ? 0 : (double)value.Files / value.TotalFiles;
                messageText.Text = $"書き出し中 {value.Files} / {value.TotalFiles}  {value.CurrentPath}";
            });
            result = await Task.Run(() => EnvironmentArchive.ExportAsync(instance.Path, instance.Name, instance.Model.Version, options, path, progress, cancellation.Token));
            savedPath = path;
            return true;
        }
        catch (OperationCanceledException)
        {
            messageText.Text = "中止しました。途中までのファイルは残していません。";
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
            cancellation.Dispose();
            cancellation = null;
            dialog.IsPrimaryButtonEnabled = true;
            progressBar.Visibility = Visibility.Collapsed;
        }
    }
}

public sealed record RestoreOutcome(string InstanceName, int Files, string? BackupDirectory, IReadOnlyList<string> Notes, IReadOnlyList<string> Failures, IReadOnlyList<string> Skipped);

// .ymm4env の中身を見せ、復元先を選ばせてから書き戻す
public sealed class EnvironmentRestoreDialog
{
    private readonly DialogService dialogs;
    private readonly AppServices services;
    private readonly string archivePath;
    private readonly EnvironmentManifest manifest;
    private readonly IReadOnlyList<InstanceItemViewModel> instances;
    private readonly ComboBox targetBox = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox overwriteBox = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock messageText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar progressBar = new() { Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed };
    private ContentDialog? dialog;
    private RestorePlan? plan;
    private CancellationTokenSource? cancellation;
    private RestoreOutcome? outcome;

    public EnvironmentRestoreDialog(DialogService dialogs, AppServices services, string archivePath, EnvironmentManifest manifest, IReadOnlyList<InstanceItemViewModel> instances)
    {
        this.dialogs = dialogs;
        this.services = services;
        this.archivePath = archivePath;
        this.manifest = manifest;
        this.instances = instances;
    }

    public async Task<RestoreOutcome?> RunAsync(InstanceItemViewModel? initial)
    {
        dialog = dialogs.CreateDialog($"環境の復元: {Path.GetFileName(archivePath)}", BuildContent());
        dialog.PrimaryButtonText = "復元";
        dialog.CloseButtonText = "キャンセル";
        dialog.DefaultButton = ContentDialogButton.Primary;
        dialog.IsPrimaryButtonEnabled = false;
        dialog.PrimaryButtonClick += async (sender, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                args.Cancel = !await RestoreAsync(sender);
            }
            finally
            {
                deferral.Complete();
            }
        };
        dialog.CloseButtonClick += (_, args) =>
        {
            if (cancellation is not null)
            {
                cancellation.Cancel();
                args.Cancel = true;
            }
        };
        dialog.Opened += async (_, _) =>
        {
            targetBox.SelectedIndex = initial is null ? 0 : Math.Max(0, instances.ToList().IndexOf(initial));
            await UpdatePlanAsync();
        };

        await dialogs.ShowAsync(dialog);
        return outcome;
    }

    private StackPanel BuildContent()
    {
        var panel = new StackPanel { Width = 520, Spacing = 6 };
        panel.Children.Add(new TextBlock
        {
            Text = $"書き出し元: {manifest.SourceName ?? "不明"}（YMM4 {manifest.Ymm4Version ?? "バージョン不明"}）  {manifest.CreatedAt.ToLocalTime():yyyy/MM/dd HH:mm}",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBlock { Text = $"ファイル {manifest.FileCount} 件（{PluginText.Size(manifest.TotalBytes)}）: {string.Join("、", manifest.Paths)}", TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["YmmSecondaryTextStyle"] });

        if (manifest.Plugins.Count > 0)
        {
            panel.Children.Add(new TextBlock { Text = "プラグイン", Style = (Style)Application.Current.Resources["YmmSectionHeaderStyle"] });
            var lines = manifest.Plugins.Select(plugin =>
                $"{plugin.Name ?? plugin.Id} {PluginText.Version(plugin.Version)}: " + plugin.Mode switch
                {
                    PluginRestoreMode.Included => "ファイルから戻す",
                    PluginRestoreMode.Redownload => "GitHubから取り直す",
                    _ => "入っていません（手動で入れてください）",
                });
            panel.Children.Add(new ScrollViewer
            {
                MaxHeight = 160,
                Content = new TextBlock { Text = string.Join(Environment.NewLine, lines), TextWrapping = TextWrapping.Wrap },
            });
        }

        panel.Children.Add(new TextBlock { Text = "復元先", Style = (Style)Application.Current.Resources["YmmSectionHeaderStyle"] });
        foreach (var instance in instances)
        {
            targetBox.Items.Add($"{instance.Name}  {instance.VersionText}");
        }

        targetBox.SelectionChanged += async (_, _) => await UpdatePlanAsync();
        overwriteBox.Checked += (_, _) => UpdatePrimary();
        overwriteBox.Unchecked += (_, _) => UpdatePrimary();
        panel.Children.Add(targetBox);
        panel.Children.Add(overwriteBox);
        panel.Children.Add(progressBar);
        panel.Children.Add(messageText);
        return panel;
    }

    private InstanceItemViewModel? Target => targetBox.SelectedIndex >= 0 && targetBox.SelectedIndex < instances.Count ? instances[targetBox.SelectedIndex] : null;

    private async Task UpdatePlanAsync()
    {
        plan = null;
        overwriteBox.Visibility = Visibility.Collapsed;
        overwriteBox.IsChecked = false;
        var target = Target;
        if (target is null)
        {
            UpdatePrimary();
            return;
        }

        try
        {
            plan = await Task.Run(() => EnvironmentArchive.PlanRestoreAsync(archivePath, target.Path));
            messageText.Text = plan.Overwrites.Count == 0 ? "上書きするファイルはありません。" : string.Empty;
            if (plan.Overwrites.Count > 0)
            {
                overwriteBox.Content = $"{plan.Overwrites.Count} 件のファイルを上書きする（上書き前のファイルは YMM4 のフォルダの {EnvironmentArchive.RestoreBackupDirectoryName} に退避します）";
                overwriteBox.Visibility = Visibility.Visible;
            }
        }
        catch (LauncherException exception)
        {
            Log.Warning(exception.Message, exception.InnerException);
            messageText.Text = exception.Message;
        }

        UpdatePrimary();
    }

    private void UpdatePrimary()
    {
        if (dialog is not null)
        {
            dialog.IsPrimaryButtonEnabled = plan is not null && (plan.Overwrites.Count == 0 || overwriteBox.IsChecked == true) && cancellation is null;
        }
    }

    private async Task<bool> RestoreAsync(ContentDialog sender)
    {
        var target = Target;
        if (target is null || plan is null)
        {
            return false;
        }

        if (services.Processes.IsRunning(target.Path))
        {
            messageText.Text = "復元先のYMM4が起動中です。YMM4を終了してからやり直してください。";
            return false;
        }

        cancellation = new CancellationTokenSource();
        sender.IsPrimaryButtonEnabled = false;
        targetBox.IsEnabled = false;
        overwriteBox.IsEnabled = false;
        progressBar.Visibility = Visibility.Visible;
        var notes = new List<string>();
        var failures = new List<string>();
        try
        {
            var token = cancellation.Token;
            var progress = new Progress<ArchiveProgress>(value =>
            {
                progressBar.Value = value.TotalFiles == 0 ? 0 : (double)value.Files / value.TotalFiles;
                messageText.Text = $"復元中 {value.Files} / {value.TotalFiles}  {value.CurrentPath}";
            });
            var files = await Task.Run(() => EnvironmentArchive.RestoreFilesAsync(archivePath, target.Path, progress, token));
            await Task.Run(() => EnvironmentArchive.RegisterIncludedPluginsAsync(target.Path, manifest, token));

            var redownload = manifest.Plugins.Where(plugin => plugin.Mode == PluginRestoreMode.Redownload).ToList();
            var client = services.CreateGitHubClient();
            for (var index = 0; index < redownload.Count; index++)
            {
                var plugin = redownload[index];
                var name = plugin.Name ?? plugin.Id;
                progressBar.Value = (double)index / redownload.Count;
                messageText.Text = $"GitHubから取り直しています {index + 1} / {redownload.Count}: {name}";
                try
                {
                    var resolved = await PluginReleaseResolver.ResolveAsync(client, plugin, token);
                    if (!resolved.SameVersion)
                    {
                        notes.Add($"{name}: 同じ版が見つからないかファイルが差し替えられていたため、{PluginText.Version(resolved.Version)} を入れました");
                    }

                    var package = await services.Downloader.DownloadAsync(resolved.Url, resolved.Name, resolved.Sha256, null, token);
                    var info = new PluginPackageInfo
                    {
                        Id = plugin.Id,
                        Name = plugin.Name,
                        Version = resolved.Version,
                        Source = PluginSource.Github,
                        Repository = plugin.Repository,
                        PageUrl = plugin.PageUrl,
                        AssetName = resolved.Name,
                        Sha256 = package.Sha256,
                    };
                    await Task.Run(() => services.Installer.InstallAsync(target.Path, package.Path, info, token));
                    if (plugin.Pinned)
                    {
                        await services.Installer.SetPinnedAsync(target.Path, plugin.Id, true, token);
                    }

                    if (plugin.Disabled)
                    {
                        await services.Installer.SetDisabledAsync(target.Path, plugin.Id, true, token);
                    }
                }
                catch (LauncherException exception)
                {
                    Log.Warning(exception.Message, exception.InnerException);
                    failures.Add($"{name}: {exception.Message}");
                }
            }

            var skipped = manifest.Plugins.Where(plugin => plugin.Mode == PluginRestoreMode.Skipped).Select(plugin => plugin.Name ?? plugin.Id).ToList();
            outcome = new RestoreOutcome(target.Name, files.Written, files.BackupDirectory, notes, failures, skipped);
            return true;
        }
        catch (OperationCanceledException)
        {
            messageText.Text = "中止しました。上書きしたファイルは退避フォルダから戻せます。";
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
            cancellation.Dispose();
            cancellation = null;
            targetBox.IsEnabled = true;
            overwriteBox.IsEnabled = true;
            progressBar.Visibility = Visibility.Collapsed;
            UpdatePrimary();
        }
    }
}
