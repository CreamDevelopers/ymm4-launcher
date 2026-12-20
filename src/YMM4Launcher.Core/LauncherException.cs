namespace YMM4Launcher.Core;

// 画面にそのまま出せる日本語のメッセージを持つ例外。想定内の失敗はこれに包んで投げる
public class LauncherException : Exception
{
    public LauncherException(string message)
        : base(message)
    {
    }

    public LauncherException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}
