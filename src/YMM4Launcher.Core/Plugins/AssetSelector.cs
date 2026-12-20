using System.Text.RegularExpressions;

namespace YMM4Launcher.Core.Plugins;

public static class AssetSelector
{
    // .ymme はYMM4のプラグイン配布形式（中身はzip）。展開の手間が少ないものから選ぶ
    public static readonly IReadOnlyList<string> PreferredExtensions = [".ymme", ".zip", ".dll"];

    public static bool IsInstallable(string fileName)
    {
        return GetPriority(fileName) >= 0;
    }

    public static int GetPriority(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        for (var index = 0; index < PreferredExtensions.Count; index++)
        {
            if (string.Equals(extension, PreferredExtensions[index], StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }

    // pattern は overrides.yml で指定するワイルドカード（* と ?）。指定があればそれに合うものだけから選ぶ
    public static T? Select<T>(IEnumerable<T> assets, Func<T, string> getName, string? pattern = null)
        where T : class
    {
        var regex = string.IsNullOrWhiteSpace(pattern) ? null : WildcardToRegex(pattern);
        return assets
            .Where(asset => regex is null || regex.IsMatch(getName(asset)))
            .Select((asset, order) => (asset, order, priority: GetPriority(getName(asset))))
            .Where(item => item.priority >= 0)
            .OrderBy(item => item.priority)
            .ThenBy(item => item.order)
            .Select(item => item.asset)
            .FirstOrDefault();
    }

    public static Regex WildcardToRegex(string pattern)
    {
        var escaped = Regex.Escape(pattern.Trim()).Replace(@"\*", ".*", StringComparison.Ordinal).Replace(@"\?", ".", StringComparison.Ordinal);
        return new Regex($"^{escaped}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
