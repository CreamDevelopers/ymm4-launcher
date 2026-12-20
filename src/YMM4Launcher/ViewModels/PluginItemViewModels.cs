using YMM4Launcher.Core.Plugins;

namespace YMM4Launcher.ViewModels;

public static class PluginText
{
    public static string Source(PluginSource source) => source switch
    {
        PluginSource.Github => "GitHub",
        PluginSource.Booth => "BOOTH",
        PluginSource.Local => "ファイル",
        _ => "その他",
    };

    public static string Version(string? version) => string.IsNullOrWhiteSpace(version) ? "バージョン不明" : Label(version);

    // 「ver.1.2」や「Release」のようなタグもあるため、数字で始まるときだけ v を付ける
    public static string Label(string version) => version.Length > 0 && char.IsAsciiDigit(version[0]) ? $"v{version}" : version;

    public static string Size(long bytes) => bytes switch
    {
        >= 1024 * 1024 => $"{bytes / 1024d / 1024d:0.0} MB",
        >= 1024 => $"{bytes / 1024d:0} KB",
        _ => $"{bytes} バイト",
    };
}

public sealed partial class CatalogItemViewModel : ObservableObject
{
    public CatalogItemViewModel(PluginEntry entry)
    {
        Entry = entry;
        SearchText = string.Join('\n', entry.Name, entry.Author ?? "", entry.Description ?? "", entry.Id).ToLowerInvariant();
    }

    public PluginEntry Entry { get; }

    public string SearchText { get; }

    public string Id => Entry.Id;

    public string Name => Entry.Name;

    public string Author => Entry.Author ?? "作者不明";

    public string Description => string.IsNullOrWhiteSpace(Entry.Description) ? "説明はありません" : Entry.Description;

    public string TypesText => Entry.Types.Count == 0 ? "種類なし" : string.Join("、", Entry.Types);

    public string SourceText => PluginText.Source(Entry.Source);

    public string LatestVersionText => Entry.Latest is { } latest ? PluginText.Label(latest.Version) : "-";

    public string LatestDateText => Entry.Latest?.PublishedAt is { } date ? date.ToLocalTime().ToString("yyyy/MM/dd") : "-";

    public string PrereleaseText => Entry.Prerelease is { } preview ? $"{PluginText.Label(preview.Version)}（{preview.PublishedAt?.ToLocalTime():yyyy/MM/dd}）" : "なし";

    public string AssetText => Entry.Latest?.Asset is { } asset ? $"{asset.Name}（{PluginText.Size(asset.Size)}）" : "インストールできるファイルはありません";

    public string CompatibilityText => Entry.Ymm4 is { } ymm4 && (ymm4.Min is not null || ymm4.Max is not null)
        ? $"{ymm4.Min ?? "指定なし"} 〜 {ymm4.Max ?? "指定なし"}"
        : "指定なし";

    public bool IsGitHub => Entry.Source == PluginSource.Github && Entry.Repository is not null;

    public bool CanInstall => IsGitHub && (Entry.Latest?.Asset is not null || Entry.Prerelease?.Asset is not null);

    public bool CannotInstall => !CanInstall;

    public bool HasAuthorUrl => !string.IsNullOrWhiteSpace(Entry.AuthorUrl);

    public bool HasRepository => Entry.Repository is not null;

    [ObservableProperty]
    public partial string InstalledText { get; set; } = string.Empty;
}

public sealed partial class InstalledPluginItemViewModel : ObservableObject
{
    public InstalledPluginItemViewModel(InstalledPlugin plugin, PluginEntry? entry, bool includePrerelease)
    {
        Plugin = plugin;
        Entry = entry;
        Available = entry is null || plugin.Record is null ? null : UpdateChecker.GetAvailableRelease(plugin.Record, entry, includePrerelease);
    }

    public InstalledPlugin Plugin { get; }

    public PluginEntry? Entry { get; }

    public PluginRelease? Available { get; }

    public string Key => Plugin.Key;

    public string Name => Plugin.IsManaged && Entry is not null && string.IsNullOrWhiteSpace(Plugin.Record!.Name) ? Entry.Name : Plugin.DisplayName;

    public string VersionText => PluginText.Version(Plugin.Version);

    public bool IsManaged => Plugin.IsManaged;

    public bool IsUnmanaged => !Plugin.IsManaged;

    public bool HasUpdate => Available is not null;

    public bool IsPinned => Plugin.Record?.Pinned == true;

    public bool IsDisabled => Plugin.IsDisabled;

    public string PinCommandText => IsPinned ? "固定を解除" : "バージョンを固定";

    public string DisableCommandText => IsDisabled ? "有効にする" : "無効にする";

    public string UpdateText => Available is { } release ? $"{PluginText.Label(release.Version)} があります" : string.Empty;

    public string StateText
    {
        get
        {
            var states = new List<string>();
            if (!Plugin.IsManaged)
            {
                states.Add("ランチャーの管理外");
            }

            if (Plugin.IsMissing)
            {
                states.Add("フォルダが見つかりません");
            }

            if (Plugin.IsDisabled)
            {
                states.Add("無効");
            }

            if (Plugin.Record?.Pinned == true)
            {
                states.Add("バージョン固定");
            }

            return string.Join("・", states);
        }
    }

    public string SourceText => Plugin.Record is { } record ? PluginText.Source(record.Source) : "手動";
}
