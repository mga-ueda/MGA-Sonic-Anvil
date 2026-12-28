using System.Windows;
using System.Windows.Media;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.Editing;

namespace MgaSonicAnvil.UI;

/// <summary>
/// F3 波形列全体に渡すシークヘッド／マーカー縦線。タイムレーン〜全レーンを 1 本でつなぐ。
/// </summary>
internal sealed class LayerMusicSpanOverlay : FrameworkElement
{
    private long _timelineFrames;
    private double _viewStart;
    private double _viewSpan;
    private IReadOnlyList<WaveMarker> _markers = [];
    private IReadOnlyList<WaveRegion> _regions = [];
    private HashSet<long> _selectedMarkerFrames = [];
    private HashSet<WaveSelection> _selectedRegions = [];
    private WaveSelection _selection = WaveSelection.Empty;
    private CrossfadeEditState? _crossfadeDraft;
    private double _playRatio;
    private double _headerHeight;
    private double _waveTop;
    private int _sampleRate;

    public LayerMusicSpanOverlay()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    /// <summary>タイムレーン（ヘッダ）の高さ。旗の下から線を始めるために使う。</summary>
    public double HeaderHeight
    {
        get => _headerHeight;
        set
        {
            if (Math.Abs(_headerHeight - value) < 0.01)
            {
                return;
            }

            _headerHeight = Math.Max(0, value);
            InvalidateVisual();
        }
    }

    /// <summary>レーン波形の上端。軌跡はエディタと同じく波形帯だけに描く。</summary>
    public double WaveTop
    {
        get => _waveTop;
        set
        {
            _waveTop = Math.Max(0, value);
            InvalidateVisual();
        }
    }

    public SeekPlaybackTrail? SeekTrail { get; set; }

    public void SetTimeline(long frames, int sampleRate)
    {
        _timelineFrames = Math.Max(0, frames);
        _sampleRate = Math.Max(0, sampleRate);
        if (_viewSpan <= 0)
        {
            _viewStart = 0;
            _viewSpan = _timelineFrames;
        }

        InvalidateVisual();
    }

    public void SetView(double viewStart, double viewSpanFrames)
    {
        var span = Math.Max(1d, _timelineFrames);
        var nextSpan = viewSpanFrames > 0
            ? Math.Clamp(viewSpanFrames, 1d, span)
            : span;
        // センターロックのオーバーハングを残す。
        if (Math.Abs(viewStart - _viewStart) < 1e-9 && Math.Abs(nextSpan - _viewSpan) < 1e-9)
        {
            return;
        }

        _viewStart = viewStart;
        _viewSpan = nextSpan;
        InvalidateVisual();
    }

    public void SetMarkers(IReadOnlyList<WaveMarker>? markers)
    {
        _markers = markers ?? [];
        InvalidateVisual();
    }

    public void SetRegions(IReadOnlyList<WaveRegion>? regions)
    {
        _regions = regions ?? [];
        InvalidateVisual();
    }

    public void SetSelectedMarkerFrames(IReadOnlyCollection<long>? frames)
    {
        _selectedMarkerFrames = frames is null || frames.Count == 0
            ? []
            : [.. frames];
        InvalidateVisual();
    }

    public void SetSelectedRegions(IReadOnlyCollection<WaveSelection>? regions)
    {
        _selectedRegions = regions is null || regions.Count == 0
            ? []
            : [.. regions];
        InvalidateVisual();
    }

    public void SetSelection(WaveSelection selection)
    {
        if (_selection.StartFrame == selection.StartFrame
            && _selection.EndFrame == selection.EndFrame
            && _selection.IsEmpty == selection.IsEmpty)
        {
            return;
        }

        _selection = selection;
        InvalidateVisual();
    }

    public double PlayRatio
    {
        get => _playRatio;
        set
        {
            var next = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
            if (Math.Abs(_playRatio - next) < 1e-9)
            {
                return;
            }

            _playRatio = next;
            InvalidateVisual();
        }
    }

    public void RefreshAppearance() => InvalidateVisual();

    public void SetCrossfadeDraft(CrossfadeEditState? draft)
    {
        _crossfadeDraft = draft;
        InvalidateVisual();
    }

