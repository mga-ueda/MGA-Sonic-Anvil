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
}
