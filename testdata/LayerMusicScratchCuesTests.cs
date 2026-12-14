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
    public void AdjacentInSorted_FindsNextAndPrevious()
    {
        var cues = new long[] { 20, 80 };
        Assert.Equal(20, LayerMusicScratchCues.AdjacentInSorted(cues, 40, -1, 100));
        Assert.Equal(80, LayerMusicScratchCues.AdjacentInSorted(cues, 40, 1, 100));
    }
}
