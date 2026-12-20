using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using YMM4Launcher.Core;
using YMM4Launcher.Core.Diagnostics;

namespace YMM4Launcher.Services;

// GitHubのトークンを設定ファイルに書かず、Windowsの資格情報マネージャーに保存する
public static partial class CredentialStore
{
    private const string GitHubTokenTarget = "YMM4Launcher:GitHubToken";
    private const int CredTypeGeneric = 1;
    private const int CredPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;
    private const int MaxTokenLength = 512;

    public static string? ReadGitHubToken()
    {
        if (!CredRead(GitHubTokenTarget, CredTypeGeneric, 0, out var pointer))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error != ErrorNotFound)
            {
                Log.Warning($"資格情報マネージャーからトークンを読めませんでした（エラー {error}）。");
            }

            return null;
        }

        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(pointer);
            if (credential.CredentialBlobSize == 0 || credential.CredentialBlob == IntPtr.Zero)
            {
                return null;
            }

            var bytes = new byte[credential.CredentialBlobSize];
            Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
            var token = Encoding.Unicode.GetString(bytes);
            return string.IsNullOrWhiteSpace(token) ? null : token;
        }
        finally
        {
            CredFree(pointer);
        }
    }

    public static bool HasGitHubToken() => ReadGitHubToken() is not null;

    public static void SaveGitHubToken(string token)
    {
        var value = token.Trim();
        if (value.Length == 0 || value.Length > MaxTokenLength || value.Any(char.IsWhiteSpace))
        {
            throw new LauncherException("トークンの形式が正しくありません。GitHubで発行したトークンをそのまま貼り付けてください。");
        }

        var bytes = Encoding.Unicode.GetBytes(value);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        var target = Marshal.StringToHGlobalUni(GitHubTokenTarget);
        var user = Marshal.StringToHGlobalUni("github");
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new NativeCredential
            {
                Type = CredTypeGeneric,
                TargetName = target,
                CredentialBlobSize = bytes.Length,
                CredentialBlob = blob,
                Persist = CredPersistLocalMachine,
                UserName = user,
            };
            if (!CredWrite(ref credential, 0))
            {
                var error = Marshal.GetLastPInvokeError();
                throw new LauncherException($"資格情報マネージャーにトークンを保存できませんでした: {new Win32Exception(error).Message}");
            }
        }
        finally
        {
            // トークンがメモリに残る時間を短くする
            Marshal.Copy(new byte[bytes.Length], 0, blob, bytes.Length);
            Marshal.FreeHGlobal(blob);
            Marshal.FreeHGlobal(target);
            Marshal.FreeHGlobal(user);
        }

        Log.Info("GitHubのトークンを資格情報マネージャーに保存しました。");
    }

    public static void DeleteGitHubToken()
    {
        if (!CredDelete(GitHubTokenTarget, CredTypeGeneric, 0))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error != ErrorNotFound)
            {
                throw new LauncherException($"資格情報マネージャーからトークンを削除できませんでした: {new Win32Exception(error).Message}");
            }
        }

        Log.Info("GitHubのトークンを削除しました。");
    }

    [LibraryImport("advapi32.dll", EntryPoint = "CredReadW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredRead(string target, int type, int flags, out IntPtr credential);

    [LibraryImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredWrite(ref NativeCredential credential, int flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredDeleteW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredDelete(string target, int type, int flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredFree")]
    private static partial void CredFree(IntPtr buffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeCredential
    {
        public int Flags;
        public int Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public long LastWritten;
        public int CredentialBlobSize;
        public IntPtr CredentialBlob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }
}
