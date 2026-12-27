using System.Windows;
using System.Windows.Controls;
using MgaSonicAnvil.Audio;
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

    [Fact]
    public void VolBox_FitsNegativeAndPlus12DbValuesWithoutHorizontalClipping()
    {
        StaTestRunner.Run(() =>
        {
            var row = LayerMusicCheckerView.MakeVolRow(out var box);
            box.ApplyTemplate();
            var scroll = Assert.IsType<ScrollViewer>(box.Template.FindName("PART_ContentHost", box));

            string[] samples =
            [
                LayerMusicMixer.FormatBalanceBox(LayerMusicMixer.BalanceFromDb(-59.9f)),
                LayerMusicMixer.FormatBalanceBox(LayerMusicMixer.BalanceFromDb(-10.0f)),
                LayerMusicMixer.FormatBalanceBox(LayerMusicMixer.BalanceFromDb(-0.1f)),
                LayerMusicMixer.FormatBalanceBox(LayerMusicMixer.BalanceUnity),
                LayerMusicMixer.FormatBalanceBox(LayerMusicMixer.BalanceMax),
                LayerMusicMixer.FormatBalanceBox(0f),
            ];

            foreach (var sample in samples)
            {
                box.Text = sample;
                row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                row.Arrange(new Rect(row.DesiredSize));
                box.UpdateLayout();

                Assert.True(scroll.ViewportWidth > 0, $"'{sample}': ViewportWidth={scroll.ViewportWidth}");
                Assert.True(scroll.ExtentWidth > 10, $"'{sample}': ExtentWidth={scroll.ExtentWidth}");
                Assert.True(
                    scroll.ExtentWidth <= scroll.ViewportWidth,
                    $"'{sample}' が見切れる: ExtentWidth={scroll.ExtentWidth:0.##}, ViewportWidth={scroll.ViewportWidth:0.##}");
            }
        });
    }
}
