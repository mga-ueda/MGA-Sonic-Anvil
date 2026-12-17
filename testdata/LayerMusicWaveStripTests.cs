using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

/// <summary>
/// F3 レーン波形がプレイヤー包絡をモノラルで出さない方針の回帰。
/// </summary>
public sealed class LayerMusicWaveStripTests
{
    [Fact]
    public void PlayerMonoPeaks_StereoDocument_FillsFromInterleaved()
    {
        Assert.True(LayerMusicWaveStrip.ShouldFillPeaksFromInterleaved(
            hasPcm: true,
            peaksEmpty: false,
            peakChannels: 1,
            documentChannels: 2));
    }

    [Fact]
    public void MatchingEditorPeaks_UsesPeakPyramid()
    {
        Assert.False(LayerMusicWaveStrip.ShouldFillPeaksFromInterleaved(
            hasPcm: true,
            peaksEmpty: false,
            peakChannels: 2,
            documentChannels: 2));
    }

    [Fact]
    public void EmptyPeaks_WithPcm_FillsFromInterleaved()
    {
        Assert.True(LayerMusicWaveStrip.ShouldFillPeaksFromInterleaved(
            hasPcm: true,
            peaksEmpty: true,
            peakChannels: 2,
            documentChannels: 2));
    }

    [Fact]
    public void MismatchedPeaks_WithoutPcm_DoesNotFillFromInterleaved()
    {
        Assert.False(LayerMusicWaveStrip.ShouldFillPeaksFromInterleaved(
            hasPcm: false,
            peaksEmpty: false,
            peakChannels: 1,
            documentChannels: 2));
    }

    [Fact]
    public void CenterLockLeadIn_MapsOnlyTheAudioColumns()
    {
        var mapped = LayerMusicWaveStrip.TryMapLaneWaveColumns(
            viewStart: -2_500,
            viewSpan: 5_000,
            width: 100,
            timeline: 50_000,
            out var frameStart,
            out var frameEnd,
            out var columnPixel,
            out var columnCount);
        Assert.True(mapped);
        Assert.Equal(50, columnPixel);
        Assert.Equal(50, columnCount);
        Assert.Equal(0, frameStart);
        Assert.Equal(2_500, frameEnd);
    }

    [Fact]
    public void CenterLockLeadOut_MapsOnlyTheAudioColumns()
    {
        var mapped = LayerMusicWaveStrip.TryMapLaneWaveColumns(
            viewStart: 47_500,
            viewSpan: 5_000,
            width: 100,
            timeline: 50_000,
            out var frameStart,
            out var frameEnd,
            out var columnPixel,
            out var columnCount);
        Assert.True(mapped);
        Assert.Equal(0, columnPixel);
        Assert.Equal(50, columnCount);
        Assert.Equal(47_500, frameStart);
        Assert.Equal(50_000, frameEnd);
    }
}
