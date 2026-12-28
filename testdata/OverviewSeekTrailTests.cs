using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class OverviewSeekTrailTests
{
    [Fact]
    public void Draw_PaintsAfterglowBandBehindPlayhead()
    {
        RunSta(() =>
        {
            var now = Environment.TickCount64;
            var samples = new List<(long Frame, long TickMs)>
            {
                (0, now - 200),
                (4000, now - 100),
                (8000, now),
            };
            var band = new Rect(0, 0, 200, 24);
            var playheadX = 160d;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Black, null, band);
                SeekPlaybackTrailPaint.Draw(
                    dc,
                    band,
                    playheadX,
                    contentLeft: 0,
                    samples,
                    frame => frame / 10000d * band.Width,
                    fadeMs: 2000,
                    Colors.Cyan);
            }

            var bmp = new RenderTargetBitmap(200, 24, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            var pixels = new byte[200 * 24 * 4];
            bmp.CopyPixels(pixels, 200 * 4, 0);

            var midY = 12;
            var nearHead = CyanAt(pixels, 200, (int)playheadX - 6, midY);
            var farLeft = CyanAt(pixels, 200, 8, midY);
            Assert.True(nearHead > 8, $"near playhead cyan={nearHead}");
            Assert.True(nearHead > farLeft, $"near={nearHead} far={farLeft}");
        });
    }

    [Fact]
    public void DrawReverse_PaintsAfterglowBandAheadOfPlayhead()
    {
        RunSta(() =>
        {
            var now = Environment.TickCount64;
            var samples = new List<(long Frame, long TickMs)>
            {
                (8000, now - 200),
                (4000, now - 100),
                (2000, now),
            };
            var band = new Rect(0, 0, 200, 24);
            var playheadX = 40d;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Black, null, band);
                SeekPlaybackTrailPaint.DrawReverse(
                    dc,
                    band,
                    playheadX,
                    contentRight: band.Right,
                    samples,
                    frame => frame / 10000d * band.Width,
                    fadeMs: 2000,
                    Colors.Cyan);
            }

            var bmp = new RenderTargetBitmap(200, 24, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            var pixels = new byte[200 * 24 * 4];
            bmp.CopyPixels(pixels, 200 * 4, 0);

            var midY = 12;
            var nearHead = CyanAt(pixels, 200, (int)playheadX + 6, midY);
            var farRight = CyanAt(pixels, 200, 190, midY);
            var leftOfHead = CyanAt(pixels, 200, 8, midY);
            Assert.True(nearHead > 8, $"near playhead cyan={nearHead}");
            Assert.True(nearHead > farRight, $"near={nearHead} farRight={farRight}");
            Assert.True(leftOfHead == 0, $"left of playhead should be empty, cyan={leftOfHead}");
        });
    }

    [Fact]
    public void Trail_RecordsForwardThenReverseAndClearsOnStop()
    {
        var trail = CreateTrail();
        trail.Record(0);
        Assert.Empty(trail.Samples);

        trail.SetActive(true);
        trail.Record(0);
        trail.Record(4800);
        trail.Record(9600);
        Assert.Equal(3, trail.Samples.Count);

        trail.Record(7200);
        Assert.Empty(trail.Samples);
        Assert.Equal(2, trail.ReverseSamples.Count);

        trail.SetActive(false);
        Assert.Empty(trail.ReverseSamples);
    }

    [Fact]
    public void LayerMusicSpanOverlay_PaintsTrailOnlyOverWaveLanes()
    {
        RunSta(() =>
        {
            EnsureThemeResources();
            var trail = CreateTrail();
            var overlay = new LayerMusicSpanOverlay { WaveTop = 40, SeekTrail = trail };
            overlay.SetTimeline(48000, 48000);
            overlay.PlayRatio = 0.5;
            Layout(overlay, 400, 200);

            var before = Render(overlay, 400, 200);
            RecordForward(trail);
            overlay.InvalidateVisual();
            overlay.UpdateLayout();
            var after = Render(overlay, 400, 200);

            Assert.Equal(PixelAt(before, 400, 190, 20), PixelAt(after, 400, 190, 20));
            Assert.NotEqual(PixelAt(before, 400, 190, 120), PixelAt(after, 400, 190, 120));
            Assert.Equal(PixelAt(before, 400, 300, 120), PixelAt(after, 400, 300, 120));
        });
    }

    [Fact]
    public void Overview_PaintsTrailOverride()
    {
        RunSta(() =>
        {
            EnsureThemeResources();
            var trail = CreateTrail();
            var overview = new OverviewView
            {
                Document = new AudioDocument(new float[48000], 48000, 1, 16, AudioFileKind.Wave, null),
                SeekTrailOverride = trail,
            };
            Layout(overview, 400, 40);
            overview.SetPlayheadFrame(24000);
            overview.UpdateLayout();

            var before = Render(overview, 400, 40);
            RecordForward(trail);
            overview.InvalidateVisual();
            overview.UpdateLayout();
            var after = Render(overview, 400, 40);

            Assert.NotEqual(PixelAt(before, 400, 190, 4), PixelAt(after, 400, 190, 4));
        });
    }

    [Fact]
    public void LayerMusicChecker_RecordsTrailWhilePlaying()
    {
        RunSta(() =>
        {
            EnsureThemeResources();
            var view = new LayerMusicCheckerView();
            var mixer = new LayerMusicMixer();
            mixer.Bind(
            [
                new AudioDocument(new float[48000], 48000, 1, 16, AudioFileKind.Wave, null),
                new AudioDocument(new float[48000], 48000, 1, 16, AudioFileKind.Wave, null),
            ]);
            view.BindMixer(mixer, ["A.wav", "B.wav"]);

            Assert.True(view.SetTrailRecording(true, 0));
            Assert.False(view.SetTrailRecording(true, 4800));
            Assert.Equal(2, view.SeekTrail.Samples.Count);

            Assert.True(view.SetTrailRecording(false, 0));
            Assert.Empty(view.SeekTrail.Samples);
        });
    }

    private static SeekPlaybackTrail CreateTrail() => new(() => 48000, () => 48000, () => 2000);

    private static void RecordForward(SeekPlaybackTrail trail)
    {
        trail.SetActive(true);
        for (var frame = 0; frame <= 24000; frame += 4800)
        {
            trail.Record(frame);
        }
    }

    private static void Layout(FrameworkElement element, double width, double height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
    }

    private static byte[] Render(Visual visual, int width, int height)
    {
        var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var pixels = new byte[width * height * 4];
        bmp.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    private static int PixelAt(byte[] pixels, int width, int x, int y) =>
        BitConverter.ToInt32(pixels, ((y * width) + x) * 4);

    private static void EnsureThemeResources()
    {
        if (Application.Current is null)
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        }

        var resources = Application.Current!.Resources;
        if (resources["PlayheadBrush"] is not null && resources["DbScaleForeBrush"] is not null)
        {
            return;
        }

        var assembly = Uri.EscapeDataString(typeof(WaveformView).Assembly.GetName().Name!);
        resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{assembly};component/Themes/UiColors.xaml", UriKind.Absolute),
        });
    }

    private static int CyanAt(byte[] pixels, int width, int x, int y)
    {
        var i = ((y * width) + x) * 4;
        var b = pixels[i];
        var g = pixels[i + 1];
        var r = pixels[i + 2];
        return b > 20 && g > 20 && r < 40 ? b + g : 0;
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }
}
