using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class ShellFileIconCacheTests
{
    [Theory]
    [InlineData("C:")]
    [InlineData("C:\\")]
    [InlineData("c:/")]
    [InlineData("D:")]
    [InlineData("D:\\")]
    public void TryGetDriveRootPath_AcceptsBareDriveRoots(string path)
    {
        Assert.True(ShellFileIconCache.TryGetDriveRootPath(path, out var root));
        Assert.Equal(char.ToUpperInvariant(path.Trim()[0]) + @":\", root);
    }

    [Theory]
    [InlineData(@"C:\Windows")]
    [InlineData(@"D:\GitHub")]
    [InlineData("")]
    [InlineData("C")]
    public void TryGetDriveRootPath_RejectsNonRoots(string path)
    {
        Assert.False(ShellFileIconCache.TryGetDriveRootPath(path, out _));
    }

    [Fact]
    public void ForTreeFolder_NetworkGroup_UsesNetworkIconNotFolder()
    {
        var folder = ShellFileIconCache.Folder();
        var network = ShellFileIconCache.Network();
        Assert.False(ReferenceEquals(network, folder));
        Assert.Same(
            network,
            ShellFileIconCache.ForTreeFolder(LibraryThisPcPaths.NetworkGroupTag));
    }

    [Fact]
    public void ForTreeFolder_UncHostRoot_UsesNetworkHostIconNotFolder()
    {
        var folder = ShellFileIconCache.Folder();
        var host = ShellFileIconCache.NetworkHost();
        Assert.False(ReferenceEquals(host, folder));
        Assert.Same(
            host,
            ShellFileIconCache.ForTreeFolder(@"\\fileserver"));
    }

    [Fact]
    public void ForTreeFolder_UncShareLibraryRoot_UsesNetworkHostIcon()
    {
        var host = ShellFileIconCache.NetworkHost();
        Assert.Same(
            host,
            ShellFileIconCache.ForTreeFolder(@"\\fileserver\Audio Library", missing: false, expanded: false, isLibraryRoot: true));
        Assert.Same(
            host,
            ShellFileIconCache.ForTreeFolder(@"\\fileserver\Audio Library", missing: false, expanded: true, isLibraryRoot: true));
        Assert.Same(
            host,
            ShellFileIconCache.ForTreeFolder(@"\\fileserver\Audio Library", missing: true, expanded: false, isLibraryRoot: true));
    }

    [Fact]
    public void Computer_IsNotGenericFolderIcon()
    {
        var folder = ShellFileIconCache.Folder();
        var computer = ShellFileIconCache.Computer();
        Assert.False(ReferenceEquals(computer, folder));
        Assert.Same(computer, ShellFileIconCache.Computer());
    }

    [Fact]
    public void ForTreeFolder_DriveRoots_AreNotGenericFolderIcon()
    {
        var folder = ShellFileIconCache.Folder();
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed)
            {
                continue;
            }

            Assert.True(LibraryThisPcPaths.TryGetRootPath(drive, out var tag));
            Assert.EndsWith(@"\", tag);
            var icon = ShellFileIconCache.ForTreeFolder(tag);
            Assert.False(
                ReferenceEquals(icon, folder),
                $"Drive {tag} resolved to the generic folder icon.");

            // 従来の末尾なし Tag でもアイコンが壊れないこと。
            var trimmed = PathUtil.TrimDirectorySeparators(tag);
            Assert.False(
                ReferenceEquals(ShellFileIconCache.ForTreeFolder(trimmed), folder),
                $"Drive {trimmed} resolved to the generic folder icon.");
        }
    }

    [Fact]
    public void ToMonochromePixels_KeepsAlphaAndMapsLuminanceToFore()
    {
        var fore = Color.FromRgb(0xEB, 0xEB, 0xEB);
        var pixels = new byte[]
        {
            0xFF, 0xFF, 0xFF, 0xFF, // bright → near fore
            0x00, 0x00, 0x00, 0x00, // transparent
            0x00, 0x00, 0x00, 0xFF, // dark → lifted gray, not black
            0x10, 0x80, 0xF0, 0xFF, // colored → grayscale tone of fore
        };
        ShellFileIconCache.ToMonochromePixels(pixels, fore);
        Assert.Equal(0, pixels[4]);
        Assert.Equal(0, pixels[7]);

        Assert.Equal(pixels[0], pixels[1]);
        Assert.Equal(pixels[1], pixels[2]);
        Assert.True(pixels[0] >= 0xE0);
        Assert.Equal(0xFF, pixels[3]);

        Assert.Equal(pixels[8], pixels[9]);
        Assert.Equal(pixels[9], pixels[10]);
        Assert.InRange(pixels[8], 90, 120);
        Assert.Equal(0xFF, pixels[11]);

        Assert.Equal(pixels[12], pixels[13]);
        Assert.Equal(pixels[13], pixels[14]);
        Assert.True(pixels[12] > pixels[8]);
        Assert.True(pixels[12] < pixels[0]);
        Assert.Equal(0xFF, pixels[15]);
    }

    [Fact]
    public void Folder_IsMonochromePrimaryForeTones()
    {
        var icon = Assert.IsAssignableFrom<BitmapSource>(ShellFileIconCache.Folder());
        AssertMonochromeIcon(icon);
    }

    [Fact]
    public void Folder_OpenAndClosed_AreDistinctMonochromeIcons()
    {
        var closed = Assert.IsAssignableFrom<BitmapSource>(ShellFileIconCache.Folder(open: false));
        var open = Assert.IsAssignableFrom<BitmapSource>(ShellFileIconCache.Folder(open: true));
        Assert.False(ReferenceEquals(closed, open));
        Assert.Same(closed, ShellFileIconCache.Folder());
        AssertMonochromeIcon(closed);
        AssertMonochromeIcon(open);
    }

    [Fact]
    public void ForTreeFolder_ExpandedUsesOpenFolderIcon()
    {
        var closed = ShellFileIconCache.Folder(open: false);
        var open = ShellFileIconCache.Folder(open: true);
        Assert.Same(closed, ShellFileIconCache.ForTreeFolder(@"C:\Some\Nested\Folder", missing: false, expanded: false));
        Assert.Same(open, ShellFileIconCache.ForTreeFolder(@"C:\Some\Nested\Folder", missing: false, expanded: true));
        Assert.Same(closed, ShellFileIconCache.ForTreeFolder(@"C:\Missing\Path", missing: true, expanded: true));
    }

    [Fact]
    public void ForTreeFolder_GoogleDriveSubfolder_UsesGoogleDriveIconOnlyForLibraryRoot()
    {
        var closed = ShellFileIconCache.Folder(open: false);
        var open = ShellFileIconCache.Folder(open: true);

        // 環境に Google Drive 仮想ドライブがあれば実ドライブ配下で検証する。
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed
                || !LibraryThisPcPaths.CanReadVolumeLabel(drive)
                || !GoogleDrivePaths.IsGoogleDriveVolumeLabel(drive.VolumeLabel)
                || !LibraryThisPcPaths.TryGetRootPath(drive, out var driveRoot))
            {
                continue;
            }

            var driveIcon = ShellFileIconCache.ForTreeFolder(driveRoot);
            var subPath = Path.Combine(driveRoot, "My Drive", "Master");
            var rootCollapsed = ShellFileIconCache.ForTreeFolder(subPath, missing: false, expanded: false, isLibraryRoot: true);
            var rootExpanded = ShellFileIconCache.ForTreeFolder(subPath, missing: false, expanded: true, isLibraryRoot: true);
            var childCollapsed = ShellFileIconCache.ForTreeFolder(subPath, missing: false, expanded: false, isLibraryRoot: false);
            var childExpanded = ShellFileIconCache.ForTreeFolder(subPath, missing: false, expanded: true, isLibraryRoot: false);

            Assert.Same(driveIcon, rootCollapsed);
            Assert.Same(driveIcon, rootExpanded);
            Assert.False(ReferenceEquals(rootCollapsed, closed));
            Assert.Same(closed, childCollapsed);
            Assert.Same(open, childExpanded);
            AssertMonochromeIcon(Assert.IsAssignableFrom<BitmapSource>(rootCollapsed));
            return;
        }
    }

    [Fact]
    public void ForTreeFolder_GoogleDriveMirrorDesktopIni_UsesGoogleDriveIconForLibraryRootWhenExeInstalled()
    {
        if (string.IsNullOrEmpty(GoogleDrivePaths.FindInstalledGoogleDriveExe()))
        {
            return;
        }

        var tempRoot = Path.Combine(Path.GetTempPath(), "mga-gdrive-icon-test-" + Guid.NewGuid().ToString("N"));
        var mirrorRoot = Path.Combine(tempRoot, "My Drive");
        var subDir = Path.Combine(mirrorRoot, "Master");
        try
        {
            Directory.CreateDirectory(subDir);
            File.WriteAllText(
                Path.Combine(mirrorRoot, "desktop.ini"),
                "[.ShellClassInfo]\r\nIconResource=C:\\Program Files\\Google\\Drive File Stream\\135.0.1.0\\GoogleDriveFS.exe,50\r\n");

            var closed = ShellFileIconCache.Folder(open: false);
            var open = ShellFileIconCache.Folder(open: true);
            var rootIcon = ShellFileIconCache.ForTreeFolder(subDir, missing: false, expanded: false, isLibraryRoot: true);
            var rootExpandedIcon = ShellFileIconCache.ForTreeFolder(subDir, missing: false, expanded: true, isLibraryRoot: true);
            var childIcon = ShellFileIconCache.ForTreeFolder(subDir, missing: false, expanded: false, isLibraryRoot: false);
            var childExpandedIcon = ShellFileIconCache.ForTreeFolder(subDir, missing: false, expanded: true, isLibraryRoot: false);

            Assert.False(ReferenceEquals(rootIcon, closed));
            Assert.Same(rootIcon, rootExpandedIcon);
            Assert.Same(closed, childIcon);
            Assert.Same(open, childExpandedIcon);
            AssertMonochromeIcon(Assert.IsAssignableFrom<BitmapSource>(rootIcon));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void DriveRoot_IsMonochromePrimaryForeTones()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed
                || !LibraryThisPcPaths.TryGetRootPath(drive, out var tag))
            {
                continue;
            }

            var icon = Assert.IsAssignableFrom<BitmapSource>(
                ShellFileIconCache.ForTreeFolder(tag));
            AssertMonochromeIcon(icon);
            return;
        }
    }

    [Fact]
    public void Get_Directory_UsesMonochromeClosedFolder()
    {
        var tree = ShellFileIconCache.Folder(open: false);
        var playlist = ShellFileIconCache.Get(@"C:\Music", isDirectory: true);
        Assert.Same(tree, playlist);
        Assert.Same(playlist, ShellFileIconCache.Get(@"D:\Other", isDirectory: true));
        AssertMonochromeIcon(Assert.IsAssignableFrom<BitmapSource>(playlist));
    }

    [Fact]
    public void Get_FileExtension_KeepsOsColorsWhenPresent()
    {
        var icon = Assert.IsAssignableFrom<BitmapSource>(
            ShellFileIconCache.Get(@"track.mp3", isDirectory: false));
        Assert.Same(icon, ShellFileIconCache.Get(@"other.MP3", isDirectory: false));
        // トラック等はカラーキャッシュ。ツリー用 Folder とは別。
        Assert.False(ReferenceEquals(icon, ShellFileIconCache.Folder()));
    }

    private static void AssertMonochromeIcon(BitmapSource icon)
    {
        var converted = icon.Format == PixelFormats.Bgra32
            ? icon
            : new FormatConvertedBitmap(icon, PixelFormats.Bgra32, null, 0);
        var stride = converted.PixelWidth * 4;
        var pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);
        var sawOpaque = false;
        var distinct = new HashSet<int>();
        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            var a = pixels[i + 3];
            if (a < 8)
            {
                continue;
            }

            sawOpaque = true;
            // 彩度なし（R=G=B）。単色濃淡。
            Assert.Equal(pixels[i], pixels[i + 1]);
            Assert.Equal(pixels[i + 1], pixels[i + 2]);
            Assert.True(pixels[i] <= 0xEB);
            distinct.Add(pixels[i]);
        }

        Assert.True(sawOpaque, "Icon had no visible pixels after monochrome conversion.");
        Assert.True(distinct.Count >= 1);
    }
}
