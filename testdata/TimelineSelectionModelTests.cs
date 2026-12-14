using System.Linq;
using MgaSonicAnvil.Domain;
using Xunit;

namespace MgaSonicAnvil.Tests;

public class TimelineSelectionModelTests
{
    [Fact]
    public void TrySelectAtPlayhead_SelectsMarkerAtExactFrame()
    {
        var model = new TimelineSelectionModel();
        var markers = new WaveMarker[] { new(1, 20, ""), new(2, 80, "") };

        var selected = model.TrySelectAtPlayhead(80, includePair: false, markers, WaveSelection.Empty);

        Assert.True(selected);
        Assert.True(model.HasSelectedMarkers);
        Assert.Equal([80L], model.SelectedMarkerFrames);
        Assert.Equal(80, model.Anchor);
    }

    [Fact]
    public void TrySelectAtPlayhead_IncludePair_AddsPrecedingMarker()
    {
        var model = new TimelineSelectionModel();
        var markers = new WaveMarker[] { new(1, 20, ""), new(2, 80, "") };

        var selected = model.TrySelectAtPlayhead(80, includePair: true, markers, WaveSelection.Empty);

        Assert.True(selected);
        Assert.Equal(2, model.SelectedMarkerFrames.Count);
        Assert.Contains(20L, model.SelectedMarkerFrames);
        Assert.Contains(80L, model.SelectedMarkerFrames);
    }

    [Fact]
    public void TrySelectAtPlayhead_LoopEdge_SelectsLoopStartOnly()
    {
        var model = new TimelineSelectionModel();
        var loop = new WaveSelection(10, 90);

        var selected = model.TrySelectAtPlayhead(10, includePair: false, [], loop);

        Assert.True(selected);
        Assert.True(model.LoopStartSelected);
        Assert.False(model.LoopEndSelected);
        Assert.Equal(10, model.Anchor);
    }

    [Fact]
    public void TrySelectAtPlayhead_LoopEdgeIncludePair_SelectsBothEdges()
    {
        var model = new TimelineSelectionModel();
        var loop = new WaveSelection(10, 90);

        var selected = model.TrySelectAtPlayhead(90, includePair: true, [], loop);

        Assert.True(selected);
        Assert.True(model.LoopStartSelected);
        Assert.True(model.LoopEndSelected);
    }

    [Fact]
    public void TrySelectAtPlayhead_NoMatch_ReturnsFalseAndKeepsState()
    {
        var model = new TimelineSelectionModel();
        var markers = new WaveMarker[] { new(1, 20, "") };
        Assert.True(model.TrySelectAtPlayhead(20, includePair: false, markers, WaveSelection.Empty));

        var selected = model.TrySelectAtPlayhead(55, includePair: false, markers, WaveSelection.Empty);

        Assert.False(selected);
        Assert.True(model.HasSelectedMarkers);
        Assert.Equal([20L], model.SelectedMarkerFrames);
    }

    [Fact]
    public void RemapMarkers_ShiftsSelectedFramesAndAnchor()
    {
        var model = new TimelineSelectionModel();
        var markers = new WaveMarker[] { new(1, 20, ""), new(2, 80, "") };
        model.TrySelectAtPlayhead(80, includePair: true, markers, WaveSelection.Empty);

        model.RemapMarkers([20, 80], appliedDelta: 5);

        Assert.Equal(new long[] { 25, 85 }, model.SelectedMarkerFrames.Order());
        Assert.Equal(85, model.Anchor);
    }

    [Fact]
    public void RemapMarkers_AnchorNotInOrigins_IsUnchanged()
    {
        var model = new TimelineSelectionModel();
        var markers = new WaveMarker[] { new(1, 20, "") };
        model.TrySelectAtPlayhead(20, includePair: false, markers, WaveSelection.Empty);

        model.RemapMarkers([999], appliedDelta: 5);

        Assert.Equal(20, model.Anchor);
    }

    [Fact]
    public void Clear_RemovesMarkersLoopEdgesAndAnchor()
    {
        var model = new TimelineSelectionModel();
        var markers = new WaveMarker[] { new(1, 20, "") };
        model.TrySelectAtPlayhead(20, includePair: false, markers, WaveSelection.Empty);

        var changed = model.Clear();

        Assert.True(changed);
        Assert.False(model.HasSelectedTimelineItems);
        Assert.False(model.HasSelectedMarkers);
        Assert.False(model.LoopStartSelected);
        Assert.False(model.LoopEndSelected);
        Assert.Null(model.Anchor);
    }

    [Fact]
    public void Clear_WhenAlreadyEmpty_ReturnsFalse()
    {
        var model = new TimelineSelectionModel();

        Assert.False(model.Clear());
    }
}
