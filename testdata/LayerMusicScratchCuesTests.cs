using MgaSonicAnvil.Domain;
using Xunit;

namespace MgaSonicAnvil.Tests;

public class LayerMusicScratchCuesTests
{
    [Fact]
    public void DoubleClickSpanAt_SelectsBetweenMarkers()
    {
        var cues = new long[] { 20, 80 };
        var span = LayerMusicScratchCues.DoubleClickSpanAt(40, 100, WaveSelection.Empty, cues);
        Assert.Equal(new WaveSelection(20, 80), span);
    }

    [Fact]
    public void DoubleClickSpanAt_InsideSampleLoop_SelectsLoop()
    {
        var loop = new WaveSelection(10, 90);
        var cues = new long[] { 10, 40, 90 };
        var span = LayerMusicScratchCues.DoubleClickSpanAt(50, 100, loop, cues);
        Assert.Equal(loop, span);
    }

    [Fact]
    public void Reset_MirrorsSourceMarkersAndSampleLoop()
    {
        var cues = new LayerMusicScratchCues();
        var markers = new WaveMarker[] { new(1, 20, ""), new(2, 80, "") };
        cues.Reset(markers, new WaveSelection(10, 40), 100);
        Assert.Equal(2, cues.Markers.Count);
        Assert.True(cues.HasSampleLoop);
        Assert.Equal(new WaveSelection(10, 40), cues.SampleLoop);

        cues.Reset([], WaveSelection.Empty, 100);
        Assert.False(cues.HasMarkers);
        Assert.False(cues.HasSampleLoop);
    }

    [Fact]
    public void Reset_MirrorsSourceRegions()
    {
        var cues = new LayerMusicScratchCues();
        cues.Reset(
            [],
            WaveSelection.Empty,
            100,
            [new WaveRegion(new WaveSelection(10, 40), "verse"), new WaveRegion(new WaveSelection(120, 140), "out")]);
        Assert.True(cues.HasRegions);
        Assert.Single(cues.Regions);
        Assert.Equal(new WaveSelection(10, 40), cues.Regions[0].Range);
        Assert.Equal("verse", cues.Regions[0].Name);
        Assert.Equal(new WaveSelection(10, 40), cues.RegionAt(20));
        Assert.True(cues.RegionAt(90).IsEmpty);

        cues.Reset([], WaveSelection.Empty, 100);
        Assert.False(cues.HasRegions);
    }

    [Fact]
    public void AdjacentInSorted_FindsNextAndPrevious()
    {
        var cues = new long[] { 20, 80 };
        Assert.Equal(20, LayerMusicScratchCues.AdjacentInSorted(cues, 40, -1, 100));
        Assert.Equal(80, LayerMusicScratchCues.AdjacentInSorted(cues, 40, 1, 100));
    }

    [Fact]
    public void DoubleClickSpanAt_InsideRegionSelectsRegion()
    {
        var cues = new LayerMusicScratchCues();
        cues.Reset([], WaveSelection.Empty, 100, [new WaveRegion(new WaveSelection(20, 80), "verse")]);

        Assert.Equal(new WaveSelection(20, 80), cues.DoubleClickSpanAt(40));
        Assert.Equal(new WaveSelection(0, 20), cues.DoubleClickSpanAt(10));
        Assert.Equal(new WaveSelection(80, 100), cues.DoubleClickSpanAt(90));
    }

    [Fact]
    public void DoubleClickSpanAt_PicksInnermostRegion()
    {
        var cues = new LayerMusicScratchCues();
        cues.Reset(
            [],
            WaveSelection.Empty,
            100,
            [
                new WaveRegion(new WaveSelection(10, 90), "outer"),
                new WaveRegion(new WaveSelection(20, 40), "inner"),
            ]);

        Assert.Equal(new WaveSelection(20, 40), cues.DoubleClickSpanAt(30));
        Assert.Equal(new WaveSelection(10, 90), cues.DoubleClickSpanAt(50));
    }

    [Fact]
    public void DoubleClickSpanAt_SampleLoopWinsWhenOverlapped()
    {
        var cues = new LayerMusicScratchCues();
        cues.Reset(
            [],
            new WaveSelection(20, 80),
            100,
            [new WaveRegion(new WaveSelection(10, 90), "verse")]);

        Assert.Equal(new WaveSelection(20, 80), cues.DoubleClickSpanAt(40));
        Assert.Equal(new WaveSelection(10, 90), cues.DoubleClickSpanAt(15));
    }

    [Fact]
    public void AdjacentMarkerFrame_IncludesRegionBounds()
    {
        var cues = new LayerMusicScratchCues();
        cues.Reset([], WaveSelection.Empty, 100, [new WaveRegion(new WaveSelection(20, 80), "verse")]);

        Assert.Equal(20, cues.AdjacentMarkerFrame(40, -1));
        Assert.Equal(80, cues.AdjacentMarkerFrame(40, 1));
    }
}
