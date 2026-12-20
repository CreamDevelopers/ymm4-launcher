using System.Reflection;

namespace YMM4Launcher.Core;

public static class AppInfo
{
    public const string Name = "YMM4 Launcher";
    public const string RepositoryUrl = "https://github.com/CreamDevelopers/ymm4-launcher";
    public const string UnofficialNotice = "このアプリはYMM4（ゆっくりMovieMaker4）の非公式ツールです。YMM4の作者とは関係ありません。";
    public const string DefaultIndexUrl = "https://creamdevelopers.github.io/ymm4-launcher/index.json";
    public const string Ymm4DownloadPageUrl = "https://manjubox.net/ymm4/";

    // -beta.1 のような後ろの部分も更新の比較に使うため、InformationalVersion から取る。ビルド時に付く +コミット は外す
    public static string Version { get; } = ReadVersion();

    private static string ReadVersion()
    {
        var informational = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            return informational.Split('+', 2)[0];
        }

        return typeof(AppInfo).Assembly.GetName().Version is { } version
            ? $"{version.Major}.{version.Minor}.{version.Build}"
            : "0.0.0";
    }
}
