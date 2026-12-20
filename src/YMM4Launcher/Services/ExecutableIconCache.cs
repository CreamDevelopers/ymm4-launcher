using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using YMM4Launcher.Core.Diagnostics;

namespace YMM4Launcher.Services;

// YMM4はバージョンや改造版でアイコンが違うことがあるため、各フォルダの実行ファイルから取り出す。
// シェルのサムネイルAPIは大きな実行ファイルで失敗することがあったため、アイコンのリソースを直接読む
public static partial class ExecutableIconCache
{
    private const int IconSize = 32;

    private static readonly Dictionary<string, Task<ImageSource?>> Cache = new(StringComparer.OrdinalIgnoreCase);

    // WriteableBitmap はUIスレッドで作る必要があるため、UIスレッドから呼ぶ
    public static Task<ImageSource?> GetAsync(string executablePath)
    {
        if (!Cache.TryGetValue(executablePath, out var task))
        {
            task = LoadAsync(executablePath);
            Cache[executablePath] = task;
        }

        return task;
    }

    private static async Task<ImageSource?> LoadAsync(string executablePath)
    {
        if (!File.Exists(executablePath))
        {
            return null;
        }

        var pixels = await Task.Run(() => ReadIconPixels(executablePath));
        if (pixels is null)
        {
            return null;
        }

        var bitmap = new WriteableBitmap(IconSize, IconSize);
        using (var stream = bitmap.PixelBuffer.AsStream())
        {
            await stream.WriteAsync(pixels);
        }

        bitmap.Invalidate();
        return bitmap;
    }

    private static byte[]? ReadIconPixels(string executablePath)
    {
        var hr = SHDefExtractIcon(executablePath, 0, 0, out var large, out var small, IconSize | (16 << 16));
        if (small != IntPtr.Zero)
        {
            DestroyIcon(small);
        }

        if (hr != 0 || large == IntPtr.Zero)
        {
            Log.Debug($"アイコンが見つかりません: {executablePath}（0x{hr:X8}）");
            return null;
        }

        try
        {
            if (!GetIconInfo(large, out var info))
            {
                return null;
            }

            try
            {
                return ReadBitmap(info.ColorBitmap);
            }
            finally
            {
                DeleteObject(info.ColorBitmap);
                DeleteObject(info.MaskBitmap);
            }
        }
        finally
        {
            DestroyIcon(large);
        }
    }

    private static byte[]? ReadBitmap(IntPtr bitmapHandle)
    {
        if (bitmapHandle == IntPtr.Zero)
        {
            return null;
        }

        var header = new BitmapInfoHeader
        {
            Size = Marshal.SizeOf<BitmapInfoHeader>(),
            Width = IconSize,
            Height = -IconSize,
            Planes = 1,
            BitCount = 32,
        };
        var pixels = new byte[IconSize * IconSize * 4];
        var dc = GetDC(IntPtr.Zero);
        try
        {
            if (GetDIBits(dc, bitmapHandle, 0, IconSize, pixels, ref header, 0) == 0)
            {
                return null;
            }
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, dc);
        }

        // 古い形式のアイコンは透明度を持たないため、全部が0なら不透明として扱う
        var hasAlpha = false;
        for (var index = 3; index < pixels.Length; index += 4)
        {
            if (pixels[index] != 0)
            {
                hasAlpha = true;
                break;
            }
        }

        // WriteableBitmap は乗算済みアルファのBGRAを受け取る
        for (var index = 0; index < pixels.Length; index += 4)
        {
            var alpha = hasAlpha ? pixels[index + 3] : (byte)255;
            pixels[index] = (byte)(pixels[index] * alpha / 255);
            pixels[index + 1] = (byte)(pixels[index + 1] * alpha / 255);
            pixels[index + 2] = (byte)(pixels[index + 2] * alpha / 255);
            pixels[index + 3] = alpha;
        }

        return pixels;
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHDefExtractIconW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHDefExtractIcon(string iconFile, int index, uint flags, out IntPtr largeIcon, out IntPtr smallIcon, int iconSize);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(IntPtr icon);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetIconInfo(IntPtr icon, out IconInfo info);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(IntPtr handle);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetDC(IntPtr window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(IntPtr window, IntPtr dc);

    [LibraryImport("gdi32.dll")]
    private static partial int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, [Out] byte[] bits, ref BitmapInfoHeader info, uint usage);

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public int HotspotX;
        public int HotspotY;
        public IntPtr MaskBitmap;
        public IntPtr ColorBitmap;
    }

    // GetDIBits には BITMAPINFO を渡すが、32ビットでは色テーブルを使わないためヘッダーだけでよい
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }
}
