using System.IO;
using MgaSonicAnvil.Domain;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class PathUtilDriveRootTests
{
    [Fact]
    public void TryGetFullPathTrimmedSeparators_DoesNotExpandBareDriveToCurrentDirectory()
    {
        var cwd = Directory.GetCurrentDirectory();
        var letter = char.ToUpperInvariant(cwd[0]);
        if (cwd.Length < 2 || cwd[1] != ':')
        {
            return;
        }

        var bare = letter + ":";
        Assert.True(PathUtil.TryGetFullPathTrimmedSeparators(bare, out var trimmed));
        Assert.Equal(bare, trimmed);

        // カレントがドライブ根以外なら GetFullPath(bare) は化ける。その場合でも本 API は化かさない。
        var expanded = PathUtil.TrimDirectorySeparators(Path.GetFullPath(bare));
        if (!string.Equals(expanded, bare, StringComparison.OrdinalIgnoreCase))
        {
            Assert.NotEqual(expanded, trimmed);
        }

        Assert.True(PathUtil.TryGetFullPathTrimmedSeparators(bare + @"\", out var fromSlash));
        Assert.Equal(bare, fromSlash);
    }

    [Fact]
    public void ForDirectoryApi_AppendsSeparatorToBareDrive()
    {
        Assert.Equal(@"D:\", PathUtil.ForDirectoryApi("D:"));
        Assert.Equal(@"D:\", PathUtil.ForDirectoryApi(@"D:\"));
        Assert.Equal(@"C:\Windows", PathUtil.ForDirectoryApi(@"C:\Windows"));
    }

    [Fact]
    public void ForDirectoryApi_EnumeratesActualDriveRoot()
    {
        var root = Path.GetPathRoot(Directory.GetCurrentDirectory());
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            return;
        }

        var expected = Directory.GetDirectories(root);
        var bare = PathUtil.TrimDirectorySeparators(root);
        Assert.Equal(expected, Directory.GetDirectories(PathUtil.ForDirectoryApi(bare)));
    }
}
