using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class LayerMusicCheckerViewTests
{
    [Fact]
    public void WaveOpacityFor_MinFader_MatchesInaudible()
    {
        var min = LayerMusicCheckerView.WaveOpacityFor(0f, audible: true);
        var muted = LayerMusicCheckerView.WaveOpacityFor(1f, audible: false);
        var unsoloed = LayerMusicCheckerView.WaveOpacityFor(0.5f, audible: false);

        Assert.Equal(LayerMusicCheckerView.WaveMinOpacity, min, 5);
        Assert.Equal(min, muted, 5);
        Assert.Equal(min, unsoloed, 5);
    }

    [Fact]
    public void WaveOpacityFor_AudibleMax_IsFull()
    {
        Assert.Equal(1, LayerMusicCheckerView.WaveOpacityFor(1f, audible: true), 5);
    }

    [Fact]
    public void WaveOpacityFor_AudibleFade_StaysAboveMin()
    {
        var mid = LayerMusicCheckerView.WaveOpacityFor(0.5f, audible: true);
        Assert.True(mid > LayerMusicCheckerView.WaveMinOpacity);
        Assert.True(mid < 1);
    }
}
