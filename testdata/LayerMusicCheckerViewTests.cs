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

    [Fact]
    public void TryNudgeSelectedTimeline_PreservesSelectionAcrossRepeatedMoves()
    {
        StaTestRunner.Run(() =>
        {
            var docA = new AudioDocument(new float[48000], 48000, 1, 16, AudioFileKind.Wave, sourcePath: null);
            var docB = new AudioDocument(new float[48000], 48000, 1, 16, AudioFileKind.Wave, sourcePath: null);
            Assert.True(docA.TryAddMarker(1000));
            Assert.True(docB.TryAddMarker(1000));

            var mixer = new LayerMusicMixer();
            mixer.Bind([docA, docB]);

            var view = new LayerMusicCheckerView();
            view.BindMixer(mixer, ["a.wav", "b.wav"]);
            view.ApplySelectedTimelineDelta = (origins, _, _, _, desired) =>
            {
                if (!docA.TryMoveMarkers(origins, desired, out var applied, markDirty: false))
                {
                    return 0;
                }

                docB.TryMoveMarkers(origins, applied, out long _, markDirty: false);
                return applied;
            };

            Assert.True(view.TrySelectTimelineAtPlayhead(1000, includePair: false));
            Assert.True(view.IsSelectedTimelineFrame(1000));

            Assert.True(view.TryNudgeSelectedTimeline(200, out var first));
            Assert.Equal(200, first);
            Assert.Contains(1200L, view.SelectedMarkerFrames);
            Assert.True(view.IsSelectedTimelineFrame(1200));

            // 選択が維持されているため、2 回目も続けて動かせる。
            Assert.True(view.TryNudgeSelectedTimeline(300, out var second));
            Assert.Equal(300, second);
            Assert.Contains(1500L, view.SelectedMarkerFrames);
            Assert.True(docA.HasMarkerAt(1500));
            Assert.True(docB.HasMarkerAt(1500));
        });
    }

    [Fact]
    public void WaveStrip_ZoomedIn_DrawsSamplePointDots()
    {
        StaTestRunner.Run(() =>
        {
            // 値が 0 の 10 サンプル。点々が出れば中央の 0 線より上下にドット分の幅が描かれる。
            var samples = new float[10];
            samples[5] = 0.5f;
            var doc = new AudioDocument(samples, 48000, 1, 16, AudioFileKind.Wave, sourcePath: null);
            var strip = new LayerMusicWaveStrip
            {
                Width = 400,
                Height = 100,
            };
            strip.SetDocument(doc, timelineFrames: 10);
            strip.SetView(0, 10);
            strip.Measure(new Size(400, 100));
            strip.Arrange(new Rect(0, 0, 400, 100));
            strip.UpdateLayout();

            // RenderTargetBitmap 経由で OnRender を走らせ、サンプル 0（x=0, y=50）周辺にドット半径分が出ているか確認。
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                400,
                100,
                96,
                96,
                System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(strip);

            var pixels = new int[400 * 100];
            rtb.CopyPixels(pixels, 400 * 4, 0);

            // サンプル 5 は x=200、y≈50-0.5*(100*0.44)=28 付近。ドット半径(3px)により (200, y-2) と (200, y+2) が塗られる。
            var x = 200;
            var nonEmpty = 0;
            for (var y = 0; y < 100; y++)
            {
                if (((uint)pixels[y * 400 + x] >> 24) > 0)
                {
                    nonEmpty++;
                }
            }

            // 0 線(1px) + 線(2px) だけでは 3px 程度。ドット(半径約3px → 直径約7px)があると 6px 以上塗られる。
            Assert.True(nonEmpty >= 6, $"サンプルポイントのドットが描かれていない (nonEmpty={nonEmpty})");
        });
    }

    [Fact]
    public void CycleSolo_AndClearSolo_UpdatesMixerExpandedSlotAndRaisesSlotStateChanged()
    {
        StaTestRunner.Run(() =>
        {
            var docA = new AudioDocument(new float[100], 48000, 1, 16, AudioFileKind.Wave, sourcePath: null);
            var docB = new AudioDocument(new float[100], 48000, 1, 16, AudioFileKind.Wave, sourcePath: null);
            var docC = new AudioDocument(new float[100], 48000, 1, 16, AudioFileKind.Wave, sourcePath: null);
            var mixer = new LayerMusicMixer();
            mixer.Bind([docA, docB, docC]);

            var view = new LayerMusicCheckerView { Width = 800, Height = 400 };
            view.BindMixer(mixer, ["a.wav", "b.wav", "c.wav"]);
            var events = 0;
            view.SlotStateChanged += (_, _) => events++;

            Assert.Equal(-1, view.ExpandedSlot);

            // Tab 順送りでスロット 0 → 1 → 2 の順にソロ＆拡大、次で解除＆均等へ戻る。
            // 初期状態はスロット 0 のみ MAX・他は MIN。スロット 2 はさらにミュート・OUT フェード中にして検証する。
            mixer.SetMute(2, true);
            view.FadeTo(2, 0f);

            view.CycleSolo(1);
            Assert.True(mixer.TryGetSlot(0, out _, out var f0, out _, out var m0, out var s0) && s0 && !m0);
            Assert.Equal(1f, f0, 5);
            Assert.True(mixer.TryGetSlot(1, out _, out var f1, out _, out _, out var s1) && !s1);
            Assert.Equal(0f, f1, 5);
            Assert.Equal(0, view.ExpandedSlot);
            Assert.Equal(1, events);

            var expanded = LayerMusicCheckerView.ResolveSlotRowLayout(true, 3, hasExpanded: true, isExpanded: true);
            var compact = LayerMusicCheckerView.ResolveSlotRowLayout(true, 3, hasExpanded: true, isExpanded: false);
            Assert.True(expanded.Height.IsStar && expanded.Height.Value > compact.Height.Value);
            Assert.True(double.IsPositiveInfinity(expanded.MaxHeight));
            Assert.Equal(DesignMetrics.LayerMusicCollapsedLaneHeight, compact.MaxHeight);

            // スロット 1 へ移ると MIN → MAX になり、スロット 0 は MAX のまま下がらない。
            view.CycleSolo(1);
            Assert.True(mixer.TryGetSlot(0, out _, out f0, out _, out _, out s0) && !s0);
            Assert.Equal(1f, f0, 5);
            Assert.True(mixer.TryGetSlot(1, out _, out f1, out _, out _, out s1) && s1);
            Assert.Equal(1f, f1, 5);
            Assert.Equal(1, view.ExpandedSlot);
            Assert.Equal(2, events);

            // スロット 2 へ移るとミュート解除＆OUT/MIN → MAX になり、他トラックも MAX のまま。
            view.CycleSolo(1);
            Assert.True(mixer.TryGetSlot(2, out _, out var f2, out _, out var m2, out var s2) && s2 && !m2);
            Assert.Equal(1f, f2, 5);
            Assert.Equal(2, view.ExpandedSlot);

            // 最後の次で全ソロ解除＆均等へ戻り、全トラックが聴こえる（MAX・非ミュート）状態。
            view.CycleSolo(1);
            Assert.False(mixer.HasAnySolo);
            Assert.Equal(-1, view.ExpandedSlot);
            for (var i = 0; i < 3; i++)
            {
                Assert.True(mixer.TryGetSlot(i, out _, out var fi, out _, out var mi, out var si));
                Assert.Equal(1f, fi, 5);
                Assert.False(mi);
                Assert.False(si);
            }

            // Shift+Tab 逆送りで末尾スロット 2 がソロ＆拡大され、ClearSolo で戻る。
            view.CycleSolo(-1);
            Assert.Equal(2, view.ExpandedSlot);

            view.ClearSolo();
            Assert.False(mixer.HasAnySolo);
            Assert.Equal(-1, view.ExpandedSlot);

            // 拡大中に新規バインドするとリセットされる。
            view.CycleSolo(1);
            Assert.Equal(0, view.ExpandedSlot);
            view.BindMixer(mixer, ["a.wav", "b.wav", "c.wav"], preserveView: false);
            Assert.Equal(-1, view.ExpandedSlot);
        });
    }

    [Fact]
    public void BindMixer_PreserveView_KeepsPreviewSelection()
    {
        StaTestRunner.Run(() =>
        {
            var docA = new AudioDocument(new float[48000], 48000, 1, 16, AudioFileKind.Wave, sourcePath: null);
            var docB = new AudioDocument(new float[48000], 48000, 1, 16, AudioFileKind.Wave, sourcePath: null);
            var mixer = new LayerMusicMixer();
            mixer.Bind([docA, docB]);

            var view = new LayerMusicCheckerView();
            view.BindMixer(mixer, ["a.wav", "b.wav"]);
            view.SetPreviewSelection(new WaveSelection(1000, 4000));
            Assert.Equal(new WaveSelection(1000, 4000), view.PreviewSelection);

            view.BindMixer(mixer, ["a.wav", "b.wav"], preserveView: true);
            Assert.Equal(new WaveSelection(1000, 4000), view.PreviewSelection);

            view.SetPreviewSelection(WaveSelection.Empty);
            Assert.True(view.PreviewSelection.IsEmpty);
        });
    }

    [Fact]
    public void WaveStrip_CompactMono_DrawsSingleCenteredLaneForStereoDocument()
    {
        StaTestRunner.Run(() =>
        {
            // ステレオ 100 フレーム、全サンプル 0（L/R の 0 線の位置で 1 段か 2 段か判定する）。
            var samples = new float[200];
            var doc = new AudioDocument(samples, 48000, 2, 16, AudioFileKind.Wave, sourcePath: null);
            var strip = new LayerMusicWaveStrip
            {
                Width = 200,
                Height = 32,
            };
            strip.SetDocument(doc, timelineFrames: 100);
            strip.SetView(0, 100);
            strip.SetCompactMono(true);
            Assert.True(strip.CompactMono);
            Assert.Equal(0d, strip.MinHeight);

            strip.Measure(new Size(200, 32));
            strip.Arrange(new Rect(0, 0, 200, 32));
            strip.UpdateLayout();

            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                200,
                32,
                96,
                96,
                System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(strip);

            var pixels = new int[200 * 32];
            rtb.CopyPixels(pixels, 200 * 4, 0);

            // 1 段表示なので中央 (y=16 付近) だけに線が描かれ、ステレオ時の上段 (y≈7)・下段 (y≈25) は空。
            Assert.True(((uint)pixels[16 * 200 + 100] >> 24) > 0);
            Assert.Equal(0u, (uint)pixels[7 * 200 + 100] >> 24);
            Assert.Equal(0u, (uint)pixels[25 * 200 + 100] >> 24);
        });
    }
}
