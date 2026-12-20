using System.Globalization;

namespace YMM4Launcher.Core.Plugins;

public static class VersionComparer
{
    // 「1.2.10」「v1.2.10-beta」「4.53.0.3」のような形式を数字の並びとして比べる。
    // 数字でない後ろの部分（-beta など）が付いているものは、付いていないものより古いとみなす
    public static int Compare(string? left, string? right)
    {
        if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (string.IsNullOrWhiteSpace(left))
        {
            return -1;
        }

        if (string.IsNullOrWhiteSpace(right))
        {
            return 1;
        }

        var (leftNumbers, leftSuffix) = Parse(left);
        var (rightNumbers, rightSuffix) = Parse(right);
        if (leftNumbers.Count == 0 || rightNumbers.Count == 0)
        {
            return string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
        }

        var length = Math.Max(leftNumbers.Count, rightNumbers.Count);
        for (var index = 0; index < length; index++)
        {
            var a = index < leftNumbers.Count ? leftNumbers[index] : 0;
            var b = index < rightNumbers.Count ? rightNumbers[index] : 0;
            if (a != b)
            {
                return a.CompareTo(b);
            }
        }

        if (leftSuffix.Length == 0 && rightSuffix.Length == 0)
        {
            return 0;
        }

        if (leftSuffix.Length == 0)
        {
            return 1;
        }

        if (rightSuffix.Length == 0)
        {
            return -1;
        }

        return string.Compare(leftSuffix, rightSuffix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsInRange(string? version, string? min, string? max)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return true;
        }

        return (string.IsNullOrWhiteSpace(min) || Compare(version, min) >= 0)
            && (string.IsNullOrWhiteSpace(max) || Compare(version, max) <= 0);
    }

    private static (List<long> Numbers, string Suffix) Parse(string version)
    {
        var text = version.Trim();
        if (text.Length > 1 && (text[0] == 'v' || text[0] == 'V') && char.IsAsciiDigit(text[1]))
        {
            text = text[1..];
        }

        var numbers = new List<long>();
        var position = 0;
        while (position < text.Length)
        {
            var start = position;
            while (position < text.Length && char.IsAsciiDigit(text[position]))
            {
                position++;
            }

            if (position == start || !long.TryParse(text.AsSpan(start, position - start), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                break;
            }

            numbers.Add(number);
            if (position < text.Length && text[position] == '.' && position + 1 < text.Length && char.IsAsciiDigit(text[position + 1]))
            {
                position++;
                continue;
            }

            break;
        }

        return (numbers, text[position..].TrimStart('-', '+', '.', '_', ' '));
    }
}

public static class UpdateChecker
{
    // 入れている版より新しく、入れられるファイルがある版を返す。固定しているものは対象外
    public static PluginRelease? GetAvailableRelease(InstalledPluginRecord record, PluginEntry entry, bool includePrerelease)
    {
        if (record.Pinned || record.Source == PluginSource.Local)
        {
            return null;
        }

        PluginRelease? best = null;
        foreach (var candidate in new[] { entry.Latest, includePrerelease ? entry.Prerelease : null })
        {
            if (candidate?.Asset is null)
            {
                continue;
            }

            if (best is null || VersionComparer.Compare(candidate.Version, best.Version) > 0)
            {
                best = candidate;
            }
        }

        if (best is null)
        {
            return null;
        }

        // 管理下に取り込んだがバージョンが分からないものは、更新できるものとして扱う
        if (string.IsNullOrWhiteSpace(record.Version))
        {
            return best;
        }

        var compared = VersionComparer.Compare(best.Version, record.Version);
        if (compared > 0)
        {
            return best;
        }

        // 同じバージョン名でファイルが差し替えられた場合も更新として扱う
        var replaced = compared == 0
            && record.Sha256 is { Length: > 0 } installed
            && !string.Equals(installed, best.Asset!.Sha256, StringComparison.OrdinalIgnoreCase);
        return replaced ? best : null;
    }

    public static PluginRelease? GetInstallRelease(PluginEntry entry, bool includePrerelease)
    {
        var latest = entry.Latest?.Asset is not null ? entry.Latest : null;
        var preview = entry.Prerelease?.Asset is not null ? entry.Prerelease : null;
        if (includePrerelease && preview is not null && (latest is null || VersionComparer.Compare(preview.Version, latest.Version) > 0))
        {
            return preview;
        }

        return latest ?? preview;
    }

    public static bool IsCompatible(PluginEntry entry, string? ymm4Version) =>
        entry.Ymm4 is null || VersionComparer.IsInRange(ymm4Version, entry.Ymm4.Min, entry.Ymm4.Max);
}
