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
        if (Directory.Exists(@"C:\"))
        {
            Assert.True(LibraryThisPcPaths.CanCreateFolderUnder(@"C:\"));
        }
    }
}
