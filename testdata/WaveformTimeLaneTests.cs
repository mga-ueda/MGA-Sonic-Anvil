using System.Windows;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class WaveformTimeLaneTests
{
    [Theory]
    [InlineData(8, 1)]
    [InlineData(16, 2)]
    [InlineData(40, 5)]
    [InlineData(80, 10)]
    [InlineData(44_100, 5_000)]
    [InlineData(441_000, 50_000)]
    public void NiceSampleStep_UsesOneTwoFiveSeries(double visibleFrames, long expected)
    {
        Assert.Equal(expected, WaveformView.NiceSampleStep(visibleFrames));
    }

    [Fact]
    public void NiceSampleStep_WhenDeeplyZoomed_IsAtLeastOne()
    {
        Assert.Equal(1, WaveformView.NiceSampleStep(1));
        Assert.Equal(1, WaveformView.NiceSampleStep(2));
        Assert.Equal(1, WaveformView.NiceSampleStep(0));
    }

    [Fact]
    public void NiceMultiplier_RoundsUpToNiceSeries()
    {
        Assert.Equal(1, WaveformView.NiceMultiplier(1));
        Assert.Equal(2, WaveformView.NiceMultiplier(2));
        Assert.Equal(5, WaveformView.NiceMultiplier(3));
        Assert.Equal(10, WaveformView.NiceMultiplier(6));
        Assert.Equal(20, WaveformView.NiceMultiplier(11));
    }

    [Fact]
    public void LoopHandleRects_UsesLaneHeightAndCapsAtBarFraction()
    {
        var bar = new Rect(10, 16, 80, 16);
        WaveformView.LoopHandleRects(bar, laneHeight: 16, out var start, out var end);

        Assert.Equal(6, start.Width);
        Assert.Equal(bar.X, start.X);
        Assert.Equal(bar.Y, start.Y);
        Assert.Equal(bar.Height, start.Height);
        Assert.Equal(6, end.Width);
        Assert.Equal(bar.Right - 6, end.X);
        Assert.Equal(bar.Y, end.Y);
        Assert.Equal(bar.Height, end.Height);
    }

    [Fact]
    public void TryGetLoopBarRects_PlacesHandlesOnVisibleBar()
    {
        var lane = new Rect(0, 16, 200, 16);
        var loop = new WaveSelection(20, 80);
        Assert.True(WaveformView.TryGetLoopBarRects(
            loop,
            lane,
            viewStart: 0,
            viewSpan: 100,
            out var bar,
            out var start,
            out var end));

        WaveformView.LoopHandleRects(bar, lane.Height, out var expectedStart, out var expectedEnd);
        Assert.Equal(expectedStart, start);
        Assert.Equal(expectedEnd, end);
        Assert.True(WaveformView.TryHitLoopHandle(new Point(start.X + 1, start.Y + 1), start, end, out var loopStart));
        Assert.True(loopStart);
        Assert.True(WaveformView.TryHitLoopHandle(new Point(end.X + 1, end.Y + 1), start, end, out loopStart));
        Assert.False(loopStart);
        Assert.False(WaveformView.TryHitLoopHandle(new Point(bar.X + bar.Width * 0.5, bar.Y + 1), start, end, out _));
    }
}
