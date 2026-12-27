using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

/// <summary>
/// エクスプローラーと同じ小アイコンを OS から取得してキャッシュする。
/// このPC／ライブラリツリー向けはツールバーに合わせて単色（白系）へ変換する。
/// プレイリスト（<see cref="Get"/>）はファイルを OS 色のまま、フォルダだけ単色にする。
/// </summary>
internal static class ShellFileIconCache
{
    public const double Width = 16;
    public const double Height = 16;
    public const double Gap = 6;

    public static double SlotWidth => Width + Gap;

    /// <summary>PrimaryFore（#EBEBEB）相当。ツールバー線画と同系の単色。</summary>
    private static readonly Color MonoFore = Color.FromRgb(0xEB, 0xEB, 0xEB);

    private const uint ShgfiIcon = 0x00000100;
    private const uint ShgfiSmallIcon = 0x00000001;
    private const uint ShgfiUseFileAttributes = 0x00000010;
    private const uint ShgfiIconLocation = 0x00001000;
    private const uint FileAttributeDirectory = 0x00000010;
    private const uint FileAttributeNormal = 0x00000080;

    private const uint ShgsiIcon = 0x00000100;
    private const uint ShgsiSmallIcon = 0x00000001;

    // SHSTOCKICONID（shellapi.h）。
    private const int SiidFolder = 3;
    private const int SiidFolderOpen = 4;
    private const int SiidWorld = 13;
    private const int SiidServer = 15;
    private const int SiidDriveNet = 9;
    private const int SiidMyNetwork = 17;
    private const int SiidDesktopPc = 47;

    private const uint ShgfiOpenIcon = 0x00000002;

    /// <summary>エクスプローラー「このPC」相当の CLSID。</summary>
    private const string MyComputerClsid = @"::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";

    private static readonly ConcurrentDictionary<string, ImageSource> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, bool> ReadyDriveIsGoogleDriveCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly ImageSource Fallback = CreateFallback();

    /// <summary>
    /// プレイリスト用。フォルダはツリーと同じモノクロ閉じフォルダ、それ以外は OS 色のまま。
    /// </summary>
    public static ImageSource Get(string? path, bool isDirectory)
    {
        if (isDirectory)
        {
            // プレイリスト内のフォルダ／グループ行だけ単色。トラック等はカラー。
            return Folder(open: false);
        }

        var ext = string.IsNullOrWhiteSpace(path) ? string.Empty : Path.GetExtension(path);
        if (string.IsNullOrEmpty(ext))
        {
            return Cache.GetOrAdd(
                "color:file",
                static _ => ExtractByAttributes("file", FileAttributeNormal, monochrome: false));
        }

        var key = "color:" + ext.ToLowerInvariant();
        return Cache.GetOrAdd(
            key,
            static e => ExtractByAttributes("x" + e["color:".Length..], FileAttributeNormal, monochrome: false));
    }

    /// <summary>
    /// ツリー用。ドライブルート／UNC／特殊フォルダ／ネットワーク見出しは実体アイコン、
    /// ライブラリツリーのルートが UNC 共有ルートならネットワークコンピューターアイコン、
    /// Google Drive 由来なら Google Drive アイコン、
    /// それ以外のフォルダは展開状態に応じた開閉フォルダ（モノクロ）。欠損は閉じたフォルダ
    /// （UNC 共有ルート／Google Drive 由来ルートは取得できれば各アイコンを維持）。
    /// </summary>
    public static ImageSource ForTreeFolder(
        string? path,
        bool missing = false,
        bool expanded = false,
        bool isLibraryRoot = false)
    {
        if (LibraryThisPcPaths.IsGroupTag(path))
        {
            return Network();
        }

        if (LibraryThisPcPaths.IsUncHostRoot(path))
        {
            return NetworkHost();
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return Folder(open: false);
        }

        if (missing)
        {
            if (isLibraryRoot && LibraryThisPcPaths.IsUncShareRoot(path))
            {
                return NetworkHost();
            }

            if (isLibraryRoot && TryResolveGoogleDriveIcon(path, missing: true, out var missingGoogleDriveIcon))
            {
                return missingGoogleDriveIcon;
            }

            return Folder(open: false);
        }

        // 「C:」「D:」は GetFullPath するとそのドライブのカレントへ化ける（D: → D:\proj 等）。
        // 末尾区切りを落としたドライブルートは、フルパス化の前にここで拾う。
        if (TryGetDriveRootPath(path, out var driveRoot))
        {
            return DriveIcon(driveRoot);
        }

        if (!PathUtil.TryGetFullPathTrimmedSeparators(path, out var full))
        {
            return Folder(open: expanded);
        }

        // GetFullPath("C:\") → 末尾除去で "C:" になる経路。
        if (TryGetDriveRootPath(full, out driveRoot))
        {
            return DriveIcon(driveRoot);
        }

        if (isLibraryRoot && LibraryThisPcPaths.IsUncShareRoot(full))
        {
            return NetworkHost();
        }

        if (isLibraryRoot && TryResolveGoogleDriveIcon(full, missing: false, out var googleDriveIcon))
        {
            return googleDriveIcon;
        }

        if (LibraryThisPcPaths.IsUncShareRoot(full) || IsKnownSpecialFolder(full))
        {
            return PathIcon(full);
        }

        return Folder(open: expanded);
    }

