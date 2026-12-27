using MgaSonicAnvil.Domain;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class GoogleDriveLinksTests
{
    [Theory]
    [InlineData("1AbCdEfGhIjKlMnOpQr", true, null, "https://drive.google.com/drive/folders/1AbCdEfGhIjKlMnOpQr")]
    [InlineData(" 1AbCdEfGhIjKlMnOpQr\r\n", true, null, "https://drive.google.com/drive/folders/1AbCdEfGhIjKlMnOpQr")]
    [InlineData("1FileId_Sample-01", false, ".wav", "https://drive.google.com/file/d/1FileId_Sample-01/view")]
    [InlineData("1FileId_Sample-01", false, ".mp3", "https://drive.google.com/file/d/1FileId_Sample-01/view")]
    [InlineData("1FileId_Sample-01", false, "", "https://drive.google.com/file/d/1FileId_Sample-01/view")]
    [InlineData("1DocId_01", false, ".gdoc", "https://docs.google.com/document/d/1DocId_01")]
    [InlineData("1SheetId_01", false, ".gsheet", "https://docs.google.com/spreadsheets/d/1SheetId_01")]
    [InlineData("1SlideId_01", false, ".gslides", "https://docs.google.com/presentation/d/1SlideId_01")]
    [InlineData("1DrawId_01", false, ".gdraw", "https://docs.google.com/drawings/d/1DrawId_01")]
    [InlineData("1FormId_01", false, ".gform", "https://docs.google.com/forms/d/1FormId_01")]
    public void TryBuildUrl_BuildsExpectedGoogleDriveUrl(
        string driveId,
        bool isDirectory,
        string? extension,
        string expected)
    {
        Assert.True(GoogleDriveLinks.TryBuildUrl(driveId, isDirectory, extension, out var url));
        Assert.Equal(expected, url);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("invalid/id")]
    [InlineData("invalid id")]
    [InlineData("invalid?id=1")]
    public void TryBuildUrl_RejectsEmptyOrMalformedDriveId(string? driveId)
    {
        Assert.False(GoogleDriveLinks.TryBuildUrl(driveId, isDirectory: false, ".wav", out var url));
        Assert.Equal(string.Empty, url);
    }

    [Fact]
    public void ClipboardLinks_NameMode_FormatsNameAndUrlWithNewlineAndNoBlankLines()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [@"V:\My Drive\SE\b.wav"] = "https://drive.google.com/file/d/id-b/view",
            [@"V:\My Drive\SE\a.wav"] = "https://drive.google.com/file/d/id-a/view",
            [@"V:\My Drive\SE"] = "https://drive.google.com/drive/folders/id-dir",
        };

        var text = GoogleDriveLinks.ClipboardLinks(
            [
                @"V:\My Drive\SE\b.wav",
                @"C:\Local\ignored.wav",
                @"V:\My Drive\SE\a.wav",
                @"V:\My Drive\SE\b.wav",
                @"V:\My Drive\SE",
                null,
            ],
            fullPath: false,
            path => map.TryGetValue(path, out var url) ? url : null);

        Assert.Equal(
            "b.wav\r\n"
            + "https://drive.google.com/file/d/id-b/view\r\n"
            + "a.wav\r\n"
            + "https://drive.google.com/file/d/id-a/view\r\n"
            + "SE\r\n"
            + "https://drive.google.com/drive/folders/id-dir",
            text);
    }

    [Fact]
    public void ClipboardLinks_FullPathMode_FormatsFullPathAndUrlWithNewline()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [@"V:\My Drive\SE\b.wav"] = "https://drive.google.com/file/d/id-b/view",
            [@"V:\My Drive\SE"] = "https://drive.google.com/drive/folders/id-dir",
        };

        var text = GoogleDriveLinks.ClipboardLinks(
            [
                @"V:\My Drive\SE\b.wav",
                @"V:\My Drive\SE\",
            ],
            fullPath: true,
            path => map.TryGetValue(path.TrimEnd('\\'), out var url) ? url : null);

        Assert.Equal(
            @"V:\My Drive\SE\b.wav" + "\r\n"
            + "https://drive.google.com/file/d/id-b/view\r\n"
            + @"V:\My Drive\SE" + "\r\n"
            + "https://drive.google.com/drive/folders/id-dir",
            text);
    }

    [Fact]
    public void ClipboardLinks_ReturnsEmptyWhenNoDriveLinksResolved()
    {
        var text = GoogleDriveLinks.ClipboardLinks(
            [@"C:\Local\a.wav", @"D:\Other\b.wav"],
            fullPath: false,
            static _ => null);
        Assert.Equal(string.Empty, text);
    }

    [Fact]
    public void TryGetLink_ReturnsFalseForNonDriveLocalAndUncPaths()
    {
        Assert.False(GoogleDriveLinks.TryGetLink(null, out _));
        Assert.False(GoogleDriveLinks.TryGetLink(string.Empty, out _));
        Assert.False(GoogleDriveLinks.TryGetLink(@"\\fileserver\share\a.wav", out _));
        Assert.False(GoogleDriveLinks.TryGetLink(@"C:\", out _));
        Assert.False(GoogleDriveLinks.HasAnyLink([@"\\fileserver\share\a.wav", @"C:\"]));
    }
}
