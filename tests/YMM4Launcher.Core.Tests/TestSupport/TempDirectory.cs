using YMM4Launcher.Core.Instances;

namespace YMM4Launcher.Core.Tests.TestSupport;

public sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ymm4launcher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public string CreateYmm4(string relative, bool withVersion = false)
    {
        var folder = Combine(relative);
        Directory.CreateDirectory(System.IO.Path.Combine(folder, "user", "plugin"));
        var exe = Ymm4Folder.GetExecutablePath(folder);
        if (withVersion && Environment.ProcessPath is { } host && host.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(host, exe);
        }
        else
        {
            File.WriteAllBytes(exe, []);
        }

        return folder;
    }

    public string WriteFile(string relative, string content)
    {
        var path = Combine(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                foreach (var file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(Path, recursive: true);
            }
        }
        catch (IOException)
        {
            // テスト後の掃除に失敗してもテスト結果には影響させない
        }
    }
}
