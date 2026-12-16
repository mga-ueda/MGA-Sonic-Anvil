using System.IO;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class AudioSaveTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("tone.wav", true)]
    [InlineData("tone.WAVE", true)]
    [InlineData("tone.mp3", true)]
    [InlineData("tone.aiff", false)]
    [InlineData("tone.aif", false)]
    [InlineData("tone.m4a", false)]
    [InlineData("tone.txt", false)]
    public void CanOverwrite_AllowsWaveAndMp3Only(string? path, bool expected)
    {
        Assert.Equal(expected, AudioSave.CanOverwrite(path));
    }

    [Fact]
    public void Mp3SaveDropsTimelineMeta_DetectsMarkersRegionsAndLoop()
    {
        var mp3 = new AudioDocument(
            new float[48000],
            48000,
            1,
            16,
            AudioFileKind.Mp3,
            "tone.mp3",
            buildPeaks: false);
        Assert.False(AudioSave.Mp3SaveDropsTimelineMeta(mp3));
        mp3.ReplaceMarkers([new MarkerSnapshot(100, "A")], markDirty: false);
        Assert.True(AudioSave.Mp3SaveDropsTimelineMeta(mp3));
        AudioSave.DiscardMp3IncompatibleTimelineMeta(mp3);
        Assert.Empty(mp3.Markers);
        Assert.False(AudioSave.Mp3SaveDropsTimelineMeta(mp3));

        var wave = new AudioDocument(
            new float[48000],
            48000,
            1,
            16,
            AudioFileKind.Wave,
            "tone.wav",
            buildPeaks: false);
        wave.ReplaceMarkers([new MarkerSnapshot(100, "A")], markDirty: false);
        Assert.False(AudioSave.Mp3SaveDropsTimelineMeta(wave));
    }

    [Fact]
    public void PlanFolderWavePaths_KeepsNamesAndAvoidsClashes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mga-save-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var paths = AudioSave.PlanFolderWavePaths(
                [
                    (Path.Combine(dir, "kick.wav"), "kick.wav"),
                    (Path.Combine(@"D:\other", "kick.wav"), "kick.wav"),
                    (null, "untitled"),
                ],
                dir);
            Assert.Equal(3, paths.Length);
            Assert.Equal(Path.Combine(dir, "kick.wav"), paths[0], StringComparer.OrdinalIgnoreCase);
            Assert.Equal(Path.Combine(dir, "kick (2).wav"), paths[1], StringComparer.OrdinalIgnoreCase);
            Assert.Equal(Path.Combine(dir, "untitled.wav"), paths[2], StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void PlanFolderWavePaths_SkipsReservedInPlaceNames()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mga-save-res-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                Path.GetFullPath(Path.Combine(dir, "kick.wav")),
            };
            var paths = AudioSave.PlanFolderWavePaths(
                [(null, "kick")],
                dir,
                reserved);
            Assert.Equal(
                Path.GetFullPath(Path.Combine(dir, "kick (2).wav")),
                paths[0],
                StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
