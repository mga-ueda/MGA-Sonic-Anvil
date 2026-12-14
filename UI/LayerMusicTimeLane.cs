using System.Globalization;
using System.Windows;
using System.Windows.Media;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

/// <summary>
/// F3 用のタイム／マーカー帯。エディタの時間ゲージ＋地点旗＋サンプルループ帯と同系。
/// </summary>
internal sealed class LayerMusicTimeLane : FrameworkElement
{
    private long _timelineFrames;
    private int _sampleRate = 48_000;
    private double _viewStart;
    private double _viewSpan;
    private IReadOnlyList<WaveMarker> _markers = [];
    private WaveSelection _sampleLoop = WaveSelection.Empty;
    private HashSet<long> _selectedMarkerFrames = [];
    private bool _loopStartSelected;
    private bool _loopEndSelected;

    public LayerMusicTimeLane()
    {
        Height = DesignMetrics.MarkerLaneRowHeight + DesignMetrics.RulerHeight;
        MinHeight = Height;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public void SetTimeline(long frames, int sampleRate)
    {
        _timelineFrames = Math.Max(0, frames);
        _sampleRate = Math.Max(1, sampleRate);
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

    public void SetCues(IReadOnlyList<WaveMarker>? markers, WaveSelection sampleLoop)
    {
        _markers = markers ?? [];
        _sampleLoop = sampleLoop.IsEmpty
            ? WaveSelection.Empty
            : sampleLoop.Clamp(_timelineFrames);
        InvalidateVisual();
    }

    public void SetSelectedTimeline(
        IReadOnlyCollection<long>? markerFrames,
        bool loopStartSelected,
        bool loopEndSelected)
    {
        _selectedMarkerFrames = markerFrames is null || markerFrames.Count == 0
            ? []
            : [.. markerFrames];
        _loopStartSelected = loopStartSelected;
        _loopEndSelected = loopEndSelected;
        InvalidateVisual();
    }

    public void RefreshAppearance() => InvalidateVisual();

    private double ResolvedViewSpan =>
        _viewSpan > 0 ? _viewSpan : Math.Max(1d, _timelineFrames);

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 2 || height < 2 || _timelineFrames <= 0 || _sampleRate <= 0)
        {
            return;
        }

        var markerH = DesignMetrics.MarkerLaneRowHeight;
        var timeH = Math.Max(1, height - markerH);
        var markerLane = new Rect(0, 0, width, markerH);
        var timeLane = new Rect(0, markerH, width, timeH);
        var viewSpan = ResolvedViewSpan;
        var pixelsPerDip = UiDpi.Get(this).PixelsPerDip;

        if (!_sampleLoop.IsEmpty
            && MarkerRolePaint.TryGetVisibleRangeRect(
                _sampleLoop,
                markerLane,
                _viewStart,
                viewSpan,
                out var loopBar))
        {
            var radius = DesignMetrics.ControlCornerRadius;
            dc.DrawRoundedRectangle(
                WpfControlHelpers.FrozenBrush(Theme.Get("SampleLoopTimelineBrush")),
                null,
                loopBar,
                radius,
                radius);
        }

        DrawLoopEdgeHandles(dc, markerLane, viewSpan, pixelsPerDip);
        DrawMarkers(dc, markerLane, viewSpan, pixelsPerDip);
        DrawTimeTicks(dc, timeLane, viewSpan, pixelsPerDip);
    }

    private void DrawLoopEdgeHandles(DrawingContext dc, Rect lane, double viewSpan, double pixelsPerDip)
    {
        if (_sampleLoop.IsEmpty || lane.Height < 2 || viewSpan <= 0)
        {
            return;
        }

        if (_loopStartSelected)
        {
            DrawSelectedEdgeTick(dc, lane, viewSpan, pixelsPerDip, _sampleLoop.StartFrame);
        }

        if (_loopEndSelected)
        {
            DrawSelectedEdgeTick(dc, lane, viewSpan, pixelsPerDip, _sampleLoop.EndFrame);
        }
    }

    private void DrawSelectedEdgeTick(
        DrawingContext dc,
        Rect lane,
        double viewSpan,
        double pixelsPerDip,
        long frame)
    {
        if (frame < _viewStart - 1 || frame > _viewStart + viewSpan + 1)
        {
            return;
        }

        var x = (frame - _viewStart) / viewSpan * lane.Width;
        var xs = WpfControlHelpers.SnapDeviceCenter(x, pixelsPerDip);
        var pen = WpfControlHelpers.FrozenHairline(Theme.Get("MarkerSelectedBorderBrush"), pixelsPerDip);
        dc.DrawLine(pen, new Point(xs, lane.Y), new Point(xs, lane.Bottom));
    }

