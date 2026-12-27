using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class WaveformMouseGuideTests
{
    [Fact]
    public void SelectionChanges_UpdateMouseGuideColorWithoutMovingPointer()
    {
        RunSta(() =>
        {
            EnsureThemeResources();
            var normal = Theme.Get("MouseGuideBrush");
            var onSelection = Theme.Get("MouseGuideOnSelectionBrush");
            Assert.NotEqual(normal, onSelection);

            var view = CreateSizedView(frameCount: 4000, width: 400, height: 120);
            var centerX = 200d;
            view.SetPointerXForTest(centerX);
            Assert.Equal(normal, GuideColor(view));

            // 全選択: マウスを動かさなくても反転色に変わる。
            view.SelectAll();
            Assert.Equal(onSelection, GuideColor(view));

            // 選択解除: マウスを動かさなくても通常色へ戻る。
            Assert.True(view.ClearSelection());
            Assert.Equal(normal, GuideColor(view));

            // ポインタを含む範囲を選択 → 反転色。
            view.SetSelection(new WaveSelection(1000, 3000));
            Assert.Equal(onSelection, GuideColor(view));

            // ポインタを含まない範囲へ変更 → 通常色。
            view.SetSelection(new WaveSelection(0, 500));
            Assert.Equal(normal, GuideColor(view));

            // キーボード拡張選択でポインタを含む範囲へ広げる → 反転色。
            view.SetKeyboardSelectAnchor(0);
            view.ExtendSelectionTo(3000);
            Assert.Equal(onSelection, GuideColor(view));
        });
    }

    [Fact]
    public void RefreshAppearance_UpdatesMouseGuideBrushWithoutMovingPointer()
    {
        RunSta(() =>
        {
            EnsureThemeResources();
            var resources = Application.Current!.Resources;
            var hasNormalOverride = resources.Contains("MouseGuideBrush");
            var prevNormal = hasNormalOverride ? resources["MouseGuideBrush"] : null;
            var hasSelectionOverride = resources.Contains("MouseGuideOnSelectionBrush");
            var prevSelection = hasSelectionOverride ? resources["MouseGuideOnSelectionBrush"] : null;

            try
            {
                var view = CreateSizedView(frameCount: 4000, width: 400, height: 120);
                view.SetPointerXForTest(200d);
                view.SelectAll();
                Assert.Equal(Theme.Get("MouseGuideOnSelectionBrush"), GuideColor(view));

                var updatedNormal = Color.FromArgb(0xFF, 0x11, 0x22, 0x33);
                var updatedOnSelection = Color.FromArgb(0xFF, 0x44, 0x55, 0x66);
                resources["MouseGuideBrush"] = Frozen(updatedNormal);
                resources["MouseGuideOnSelectionBrush"] = Frozen(updatedOnSelection);
                view.RefreshAppearance();
                Assert.Equal(updatedOnSelection, GuideColor(view));

                Assert.True(view.ClearSelection());
                Assert.Equal(updatedNormal, GuideColor(view));
            }
            finally
            {
                RestoreResource(resources, "MouseGuideBrush", hasNormalOverride, prevNormal);
                RestoreResource(resources, "MouseGuideOnSelectionBrush", hasSelectionOverride, prevSelection);
            }
        });
    }

    [Fact]
    public void LayerMusic_ShowsMouseGuide_AndUpdatesColorWithoutMovingPointer()
    {
        RunSta(() =>
        {
            EnsureThemeResources();
            var normal = Theme.Get("MouseGuideBrush");
            var onSelection = Theme.Get("MouseGuideOnSelectionBrush");
            Assert.NotEqual(normal, onSelection);

            var view = new LayerMusicCheckerView
            {
                Width = 520,
                Height = 240,
            };
            var docA = new AudioDocument(new float[4000], 48000, 1, 16, AudioFileKind.Wave, null);
            var docB = new AudioDocument(new float[4000], 48000, 1, 16, AudioFileKind.Wave, null);
            var mixer = new LayerMusicMixer();
            mixer.Bind([docA, docB]);
            view.BindMixer(mixer, ["A.wav", "B.wav"]);
            view.Measure(new Size(520, 240));
            view.Arrange(new Rect(0, 0, 520, 240));
            view.UpdateLayout();

            // 初期状態は非表示。
            Assert.Equal(Visibility.Collapsed, view.MouseGuideVisibilityForTest);

            // 波形列の中央にポインタを置くと表示され通常色。
            var centerX = view.WaveColumnActualWidth * 0.5;
            view.SetPointerXForTest(centerX);
            Assert.Equal(Visibility.Visible, view.MouseGuideVisibilityForTest);
            Assert.Equal(centerX, view.MouseGuideXForTest, 3);
            Assert.Equal(normal, Assert.IsType<SolidColorBrush>(view.MouseGuideFillForTest).Color);

            // 全選択: マウスを動かさなくても反転色に変わる。
            view.SelectAll();
            Assert.Equal(onSelection, Assert.IsType<SolidColorBrush>(view.MouseGuideFillForTest).Color);

            // 選択解除: マウスを動かさなくても通常色へ戻る。
            Assert.True(view.ClearSelection());
            Assert.Equal(normal, Assert.IsType<SolidColorBrush>(view.MouseGuideFillForTest).Color);

            // ポインタを含む範囲を選択 → 反転色。
            view.SetPreviewSelection(new WaveSelection(1000, 3000));
            Assert.Equal(onSelection, Assert.IsType<SolidColorBrush>(view.MouseGuideFillForTest).Color);

            // ポインタを含まない範囲へ変更 → 通常色。
            view.SetPreviewSelection(new WaveSelection(0, 500));
            Assert.Equal(normal, Assert.IsType<SolidColorBrush>(view.MouseGuideFillForTest).Color);

            // 表示範囲をズームして選択範囲をポインタ直下へ移動 → 反転色。
            view.SetVisibleRange(0, 1000);
            Assert.Equal(normal, Assert.IsType<SolidColorBrush>(view.MouseGuideFillForTest).Color);
            view.SetVisibleRange(0, 800);
            Assert.Equal(onSelection, Assert.IsType<SolidColorBrush>(view.MouseGuideFillForTest).Color);

            // ポインタが列の外へ出たら非表示。
            view.SetPointerXForTest(null);
            Assert.Equal(Visibility.Collapsed, view.MouseGuideVisibilityForTest);
        });
    }

    private static WaveformView CreateSizedView(int frameCount, double width, double height)
    {
        var view = new WaveformView
        {
            Document = new AudioDocument(new float[frameCount], 48000, 1, 16, AudioFileKind.Wave, null),
            Width = width,
            Height = height,
        };
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        view.UpdateLayout();
        return view;
    }

    private static Color GuideColor(WaveformView view) =>
        Assert.IsType<SolidColorBrush>(view.MouseGuideFillForTest).Color;

    private static void EnsureThemeResources()
    {
        if (Application.Current is null)
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        }

        var resources = Application.Current!.Resources;
        if (resources["MouseGuideBrush"] is not null
            && resources["MouseGuideOnSelectionBrush"] is not null
            && resources["DbScaleForeBrush"] is not null
            && resources["WavePreviewClipBrush"] is not null)
        {
            return;
        }

        var assembly = Uri.EscapeDataString(typeof(WaveformView).Assembly.GetName().Name!);
        resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{assembly};component/Themes/UiColors.xaml", UriKind.Absolute),
        });
    }

    private static void RestoreResource(ResourceDictionary resources, string key, bool hadOverride, object? previous)
    {
        if (hadOverride)
        {
            resources[key] = previous;
        }
        else
        {
            resources.Remove(key);
        }
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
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
