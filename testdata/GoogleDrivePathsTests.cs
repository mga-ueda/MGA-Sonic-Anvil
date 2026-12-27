using System.IO;
using MgaSonicAnvil.Domain;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class GoogleDrivePathsTests
{
    [Theory]
    [InlineData("Google Drive")]
    [InlineData("google drive")]
    [InlineData("  Google Drive  ")]
    [InlineData("Google ドライブ")]
    public void IsGoogleDriveVolumeLabel_AcceptsKnownLabels(string label)
    {
        Assert.True(GoogleDrivePaths.IsGoogleDriveVolumeLabel(label));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("OS")]
    [InlineData("Data")]
    [InlineData("Google")]
    [InlineData("OneDrive")]
    public void IsGoogleDriveVolumeLabel_RejectsOtherLabels(string? label)
    {
        Assert.False(GoogleDrivePaths.IsGoogleDriveVolumeLabel(label));
    }

    [Theory]
    [InlineData(@"C:\Program Files\Google\Drive File Stream\135.0.1.0\GoogleDriveFS.exe")]
    [InlineData(@"C:\Program Files\Google\Drive File Stream\135.0.1.0\GoogleDriveFS.exe,50")]
    [InlineData(@"""C:\Program Files\Google\Drive File Stream\135.0.1.0\GoogleDriveFS.exe"",50")]
    [InlineData(@"""C:\Program Files\Google\Drive File Stream\135.0.1.0\GoogleDriveFS.exe,50""")]
    [InlineData(@"c:\program files\google\drive\googledrivesync.exe,-1")]
    public void IsGoogleDriveIconLocation_AcceptsDriveExecutables(string iconLocation)
    {
        Assert.True(GoogleDrivePaths.IsGoogleDriveIconLocation(iconLocation));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"C:\Windows\system32\imageres.dll")]
    [InlineData(@"C:\Windows\system32\shell32.dll,3")]
    public void IsGoogleDriveIconLocation_RejectsOtherBinaries(string? iconLocation)
    {
        Assert.False(GoogleDrivePaths.IsGoogleDriveIconLocation(iconLocation));
    }

    [Fact]
    public void DesktopIniPointsToGoogleDrive_DetectsIconResourceAndIconFile()
    {
        const string resourceIni = """
            [.ShellClassInfo]
            IconResource=C:\Program Files\Google\Drive File Stream\135.0.1.0\GoogleDriveFS.exe,50
            """;
        const string fileIni = """
            [.ShellClassInfo]
            IconFile="C:\Program Files\Google\Drive File Stream\135.0.1.0\GoogleDriveFS.exe"
            IconIndex=50
            """;
        const string normalIni = """
            [.ShellClassInfo]
            IconResource=C:\Windows\system32\shell32.dll,3
            """;

        Assert.True(GoogleDrivePaths.DesktopIniPointsToGoogleDrive(resourceIni));
        Assert.True(GoogleDrivePaths.DesktopIniPointsToGoogleDrive(fileIni));
        Assert.False(GoogleDrivePaths.DesktopIniPointsToGoogleDrive(normalIni));
        Assert.False(GoogleDrivePaths.DesktopIniPointsToGoogleDrive(string.Empty));
    }

    [Fact]
    public void ParsePerAccountPreferencesRoots_ExtractsDriveLettersAndMirrorPaths()
    {
        const string json = """
            {
              "per_account_preferences": [
                {
                  "key": "account-1",
                  "value": {
                    "mount_point_path": "V",
                    "disable_realtime_presence": true
                  }
                },
                {
                  "key": "account-2",
                  "value": {
                    "mount_point_path": "G:\\",
                    "mirror_root_path": "C:\\Users\\Demo\\My Drive\\"
                  }
                }
              ]
            }
            """;

        var roots = GoogleDrivePaths.ParsePerAccountPreferencesRoots(json);
        Assert.Equal([@"V:\", @"G:\", @"C:\Users\Demo\My Drive"], roots);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{invalid json")]
    [InlineData("""{"per_account_preferences":[]}""")]
    public void ParsePerAccountPreferencesRoots_ReturnsEmptyOnInvalidOrEmptyJson(string? json)
    {
        Assert.Empty(GoogleDrivePaths.ParsePerAccountPreferencesRoots(json));
    }

    [Fact]
    public void TryMatchRoot_MatchesExactAndDescendantsOnlyOnDirectoryBoundary()
    {
        string[] roots = [@"V:\", @"C:\Users\Demo\My Drive"];

        Assert.True(GoogleDrivePaths.TryMatchRoot(@"V:\", roots, out var matched));
        Assert.Equal(@"V:\", matched);

        Assert.True(GoogleDrivePaths.TryMatchRoot(@"v:\共有ドライブ\Project\Master", roots, out matched));
        Assert.Equal(@"V:\", matched);

        Assert.True(GoogleDrivePaths.TryMatchRoot(@"C:\Users\Demo\My Drive", roots, out matched));
        Assert.Equal(@"C:\Users\Demo\My Drive", matched);

        Assert.True(GoogleDrivePaths.TryMatchRoot(@"C:\Users\Demo\My Drive\BGM\Master", roots, out matched));
        Assert.Equal(@"C:\Users\Demo\My Drive", matched);

        // 前方一致の別フォルダ名は誤判定しない。
        Assert.False(GoogleDrivePaths.TryMatchRoot(@"C:\Users\Demo\My Drive2\Master", roots, out _));
        Assert.False(GoogleDrivePaths.TryMatchRoot(@"D:\Library\Master", roots, out _));
    }

    [Fact]
    public void TryFindDesktopIniRoot_FindsAncestorFolderWithGoogleDriveDesktopIni()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "mga-gdrive-test-" + Guid.NewGuid().ToString("N"));
        var mirrorRoot = Path.Combine(tempRoot, "My Drive");
        var nested = Path.Combine(mirrorRoot, "Team", "Master");
        var unrelated = Path.Combine(tempRoot, "Other", "Master");
        try
        {
            Directory.CreateDirectory(nested);
            Directory.CreateDirectory(unrelated);
            File.WriteAllText(
                Path.Combine(mirrorRoot, "desktop.ini"),
                "[.ShellClassInfo]\r\nIconResource=C:\\Program Files\\Google\\Drive File Stream\\135.0.1.0\\GoogleDriveFS.exe,50\r\n");

            Assert.True(GoogleDrivePaths.TryFindDesktopIniRoot(nested, out var found));
            Assert.Equal(mirrorRoot, found, ignoreCase: true);

            Assert.True(GoogleDrivePaths.TryFindDesktopIniRoot(mirrorRoot, out found));
            Assert.Equal(mirrorRoot, found, ignoreCase: true);

            Assert.False(GoogleDrivePaths.TryFindDesktopIniRoot(unrelated, out _));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
