using System.IO;
using MgaSonicAnvil.Domain;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class LibraryThisPcPathsTests
{
    [Fact]
    public void ShouldListDrive_MatchesReadyPolicy()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            var expected = drive.DriveType switch
            {
                DriveType.Fixed or DriveType.Network => true,
                DriveType.Removable or DriveType.CDRom => LibraryThisPcPaths.IsReady(drive),
                _ => false,
            };
            Assert.Equal(expected, LibraryThisPcPaths.ShouldListDrive(drive));
        }
    }

    [Fact]
    public void EnumerateDrives_OmitsUnreadyRemovableAndOptical()
    {
        foreach (var drive in LibraryThisPcPaths.EnumerateDrives())
        {
            if (drive.DriveType is DriveType.Removable or DriveType.CDRom)
            {
                Assert.True(LibraryThisPcPaths.IsReady(drive));
            }
        }
    }

    [Fact]
    public void IsReady_Network_DoesNotProbeAndReturnsTrue()
    {
        var network = DriveInfo.GetDrives().FirstOrDefault(d => d.DriveType == DriveType.Network);
        if (network is null)
        {
            return;
        }

        // 切断ネットワークでも同期 IsReady を呼ばないので、ここで固まるようでは失敗。
        Assert.True(LibraryThisPcPaths.IsReady(network));
        Assert.False(LibraryThisPcPaths.CanReadVolumeLabel(network));
    }

    [Fact]
    public void DriveFingerprint_OmitsReadyBitForNetwork()
    {
        var network = DriveInfo.GetDrives().FirstOrDefault(d => d.DriveType == DriveType.Network);
        if (network is null)
        {
            return;
        }

        var fingerprint = LibraryThisPcPaths.DriveFingerprint([network]);
        Assert.Equal($"{network.Name}:{(int)DriveType.Network}", fingerprint);
        Assert.DoesNotContain(":0", fingerprint);
        Assert.DoesNotContain(":1", fingerprint);
    }

    [Fact]
    public void IsRestrictedExpandRoot_TreatsNetworkGroupAndDriveRoot()
    {
        Assert.True(LibraryThisPcPaths.IsRestrictedExpandRoot(LibraryThisPcPaths.NetworkGroupTag));
        Assert.True(LibraryThisPcPaths.IsRestrictedExpandRoot(@"C:\"));
    }

    [Fact]
    public void CanRenameOrDelete_RejectsDriveRootAndGroup()
    {
        Assert.False(LibraryThisPcPaths.CanRenameOrDelete(LibraryThisPcPaths.NetworkGroupTag));
        Assert.False(LibraryThisPcPaths.CanRenameOrDelete(@"C:\"));
        Assert.True(LibraryThisPcPaths.IsProtectedMutationRoot(@"C:\"));
        if (Directory.Exists(@"C:\Windows"))
        {
            Assert.False(LibraryThisPcPaths.IsProtectedMutationRoot(@"C:\Windows"));
            Assert.True(LibraryThisPcPaths.CanRenameOrDelete(@"C:\Windows"));
        }
    }

    [Fact]
    public void CanCreateFolderUnder_AllowsDriveRootRejectsGroup()
    {
        Assert.False(LibraryThisPcPaths.CanCreateFolderUnder(LibraryThisPcPaths.NetworkGroupTag));
        Assert.False(LibraryThisPcPaths.CanCreateFolderUnder(@"\\fileserver"));
        if (Directory.Exists(@"C:\"))
        {
            Assert.True(LibraryThisPcPaths.CanCreateFolderUnder(@"C:\"));
        }
    }

    [Theory]
    [InlineData("R:", @"\\192.0.2.10\Share", @"Share (\\192.0.2.10) (R:)")]
    [InlineData(@"R:\", @"\\192.0.2.10\Share\", @"Share (\\192.0.2.10) (R:)")]
    [InlineData("S:", @"\\fileserver\Audio Library\BGM", @"BGM (\\fileserver\Audio Library) (S:)")]
    public void FormatNetworkDriveHeader_FormatsLikeExplorer(string letter, string remote, string expected)
    {
        Assert.Equal(expected, LibraryThisPcPaths.FormatNetworkDriveHeader(letter, remote));
    }

    [Theory]
    [InlineData("R:", null, "R:")]
    [InlineData(@"R:\", "", "R:")]
    [InlineData("R:", @"\\fileserver", "R:")]
    [InlineData("R:", "not-unc", "R:")]
    public void FormatNetworkDriveHeader_FallsBackToLetter(string letter, string? remote, string expected)
    {
        Assert.Equal(expected, LibraryThisPcPaths.FormatNetworkDriveHeader(letter, remote));
    }

    [Fact]
    public void UncHostRoot_ClassifiesAndNormalizes()
    {
        Assert.True(LibraryThisPcPaths.TryNormalizeUncHostRoot(@"\\fileserver\", out var host));
        Assert.Equal(@"\\fileserver", host);
        Assert.Equal("fileserver", LibraryThisPcPaths.UncHostDisplayName(host));
        Assert.True(LibraryThisPcPaths.IsUncHostRoot(@"\\fileserver"));
        Assert.True(LibraryThisPcPaths.IsNonFolderNode(@"\\fileserver"));
        Assert.True(LibraryThisPcPaths.IsRestrictedExpandRoot(@"\\fileserver"));
        Assert.True(LibraryThisPcPaths.IsProtectedMutationRoot(@"\\fileserver"));

        Assert.False(LibraryThisPcPaths.IsUncHostRoot(@"\\fileserver\share"));
        Assert.False(LibraryThisPcPaths.IsUncHostRoot(@"\\?"));
        Assert.False(LibraryThisPcPaths.IsUncHostRoot(@"\\."));
        Assert.False(LibraryThisPcPaths.IsUncHostRoot(@"C:\"));

        Assert.True(LibraryThisPcPaths.IsUncShareRoot(@"\\fileserver\share"));
        Assert.True(LibraryThisPcPaths.IsUncShareRoot(@"\\fileserver\share\"));
        Assert.True(LibraryThisPcPaths.TryGetUncShareName(@"\\fileserver\Audio Library\", out var shareName));
        Assert.Equal("Audio Library", shareName);
        Assert.False(LibraryThisPcPaths.IsUncShareRoot(@"\\fileserver"));
        Assert.False(LibraryThisPcPaths.IsUncShareRoot(@"\\fileserver\share\sub"));
        Assert.False(LibraryThisPcPaths.IsNonFolderNode(@"\\fileserver\share"));
        Assert.True(LibraryThisPcPaths.IsRestrictedExpandRoot(@"\\fileserver\share"));
        Assert.True(LibraryThisPcPaths.IsProtectedMutationRoot(@"\\fileserver\share"));
    }

    [Fact]
    public void ResolveExpanded_PreservesNetworkGroupAndUncHost()
    {
        var resolved = LibraryThisPcPaths.ResolveExpanded(
            [
                LibraryThisPcPaths.NetworkGroupTag,
                @"\\fileserver\",
                @"\\FILESERVER",
                @"\\fileserver\Audio Library\",
            ]);
        Assert.Equal(
            [
                LibraryThisPcPaths.NetworkGroupTag,
                @"\\fileserver",
                @"\\fileserver\Audio Library",
            ],
            resolved);
    }
}
