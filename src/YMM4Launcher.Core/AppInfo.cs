namespace YMM4Launcher.Core;

public static class AppInfo
{
    public const string Name = "YMM4 Launcher";
    public const string RepositoryUrl = "https://github.com/CreamDevelopers/ymm4-launcher";
    public const string UnofficialNotice = "このアプリはYMM4（ゆっくりMovieMaker4）の非公式ツールです。YMM4の作者とは関係ありません。";
    public const string DefaultIndexUrl = "https://creamdevelopers.github.io/ymm4-launcher/index.json";
    public const string Ymm4DownloadPageUrl = "https://manjubox.net/ymm4/";

    public static string Version =>
        typeof(AppInfo).Assembly.GetName().Version is { } version
            ? $"{version.Major}.{version.Minor}.{version.Build}"
            : "0.0.0";
}
