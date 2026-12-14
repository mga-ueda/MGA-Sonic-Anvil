using System.Windows;
using System.Windows.Media;
using MgaSonicAnvil.Domain;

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
    private HashSet<long> _selectedMarkerFrames = [];
    private WaveSelection _selection = WaveSelection.Empty;
    private double _playRatio;
    private double _headerHeight;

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

    public void SetTimeline(long frames)
    {
        _timelineFrames = Math.Max(0, frames);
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

    public void SetSelectedMarkerFrames(IReadOnlyCollection<long>? frames)
    {
        _selectedMarkerFrames = frames is null || frames.Count == 0
            ? []
            : [.. frames];
        InvalidateVisual();
    }

    public void SetSelection(WaveSelection selection)
    {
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
        // 選択の塗りは各レーン波形（WaveSelectionBack／WaveFill）側。ここはヘッド／マーカーのみ。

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

        if (_timelineFrames > 0 && viewSpan > 0)
        {
            var playFrame = _playRatio * _timelineFrames;
            var playX = (playFrame - _viewStart) / viewSpan * width;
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
}
