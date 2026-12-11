using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MgaSonicAnvil.UI;

/// <summary>
/// エクスプローラーと同じ小アイコン。拡張子／フォルダ単位でキャッシュする（超軽量プレビュー用）。
/// </summary>
internal static class ShellFileIconCache
{
    public const double Width = 16;
    public const double Height = 16;
    public const double Gap = 6;

    public static double SlotWidth => Width + Gap;

    private const uint ShgfiIcon = 0x00000100;
    private const uint ShgfiSmallIcon = 0x00000001;
    private const uint ShgfiUseFileAttributes = 0x00000010;
    private const uint FileAttributeDirectory = 0x00000010;
    private const uint FileAttributeNormal = 0x00000080;

    private static readonly ConcurrentDictionary<string, ImageSource> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly ImageSource Fallback = CreateFallback();

    /// <summary>フォルダまたは拡張子に応じた小アイコン。失敗時は汎用アイコン。</summary>
    public static ImageSource Get(string? path, bool isDirectory)
    {
        if (isDirectory)
        {
            return Cache.GetOrAdd(":folder", static _ => Extract("folder", FileAttributeDirectory));
        }

        var ext = string.IsNullOrWhiteSpace(path) ? string.Empty : Path.GetExtension(path);
        if (string.IsNullOrEmpty(ext))
        {
            return Cache.GetOrAdd(":file", static _ => Extract("file", FileAttributeNormal));
        }

        var key = ext.ToLowerInvariant();
        return Cache.GetOrAdd(key, static e => Extract("x" + e, FileAttributeNormal));
    }

    private static ImageSource Extract(string probeName, uint attributes)
    {
        var info = new ShFileInfo();
        var result = SHGetFileInfo(
            probeName,
            attributes,
            ref info,
            (uint)Marshal.SizeOf<ShFileInfo>(),
            ShgfiIcon | ShgfiSmallIcon | ShgfiUseFileAttributes);
        if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero)
        {
            return Fallback;
        }

        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                info.hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (ArgumentException)
        {
            return Fallback;
        }
        finally
        {
            DestroyIcon(info.hIcon);
        }
    }

    private static ImageSource CreateFallback()
    {
        // 1x1 透明。バインド失敗時も Image を空けない。
        var bmp = BitmapSource.Create(
            1,
            1,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            new byte[4],
            4);
        bmp.Freeze();
        return bmp;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref ShFileInfo psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