    private void DrawMarkers(DrawingContext dc, Rect lane, double viewSpan, double pixelsPerDip)
    {
        if (_markers.Count == 0 || lane.Height < 2 || viewSpan <= 0)
        {
            return;
        }

        var color = Theme.Get("MarkerBrush");
        var selectedColor = Theme.Get("MarkerSelectedBorderBrush");
        var line = WpfControlHelpers.FrozenHairline(color, pixelsPerDip);
        var selectedLine = WpfControlHelpers.FrozenHairline(selectedColor, pixelsPerDip);
        var fill = WpfControlHelpers.FrozenBrush(color);
        var selectedFill = WpfControlHelpers.FrozenBrush(selectedColor);
        var selectedPen = new Pen(selectedFill, 1);
        if (selectedPen.CanFreeze)
        {
            selectedPen.Freeze();
        }

        var padX = 3.0;
        var radius = DesignMetrics.ControlCornerRadius;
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

            var x = (marker.Frame - _viewStart) / viewSpan * lane.Width;
            if (x < -24 || x > lane.Width + 24)
            {
                continue;
            }

            var selected = _selectedMarkerFrames.Contains(marker.Frame);
            var id = marker.Id.ToString(CultureInfo.InvariantCulture);
            // エディタと同じ MarkerLabelForeBrush（チャンネル色ではない）。
            var label = WpfControlHelpers.MonoRegularText(
                id,
                10,
                WpfControlHelpers.FrozenBrush(Theme.Get("MarkerLabelForeBrush")),
                pixelsPerDip);
            var boxW = Math.Ceiling(label.Width + padX * 2);
            // 末端のみ左向き（半分で折り返さない）。
            var growLeft = WaveformView.MarkerFlagGrowsLeft(marker.Frame, _timelineFrames);
            var left = growLeft ? x - boxW : x;
            var box = new Rect(left, lane.Y + 1, boxW, Math.Max(2, lane.Height - 2));
            var xs = WpfControlHelpers.SnapDeviceCenter(x, pixelsPerDip);
            var inset = WpfControlHelpers.DeviceHairline(pixelsPerDip) * 0.5;
            box = WaveformView.AlignFlagToStem(box, xs, growLeft, inset);
            var flag = WpfControlHelpers.FlagGeometry(box, radius, stemOnLeft: !growLeft);
            dc.DrawGeometry(selected ? selectedFill : fill, selected ? selectedPen : null, flag);
            dc.PushClip(flag);
            dc.DrawText(
                label,
                new Point(box.X + padX, box.Y + Math.Max(0, (box.Height - label.Height) * 0.5)));
            dc.Pop();
            // 縦線本体は LayerMusicSpanOverlay がタイム〜全レーンを 1 本で描く。
            // 旗とオーバーレイの継ぎ目だけ、旗下辺からマーカー帯下端まで短く足す。
            dc.DrawLine(
                selected ? selectedLine : line,
                new Point(xs, box.Bottom),
                new Point(xs, lane.Bottom));
        }
    }

    private void DrawTimeTicks(DrawingContext dc, Rect lane, double viewSpanFrames, double pixelsPerDip)
    {
        var seconds = viewSpanFrames / _sampleRate;
        var startSec = _viewStart / _sampleRate;
        var step = WaveformView.NiceTimeStep(seconds);
        var minGap = 72.0;
        var spacingPx = seconds <= 0 ? 0 : step / seconds * lane.Width;
        var fore = WpfControlHelpers.FrozenBrush(Theme.Get("MutedForeBrush"));
        const double fontSize = 10;
        if (spacingPx > 0)
        {
            var sample = new FormattedText(
                UiStrings.FormatDuration(seconds),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                WpfControlHelpers.MonoTypeface,
                fontSize,
                fore,
                pixelsPerDip);
            var required = sample.Width + 3 + minGap;
            if (spacingPx < required)
            {
                step *= WaveformView.NiceMultiplier((int)Math.Ceiling(required / spacingPx));
            }
        }

        var tick = new Pen(WpfControlHelpers.FrozenBrush(Theme.Get("DbScaleForeBrush")), 1);
        if (tick.CanFreeze)
        {
            tick.Freeze();
        }

        const double tickInset = 5;
        var first = Math.Floor(startSec / step) * step;
        for (var t = first; t <= startSec + seconds + step * 0.5; t += step)
        {
            if (t < -1e-9)
            {
                continue;
            }

            var x = seconds <= 0 ? 0 : (t - startSec) / seconds * lane.Width;
            if (x < -1 || x > lane.Width + 1)
            {
                continue;
            }

            dc.DrawLine(
                tick,
                new Point(lane.X + x + 0.5, lane.Bottom - tickInset),
                new Point(lane.X + x + 0.5, lane.Bottom - Math.Min(1, tickInset)));

            var label = new FormattedText(
                UiStrings.FormatDuration(Math.Max(0, t)),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                WpfControlHelpers.MonoTypeface,
                fontSize,
                fore,
                pixelsPerDip);
            var lx = lane.X + x + 3;
            if (lx >= lane.Right || lx + label.Width <= lane.X)
            {
                continue;
            }

            var ly = lane.Y + Math.Max(1, (lane.Height - label.Height) * 0.5);
            dc.DrawText(label, new Point(lx, ly));
        }
    }
}
