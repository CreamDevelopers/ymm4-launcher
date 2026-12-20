using System.Diagnostics;

namespace YMM4Launcher.Core.Instances;

public static class Ymm4Folder
{
    public const string ExecutableName = "YukkuriMovieMaker.exe";
    public const string UserDirectoryName = "user";
    public const string PluginDirectoryName = "plugin";

    public static string GetExecutablePath(string folder) => Path.Combine(folder, ExecutableName);

    public static string GetUserDirectory(string folder) => Path.Combine(folder, UserDirectoryName);

    public static string GetPluginDirectory(string folder) => Path.Combine(folder, UserDirectoryName, PluginDirectoryName);

    public static bool IsYmm4Folder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return false;
        }

        try
        {
            return File.Exists(GetExecutablePath(folder));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or IOException)
        {
            return false;
        }
    }

    public static string NormalizePath(string folder)
    {
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
    }

    // ProductVersion にはコミットハッシュが付くので、比較しやすい FileVersion を使う
    public static string? ReadVersion(string folder)
    {
        var exe = GetExecutablePath(folder);
        if (!File.Exists(exe))
        {
            return null;
        }

        var info = FileVersionInfo.GetVersionInfo(exe);
        if (!string.IsNullOrWhiteSpace(info.FileVersion))
        {
            return info.FileVersion.Trim();
        }

        return info.FileMajorPart == 0 && info.FileMinorPart == 0
            ? null
            : $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}";
    }
}
