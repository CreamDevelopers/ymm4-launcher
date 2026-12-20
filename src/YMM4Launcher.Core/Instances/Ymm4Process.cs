using System.Diagnostics;
using YMM4Launcher.Core.Diagnostics;

namespace YMM4Launcher.Core.Instances;

public interface IProcessInspector
{
    IReadOnlyList<string> GetRunningExecutablePaths(string processName);
}

public sealed class SystemProcessInspector : IProcessInspector
{
    public IReadOnlyList<string> GetRunningExecutablePaths(string processName)
    {
        var paths = new List<string>();
        foreach (var process in Process.GetProcessesByName(processName))
        {
            using (process)
            {
                try
                {
                    var path = process.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(path))
                    {
                        paths.Add(path);
                    }
                }
                catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    // 管理者で動いているプロセスなどはパスを読めない。起動中と判定できないことをログに残す
                    Log.Warning($"プロセスのパスを読めませんでした: {processName} ({process.Id})", exception);
                }
            }
        }

        return paths;
    }
}

public sealed class Ymm4ProcessService
{
    private readonly IProcessInspector inspector;

    public Ymm4ProcessService(IProcessInspector? inspector = null)
    {
        this.inspector = inspector ?? new SystemProcessInspector();
    }

    public bool IsRunning(string instanceFolder)
    {
        var expected = Path.GetFullPath(Ymm4Folder.GetExecutablePath(instanceFolder));
        var processName = Path.GetFileNameWithoutExtension(Ymm4Folder.ExecutableName);
        return inspector.GetRunningExecutablePaths(processName)
            .Any(path => string.Equals(Path.GetFullPath(path), expected, StringComparison.OrdinalIgnoreCase));
    }

    public void EnsureNotRunning(string instanceFolder)
    {
        if (IsRunning(instanceFolder))
        {
            throw new Ymm4RunningException(instanceFolder);
        }
    }

    public static void Start(string instanceFolder)
    {
        var exe = Ymm4Folder.GetExecutablePath(instanceFolder);
        if (!File.Exists(exe))
        {
            throw new LauncherException($"{Ymm4Folder.ExecutableName} が見つかりません: {instanceFolder}");
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = instanceFolder,
                UseShellExecute = true,
            });
            Log.Info($"YMM4を起動しました: {exe}");
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            throw new LauncherException($"YMM4を起動できませんでした: {exception.Message}", exception);
        }
    }
}

public sealed class Ymm4RunningException : LauncherException
{
    public Ymm4RunningException(string instanceFolder)
        : base($"YMM4が起動中のため実行できません。YMM4を終了してからやり直してください: {instanceFolder}")
    {
        InstanceFolder = instanceFolder;
    }

    public string InstanceFolder { get; }
}
