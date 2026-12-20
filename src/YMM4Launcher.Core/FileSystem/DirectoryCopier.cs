namespace YMM4Launcher.Core.FileSystem;

public sealed record CopyProgress(long CopiedBytes, long TotalBytes, string CurrentFile)
{
    public double Ratio => TotalBytes <= 0 ? 1 : (double)CopiedBytes / TotalBytes;
}

public static class DirectoryCopier
{
    private const int BufferSize = 1024 * 1024;

    public static long MeasureSize(string directory, CancellationToken cancellationToken = default)
    {
        long total = 0;
        foreach (var file in Directory.EnumerateFiles(directory, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            cancellationToken.ThrowIfCancellationRequested();
            total += new FileInfo(file).Length;
        }

        return total;
    }

    public static async Task CopyAsync(
        string source,
        string destination,
        IProgress<CopyProgress>? progress = null,
        CancellationToken cancellationToken = default,
        Func<string, bool>? includeRelativePath = null)
    {
        var total = MeasureSize(source, cancellationToken);
        long copied = 0;
        Directory.CreateDirectory(destination);
        var enumeration = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

        foreach (var directory in Directory.EnumerateDirectories(source, "*", enumeration))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(source, directory);
            if (includeRelativePath is not null && !includeRelativePath(relative))
            {
                continue;
            }

            Directory.CreateDirectory(Path.Combine(destination, relative));
        }

        var buffer = new byte[BufferSize];
        foreach (var file in Directory.EnumerateFiles(source, "*", enumeration))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(source, file);
            if (includeRelativePath is not null && !includeRelativePath(relative))
            {
                continue;
            }

            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, BufferSize, useAsync: true))
            await using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
            {
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    copied += read;
                    progress?.Report(new CopyProgress(copied, total, relative));
                }
            }

            File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(file));
        }

        progress?.Report(new CopyProgress(total, total, string.Empty));
    }

    public static void DeleteQuietly(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Log.Warning($"一時フォルダを削除できませんでした: {directory}", exception);
        }
    }
}