    private double ResolvedViewSpan =>
        _viewSpan > 0 ? _viewSpan : Math.Max(1d, _timelineFrames);

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 2 || height < 2)
        {
            return;
        }

        var pixelsPerDip = UiDpi.Get(this).PixelsPerDip;
        var viewSpan = ResolvedViewSpan;
        // 選択の塗りは各レーン波形（WaveSelectionBack／WaveFill）側。ここはヘッド／マーカー／リージョン端。

        if (_timelineFrames > 0 && _regions.Count > 0 && viewSpan > 0)
        {
            var stem = WpfControlHelpers.FrozenHairline(Theme.Get("RegionTimelineBrush"), pixelsPerDip);
            var selectedStem = WpfControlHelpers.FrozenHairline(
                Theme.Get("MarkerSelectedBorderBrush"),
                pixelsPerDip);
            var flagBottom = Math.Min(_headerHeight, DesignMetrics.MarkerLaneRowHeight);
            var viewEnd = _viewStart + viewSpan;
            foreach (var region in _regions)
            {
                DrawRegionStem(dc, region.StartFrame, region.Range, viewEnd, width, viewSpan, flagBottom, height, stem, selectedStem);
                DrawRegionStem(dc, region.EndFrame, region.Range, viewEnd, width, viewSpan, flagBottom, height, stem, selectedStem);
            }
        }

        if (_timelineFrames > 0 && _markers.Count > 0 && viewSpan > 0)
        {
            var stem = WpfControlHelpers.FrozenHairline(Theme.Get("MarkerBrush"), pixelsPerDip);
            var selectedStem = WpfControlHelpers.FrozenHairline(
                Theme.Get("MarkerSelectedBorderBrush"),
                pixelsPerDip);
            var flagBottom = Math.Min(_headerHeight, DesignMetrics.MarkerLaneRowHeight);
            var viewEnd = _viewStart + viewSpan;
            foreach (var marker in _markers)
            {
                if (marker.Frame < 0 || marker.Frame > _timelineFrames)
                {
                    continue;
                }

                if (marker.Frame < _viewStart - 1 || marker.Frame > viewEnd + 1)
                {
                    continue;
                }

                var x = (marker.Frame - _viewStart) / viewSpan * width;
                var xs = WpfControlHelpers.SnapDeviceCenter(x, pixelsPerDip);
                // 旗の下辺付近から最下段まで 1 本（タイム目盛り帯の途切れを埋める）。
                var pen = _selectedMarkerFrames.Contains(marker.Frame) ? selectedStem : stem;
                dc.DrawLine(pen, new Point(xs, flagBottom), new Point(xs, height));
            }
        }

        if (_timelineFrames > 0 && viewSpan > 0 && _crossfadeDraft is { IsActive: true, LoopLength: > 0 } draft)
        {
            var flagBottom = Math.Min(_headerHeight, DesignMetrics.MarkerLaneRowHeight);
            var waveTop = Math.Min(_headerHeight, height);
            var sePen = new Pen(WpfControlHelpers.FrozenBrush(Theme.Get("PrimaryForeBrush")), 1.0);
            if (sePen.CanFreeze)
            {
                sePen.Freeze();
            }

            DrawVerticalCrossfadeStem(dc, draft.StartFrame, width, viewSpan, waveTop, height, pixelsPerDip, sePen);
            DrawVerticalCrossfadeStem(dc, draft.EndFrame, width, viewSpan, waveTop, height, pixelsPerDip, sePen);

            var postStem = WpfControlHelpers.FrozenHairline(Theme.Get("CrossfadePostBrush"), pixelsPerDip);
            var preStem = WpfControlHelpers.FrozenHairline(Theme.Get("CrossfadePreBrush"), pixelsPerDip);
            DrawVerticalCrossfadeStem(dc, draft.PostFlagFrame, width, viewSpan, flagBottom, height, pixelsPerDip, postStem);
            DrawVerticalCrossfadeStem(dc, draft.PreFlagFrame, width, viewSpan, flagBottom, height, pixelsPerDip, preStem);
        }

        if (_timelineFrames > 0 && viewSpan > 0)
        {
            var playFrame = _playRatio * _timelineFrames;
            var playX = (playFrame - _viewStart) / viewSpan * width;
            DrawSeekTrail(dc, width, height, viewSpan, playX);
            if (playX >= -2 && playX <= width + 2)
            {
                var playXs = WpfControlHelpers.SnapDeviceCenter(playX, pixelsPerDip);
                var play = new Pen(WpfControlHelpers.FrozenBrush(Theme.Get("PlayheadBrush")), 1.5);
                if (play.CanFreeze)
                {
                    play.Freeze();
                }

                dc.DrawLine(play, new Point(playXs, 0), new Point(playXs, height));
            }
        }

        _ = _selection;
    }

    private void DrawSeekTrail(DrawingContext dc, double width, double height, double viewSpan, double playX)
    {
        if (SeekTrail is not { IsActive: true } trail || height - _waveTop <= 1)
        {
            return;
        }

        trail.PruneAll();
        var band = new Rect(0, _waveTop, width, height - _waveTop);
        var fadeMs = SeekPlaybackTrailPaint.FadeMs(width, _sampleRate <= 0 ? 0 : viewSpan / _sampleRate);
        var color = Theme.Get("PlayheadBrush");
        var viewStart = _viewStart;
        double FrameToX(long frame) => (frame - viewStart) / viewSpan * width;
        SeekPlaybackTrailPaint.Draw(dc, band, playX, band.Left, trail.Samples, FrameToX, fadeMs, color);
        SeekPlaybackTrailPaint.DrawReverse(dc, band, playX, band.Right, trail.ReverseSamples, FrameToX, fadeMs, color);
    }

    private void DrawVerticalCrossfadeStem(
        DrawingContext dc,
        long frame,
        double width,
        double viewSpan,
        double top,
        double bottom,
        double pixelsPerDip,
        Pen pen)
    {
        var x = (frame - _viewStart) / viewSpan * width;
        if (x < -2 || x > width + 2)
        {
            return;
        }

        var xs = WpfControlHelpers.SnapDeviceCenter(x, pixelsPerDip);
        dc.DrawLine(pen, new Point(xs, top), new Point(xs, bottom));
    }

    private void DrawRegionStem(
        DrawingContext dc,
        long frame,
        WaveSelection range,
        double viewEnd,
        double width,
        double viewSpan,
        double flagBottom,
        double height,
        Pen stem,
        Pen selectedStem)
    {
        if (frame < 0 || frame > _timelineFrames)
        {
            return;
        }

        if (frame < _viewStart - 1 || frame > viewEnd + 1)
        {
            return;
        }

        var x = (frame - _viewStart) / viewSpan * width;
        var xs = WpfControlHelpers.SnapDeviceCenter(x, UiDpi.Get(this).PixelsPerDip);
        dc.DrawLine(
            _selectedRegions.Contains(range) ? selectedStem : stem,
            new Point(xs, flagBottom),
            new Point(xs, height));
    }
}
