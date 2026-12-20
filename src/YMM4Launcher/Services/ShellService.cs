using System.Diagnostics;
using YMM4Launcher.Core;
using YMM4Launcher.Core.Diagnostics;

namespace YMM4Launcher.Services;

public static class ShellService
{
    public static void OpenFolder(string folder)
    {
        if (!Directory.Exists(folder))
        {
            throw new LauncherException($"フォルダが見つかりません: {folder}");
        }

        var startInfo = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        startInfo.ArgumentList.Add(folder);
        using var process = Process.Start(startInfo);
    }

    public static void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new LauncherException($"開けないURLです: {url}");
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            Log.Error($"URLを開けませんでした: {uri}", exception);
            throw new LauncherException($"ブラウザでURLを開けませんでした: {uri}", exception);
        }
    }
}
