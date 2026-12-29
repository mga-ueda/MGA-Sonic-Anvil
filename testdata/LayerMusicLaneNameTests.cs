using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class LayerMusicLaneNameTests
{
    [Fact]
    public void InvertColor_FlipsRgbAndKeepsAlpha()
    {
        var inverted = LayerMusicLaneName.InvertColor(Color.FromArgb(0xCC, 0xEB, 0xEB, 0xEB));
        Assert.Equal(Color.FromArgb(0xCC, 0x14, 0x14, 0x14), inverted);
    }

    [Fact]
    public void SelectionOverName_InvertsOnlyTheOverlappingPart()
    {
        StaTestRunner.Run(() =>
        {
            var (wave, name) = Build();
            Assert.Equal(Visibility.Hidden, name.InvertedText.Visibility);
            Assert.Null(name.NormalText.Clip);

            // 幅 1000 に 1000 フレーム。名前は x=8 から始まる。
            wave.SetSelection(new WaveSelection(0, 50));
            Assert.Equal(Visibility.Visible, name.InvertedText.Visibility);
            Assert.True(name.InvertedText.Clip.FillContains(new Point(20, 5)));
            Assert.False(name.InvertedText.Clip.FillContains(new Point(50, 5)));
            var outside = Assert.IsType<GeometryGroup>(name.NormalText.Clip);
            Assert.False(outside.FillContains(new Point(20, 5)));
            Assert.True(outside.FillContains(new Point(50, 5)));

            wave.SetView(100, 1000);
            Assert.Equal(Visibility.Hidden, name.InvertedText.Visibility);
            Assert.Null(name.NormalText.Clip);

            wave.SetView(0, 1000);
            Assert.Equal(Visibility.Visible, name.InvertedText.Visibility);

            wave.SetSelection(WaveSelection.Empty);
            Assert.Equal(Visibility.Hidden, name.InvertedText.Visibility);
            Assert.Null(name.NormalText.Clip);
        });
    }

    [Fact]
    public void SelectionAwayFromName_KeepsNormalColor()
    {
        StaTestRunner.Run(() =>
        {
            var (wave, name) = Build();
            wave.SetSelection(new WaveSelection(800, 900));
            Assert.Equal(Visibility.Hidden, name.InvertedText.Visibility);
            Assert.Null(name.NormalText.Clip);
        });
    }

    private static (LayerMusicWaveStrip Wave, LayerMusicLaneName Name) Build()
    {
        var wave = new LayerMusicWaveStrip();
        wave.SetDocument(null, 1000);
        var name = new LayerMusicLaneName(wave)
        {
            Text = "layer_music_lane_name.wav",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(8, 4, 72, 0),
        };
        var host = new Grid();
        host.Children.Add(wave);
        host.Children.Add(name);
        host.Measure(new Size(1000, 200));
        host.Arrange(new Rect(0, 0, 1000, 200));
        host.UpdateLayout();
        return (wave, name);
    }
}