    private static bool TryResolveGoogleDriveIcon(string path, bool missing, out ImageSource icon)
    {
        icon = Fallback;
        if (!PathUtil.TryNormalizePrefixTrimmed(path, out var normalized)
            || normalized.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        var pathRoot = Path.GetPathRoot(normalized);
        if (!missing
            && TryGetDriveRootPath(pathRoot, out var driveRoot)
            && IsGoogleDriveDrive(driveRoot))
        {
            icon = DriveIcon(driveRoot);
            return true;
        }

        var configuredRoots = GoogleDrivePaths.ReadConfiguredRootsFromRegistry();
        if (GoogleDrivePaths.TryMatchRoot(normalized, configuredRoots, out var matchedRoot))
        {
            if (!missing
                && TryGetDriveRootPath(matchedRoot, out var matchedDriveRoot)
                && Directory.Exists(matchedDriveRoot))
            {
                icon = DriveIcon(matchedDriveRoot);
                return true;
            }

            if (!missing
                && Directory.Exists(matchedRoot)
                && HasGoogleDriveIconLocation(matchedRoot))
            {
                icon = PathIcon(matchedRoot);
                return true;
            }

            return TryGetGoogleDriveExeIcon(out icon);
        }

        if (!missing && GoogleDrivePaths.TryFindDesktopIniRoot(normalized, out var desktopIniRoot))
        {
            if (HasGoogleDriveIconLocation(desktopIniRoot))
            {
                icon = PathIcon(desktopIniRoot);
                return true;
            }

            return TryGetGoogleDriveExeIcon(out icon);
        }

        return false;
    }

    private static bool IsGoogleDriveDrive(string driveRootWithSeparator)
    {
        if (ReadyDriveIsGoogleDriveCache.TryGetValue(driveRootWithSeparator, out var cached))
        {
            return cached;
        }

        DriveInfo drive;
        try
        {
            drive = new DriveInfo(driveRootWithSeparator);
        }
        catch (ArgumentException)
        {
            return false;
        }

        // ネットワークドライブは切断時の同期問い合わせで固まり得るため対象外とする。
        if (drive.DriveType == DriveType.Network)
        {
            return false;
        }

        // 未準備のドライブは後でマウントされ得るためキャッシュしない。
        if (!LibraryThisPcPaths.IsReady(drive))
        {
            return false;
        }

        var isGoogleDrive = HasGoogleDriveIconLocation(driveRootWithSeparator);
        if (!isGoogleDrive && LibraryThisPcPaths.CanReadVolumeLabel(drive))
        {
            try
            {
                isGoogleDrive = GoogleDrivePaths.IsGoogleDriveVolumeLabel(drive.VolumeLabel);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        ReadyDriveIsGoogleDriveCache[driveRootWithSeparator] = isGoogleDrive;
        return isGoogleDrive;
    }

    private static bool HasGoogleDriveIconLocation(string path)
    {
        var info = new ShFileInfo();
        var result = SHGetFileInfo(
            path,
            0,
            ref info,
            (uint)Marshal.SizeOf<ShFileInfo>(),
            ShgfiIconLocation);
        return result != IntPtr.Zero && GoogleDrivePaths.IsGoogleDriveIconLocation(info.szDisplayName);
    }

    private static ImageSource PathIcon(string path) =>
        Cache.GetOrAdd(
            "path:" + path,
            static key =>
            {
                var real = key["path:".Length..];
                return ExtractFromPath(real, monochrome: true) ?? Folder(open: false);
            });

    private static bool TryGetGoogleDriveExeIcon(out ImageSource icon)
    {
        if (Cache.TryGetValue(":google-drive-exe", out var cached))
        {
            icon = cached;
            return true;
        }

        var exePath = GoogleDrivePaths.FindInstalledGoogleDriveExe();
        if (string.IsNullOrEmpty(exePath))
        {
            icon = Fallback;
            return false;
        }

        var extracted = ExtractFromPath(exePath, monochrome: true);
        if (extracted is null)
        {
            icon = Fallback;
            return false;
        }

        icon = Cache.GetOrAdd(":google-drive-exe", extracted);
        return true;
    }

    private static ImageSource DriveIcon(string rootWithSeparator) =>
        Cache.GetOrAdd(
            "drive:" + rootWithSeparator,
            static key =>
            {
                var root = key["drive:".Length..];
                return ExtractFromPath(root, monochrome: true) ?? Folder();
            });

    /// <summary>
    /// <c>C:</c>／<c>C:\</c> 形式のドライブルートなら、<c>C:\</c>（SHGetFileInfo 向け）を返す。
    /// </summary>
    internal static bool TryGetDriveRootPath(string? path, out string rootWithSeparator)
    {
        rootWithSeparator = string.Empty;
        if (!PathUtil.TryGetBareDriveRoot(path, out var letter))
        {
            return false;
        }

        rootWithSeparator = letter + @":\";
        return true;
    }

    /// <summary>
    /// ツリー用の汎用フォルダ。閉じた／開いたアイコンを OS から取得しモノクロ化する。
    /// </summary>
    public static ImageSource Folder(bool open = false) =>
        open ? OpenFolder() : ClosedFolder();

    private static ImageSource ClosedFolder() =>
        Cache.GetOrAdd(
            ":folder",
            static _ =>
                ExtractStockIcon(SiidFolder, monochrome: true)
                ?? ExtractByAttributes("folder", FileAttributeDirectory, monochrome: true, openIcon: false));

    private static ImageSource OpenFolder() =>
        Cache.GetOrAdd(
            ":folder-open",
            static _ =>
                ExtractStockIcon(SiidFolderOpen, monochrome: true)
                ?? ExtractByAttributes("folder", FileAttributeDirectory, monochrome: true, openIcon: true));

    /// <summary>
    /// このPCペイン見出し用。ストックのデスクトップ PC を優先し、失敗時はマイコンピュータ CLSID。
    /// </summary>
    public static ImageSource Computer() =>
        Cache.GetOrAdd(
            ":computer-stock",
            static _ =>
                ExtractStockIcon(SiidDesktopPc, monochrome: true)
                ?? ExtractFromPath(MyComputerClsid, monochrome: true)
                ?? Folder());

    /// <summary>
    /// このPCの「ネットワーク」見出し用。CLSID／UNC の SHGetFileInfo は環境によって失敗し
    /// フォルダに落ちるため、ストックアイコン（マイネットワーク）を優先する。
    /// </summary>
    public static ImageSource Network() =>
        Cache.GetOrAdd(
            ":network-stock",
            static _ =>
                ExtractStockIcon(SiidMyNetwork, monochrome: true)
                ?? ExtractStockIcon(SiidWorld, monochrome: true)
                ?? ExtractStockIcon(SiidDriveNet, monochrome: true)
                ?? ExtractFromPath(@"::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", monochrome: true)
                ?? ExtractFromPath(@"\\", monochrome: true)
                ?? Folder());

    /// <summary>
    /// ネットワーク上のコンピューター（<c>\\host</c>）用。
    /// SHGetFileInfo はネットワーク往復で固まり得るため、ストックアイコンを優先する。
    /// </summary>
    public static ImageSource NetworkHost() =>
        Cache.GetOrAdd(
            ":network-host-stock",
            static _ =>
                ExtractStockIcon(SiidServer, monochrome: true)
                ?? Computer());

    private static bool IsKnownSpecialFolder(string full)
    {
        foreach (var folder in new[]
                 {
                     Environment.SpecialFolder.Desktop,
                     Environment.SpecialFolder.MyDocuments,
                     Environment.SpecialFolder.MyMusic,
                     Environment.SpecialFolder.MyPictures,
                     Environment.SpecialFolder.MyVideos,
                     Environment.SpecialFolder.UserProfile,
                 })
        {
            try
            {
                var special = Environment.GetFolderPath(folder);
                if (!string.IsNullOrWhiteSpace(special)
                    && string.Equals(
                        PathUtil.TrimDirectorySeparators(Path.GetFullPath(special)),
                        full,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException)
            {
            }
        }

        return false;
    }

    private static ImageSource? ExtractFromPath(string path, bool monochrome)
    {
        var info = new ShFileInfo();
        var result = SHGetFileInfo(
            path,
            0,
            ref info,
            (uint)Marshal.SizeOf<ShFileInfo>(),
            ShgfiIcon | ShgfiSmallIcon);
        return ToImageSource(result, info.hIcon, monochrome);
    }

    private static ImageSource? ExtractStockIcon(int stockIconId, bool monochrome)
    {
        var info = new ShStockIconInfo
        {
            cbSize = (uint)Marshal.SizeOf<ShStockIconInfo>(),
        };
        var hr = SHGetStockIconInfo(stockIconId, ShgsiIcon | ShgsiSmallIcon, ref info);
        if (hr != 0 || info.hIcon == IntPtr.Zero)
        {
            return null;
        }

        return ToImageSource(new IntPtr(1), info.hIcon, monochrome);
    }

    private static ImageSource ExtractByAttributes(
        string probeName,
        uint attributes,
        bool monochrome,
        bool openIcon = false)
    {
        var info = new ShFileInfo();
        var flags = ShgfiIcon | ShgfiSmallIcon | ShgfiUseFileAttributes;
        if (openIcon)
        {
            flags |= ShgfiOpenIcon;
        }

        var result = SHGetFileInfo(
            probeName,
            attributes,
            ref info,
            (uint)Marshal.SizeOf<ShFileInfo>(),
            flags);
        return ToImageSource(result, info.hIcon, monochrome) ?? Fallback;
    }

    private static ImageSource? ToImageSource(IntPtr result, IntPtr hIcon, bool monochrome)
    {
        if (result == IntPtr.Zero || hIcon == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            if (monochrome)
            {
                return ToMonochrome(source);
            }

            if (source.CanFreeze)
            {
                source.Freeze();
            }

            return source;
        }
        catch (ArgumentException)
        {
            return null;
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    /// <summary>
    /// OS 取得ビットマップを単色化する。アルファは維持し、輝度で PrimaryFore の濃淡を付けて
    /// シルエット潰しを避ける（ドライブ窓・サードパーティの模様が残る）。
    /// </summary>
    internal static ImageSource ToMonochrome(BitmapSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var converted = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var width = converted.PixelWidth;
        var height = converted.PixelHeight;
        if (width <= 0 || height <= 0)
        {
            return CreateFallback();
        }

        var stride = width * 4;
        var pixels = new byte[stride * height];
        converted.CopyPixels(pixels, stride, 0);
        ToMonochromePixels(pixels, MonoFore);
        var mono = BitmapSource.Create(
            width,
            height,
            converted.DpiX,
            converted.DpiY,
            PixelFormats.Bgra32,
            null,
            pixels,
            stride);
        mono.Freeze();
        return mono;
    }

    /// <summary>
    /// BGRA を単色濃淡へ。RGB 輝度を PrimaryFore に乗算し、暗い部分も下限で潰さない。
    /// </summary>
    internal static void ToMonochromePixels(byte[] pixels, Color fore)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        // ダーク UI でドライブの影部分が消えない下限（約 38%）。
        const int minMapped = 98;
        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            var b = pixels[i];
            var g = pixels[i + 1];
            var r = pixels[i + 2];
            var a = pixels[i + 3];
            if (a == 0)
            {
                pixels[i] = 0;
                pixels[i + 1] = 0;
                pixels[i + 2] = 0;
                continue;
            }

            // プレマルチプライっぽい画素は straight に戻してから輝度を取る。
            int sr = r;
            int sg = g;
            int sb = b;
            if (a < 255 && r <= a && g <= a && b <= a)
            {
                sr = (r * 255 + a / 2) / a;
                sg = (g * 255 + a / 2) / a;
                sb = (b * 255 + a / 2) / a;
            }

            var lum = (sr * 30 + sg * 59 + sb * 11) / 100;
            var mapped = minMapped + lum * (255 - minMapped) / 255;
            pixels[i] = (byte)(fore.B * mapped / 255);
            pixels[i + 1] = (byte)(fore.G * mapped / 255);
            pixels[i + 2] = (byte)(fore.R * mapped / 255);
            pixels[i + 3] = a;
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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShStockIconInfo
    {
        public uint cbSize;
        public IntPtr hIcon;
        public int iSysImageIndex;
        public int iIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szPath;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref ShFileInfo psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("shell32.dll", SetLastError = false)]
    private static extern int SHGetStockIconInfo(
        int siid,
        uint uFlags,
        ref ShStockIconInfo psii);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
