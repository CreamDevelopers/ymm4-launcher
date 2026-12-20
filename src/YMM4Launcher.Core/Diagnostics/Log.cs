using System.Text;

namespace YMM4Launcher.Core.Diagnostics;

public enum LogLevel
{
    Debug,
    Info,
    Warning,
    Error,
}

public static class Log
{
    private static readonly Lock SyncRoot = new();
    private const long MaxLogBytes = 2 * 1024 * 1024;

    public static string? LogFilePath { get; private set; }

    // コンソールアプリ（IndexBuilder）が標準出力にも出すために使う
    public static Action<LogLevel, string>? Sink { get; set; }

    public static void Initialize(string logDirectory)
    {
        Directory.CreateDirectory(logDirectory);
        LogFilePath = Path.Combine(logDirectory, "launcher.log");
        RotateIfLarge(LogFilePath);
    }

    public static void Debug(string message) => Write(LogLevel.Debug, message, null);

    public static void Info(string message) => Write(LogLevel.Info, message, null);

    public static void Warning(string message, Exception? exception = null) => Write(LogLevel.Warning, message, exception);

    public static void Error(string message, Exception? exception = null) => Write(LogLevel.Error, message, exception);

    private static void Write(LogLevel level, string message, Exception? exception)
    {
        var line = new StringBuilder()
            .Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"))
            .Append(" [").Append(level.ToString().ToUpperInvariant()).Append("] ")
            .Append(message);
        if (exception is not null)
        {
            line.AppendLine().Append(exception);
        }

        System.Diagnostics.Debug.WriteLine(line.ToString());
        Sink?.Invoke(level, exception is null ? message : $"{message}: {exception.Message}");
        var path = LogFilePath;
        if (path is null)
        {
            return;
        }

        lock (SyncRoot)
        {
            try
            {
                File.AppendAllText(path, line.AppendLine().ToString(), Encoding.UTF8);
            }
            catch (IOException ioException)
            {
                // ログの書き込み失敗で本来の処理を止めないため、デバッグ出力だけに残す
                System.Diagnostics.Debug.WriteLine($"ログを書き込めませんでした: {ioException.Message}");
            }
            catch (UnauthorizedAccessException accessException)
            {
                System.Diagnostics.Debug.WriteLine($"ログを書き込めませんでした: {accessException.Message}");
            }
        }
    }

    private static void RotateIfLarge(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Exists && info.Length > MaxLogBytes)
            {
                File.Move(path, path + ".old", overwrite: true);
            }
        }
        catch (IOException exception)
        {
            System.Diagnostics.Debug.WriteLine($"ログを切り替えられませんでした: {exception.Message}");
        }
    }
}
