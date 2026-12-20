using YMM4Launcher.Core.Diagnostics;

namespace YMM4Launcher.Core.Instances;

public sealed record ScanProgress(string CurrentDirectory, int ScannedDirectories, int FoundCount);

public static class Ymm4Scanner
{
    public const int DefaultMaxDepth = 6;

    // YMM4本体の中やプラグインの中まで潜ると時間がかかるだけなので、見つけたフォルダの下は探さない
    private static readonly HashSet<string> SkippedDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin",
        "System Volume Information",
        "Windows",
        "node_modules",
        ".git",
        "AppData",
    };

    public static Task<IReadOnlyList<string>> ScanAsync(
        string root,
        int maxDepth = DefaultMaxDepth,
        IProgress<ScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            throw new LauncherException($"フォルダが見つかりません: {root}");
        }

        if (maxDepth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDepth));
        }

        return Task.Run(() => Scan(Ymm4Folder.NormalizePath(root), maxDepth, progress, cancellationToken), cancellationToken);
    }

    private static IReadOnlyList<string> Scan(string root, int maxDepth, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var found = new List<string>();
        var pending = new Stack<(string Path, int Depth)>();
        pending.Push((root, 0));
        var scanned = 0;

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (current, depth) = pending.Pop();
            scanned++;
            if (scanned % 50 == 0)
            {
                progress?.Report(new ScanProgress(current, scanned, found.Count));
            }

            if (Ymm4Folder.IsYmm4Folder(current))
            {
                found.Add(current);
                continue;
            }

            if (depth >= maxDepth)
            {
                continue;
            }

            foreach (var child in EnumerateChildDirectories(current))
            {
                pending.Push((child, depth + 1));
            }
        }

        progress?.Report(new ScanProgress(root, scanned, found.Count));
        found.Sort(StringComparer.OrdinalIgnoreCase);
        return found;
    }

    private static IEnumerable<string> EnumerateChildDirectories(string directory)
    {
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
        };

        try
        {
            return Directory.EnumerateDirectories(directory, "*", options)
                .Where(child => !SkippedDirectoryNames.Contains(Path.GetFileName(child)))
                .ToList();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Debug($"フォルダを読めませんでした: {directory} ({exception.Message})");
            return [];
        }
    }
}
