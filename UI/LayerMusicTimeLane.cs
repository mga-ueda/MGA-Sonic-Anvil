using System.Globalization;
using System.Windows;
using System.Windows.Media;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.Editing;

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
    private IReadOnlyList<WaveRegion> _regions = [];
    private WaveSelection _sampleLoop = WaveSelection.Empty;
    private HashSet<long> _selectedMarkerFrames = [];
    private HashSet<WaveSelection> _selectedRegions = [];
    private bool _loopStartSelected;
    private bool _loopEndSelected;
    private long _commentEditFrame = -1;
    private readonly List<Rect> _flagBoxes = [];
    private CrossfadeEditState? _crossfadeDraft;
    private readonly List<(WaveformView.CrossfadeDragPart Part, Rect Box)> _crossfadeFlags = [];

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

    public void SetCues(
        IReadOnlyList<WaveMarker>? markers,
        WaveSelection sampleLoop,
        IReadOnlyList<WaveRegion>? regions = null)
    {
        _markers = markers ?? [];
        _regions = regions ?? [];
        _sampleLoop = sampleLoop.IsEmpty
            ? WaveSelection.Empty
            : sampleLoop.Clamp(_timelineFrames);
        InvalidateVisual();
    }

    public void SetSelectedTimeline(
        IReadOnlyCollection<long>? markerFrames,
        bool loopStartSelected,
        bool loopEndSelected,
        IReadOnlyCollection<WaveSelection>? selectedRegions = null)
    {
        _selectedMarkerFrames = markerFrames is null || markerFrames.Count == 0
            ? []
            : [.. markerFrames];
        _selectedRegions = selectedRegions is null || selectedRegions.Count == 0
            ? []
            : [.. selectedRegions];
        _loopStartSelected = loopStartSelected;
        _loopEndSelected = loopEndSelected;
        InvalidateVisual();
    }

    public void RefreshAppearance() => InvalidateVisual();

    public void SetCrossfadeDraft(CrossfadeEditState? draft)
    {
        _crossfadeDraft = draft;
        if (draft is not { IsActive: true })
        {
            _crossfadeFlags.Clear();
        }

        InvalidateVisual();
    }

    internal bool TryHitCrossfadeFlag(Point pos, out WaveformView.CrossfadeDragPart part)
    {
        for (var i = _crossfadeFlags.Count - 1; i >= 0; i--)
        {
            var hit = _crossfadeFlags[i];
            if (hit.Box.Contains(pos))
            {
                part = hit.Part;
                return true;
            }
        }

        part = WaveformView.CrossfadeDragPart.None;
        return false;
    }

    /// <summary>コメント編集中のフレーム。ラベル二重表示を避ける。</summary>
    public void SetCommentEditFrame(long frame)
    {
        if (_commentEditFrame == frame)
        {
            return;
        }

        _commentEditFrame = frame;
        InvalidateVisual();
    }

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

        var radius = DesignMetrics.ControlCornerRadius;
        foreach (var region in _regions)
        {
            if (!MarkerRolePaint.TryGetVisibleRangeRect(
                    region.Range,
                    markerLane,
                    _viewStart,
                    viewSpan,
                    out var regionBar))
            {
                continue;
            }

            dc.DrawRoundedRectangle(
                WpfControlHelpers.FrozenBrush(Theme.Get("RegionTimelineBrush")),
                null,
                regionBar,
                radius,
                radius);
        }

        _flagBoxes.Clear();
        DrawRegionFlags(dc, markerLane, viewSpan, pixelsPerDip);
        DrawMarkers(dc, markerLane, viewSpan, pixelsPerDip);
        DrawCrossfadeFlags(dc, markerLane, viewSpan, pixelsPerDip);
        DrawSampleLoopBar(dc, timeLane, viewSpan);
        DrawTimeTicks(dc, timeLane, viewSpan, pixelsPerDip);
    }

    private void DrawCrossfadeFlags(DrawingContext dc, Rect lane, double viewSpan, double pixelsPerDip)
    {
        _crossfadeFlags.Clear();
        var draft = _crossfadeDraft;
        if (draft is not { IsActive: true } || draft.LoopLength <= 0 || lane.Height <= 1 || viewSpan <= 0)
        {
            return;
        }

        var typeface = new Typeface("Segoe UI");
        var whiteText = WpfControlHelpers.FrozenBrush(Theme.Get("ChannelLabelOnTintForeBrush"));
        var preColor = Theme.Get("CrossfadePreBrush");
        var postColor = Theme.Get("CrossfadePostBrush");
        var radius = DesignMetrics.ControlCornerRadius;
        const double padX = 4;

        void DrawFlag(
            long frame,
            string label,
            bool growLeft,
            Color flagColor,
            WaveformView.CrossfadeDragPart part)
        {
            var x = (frame - _viewStart) / viewSpan * lane.Width;
            if (x < -24 || x > lane.Width + 24)
            {
                return;
            }

            var text = new FormattedText(
                label,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                10,
                whiteText,
                pixelsPerDip);
            var boxW = Math.Ceiling(text.Width + padX * 2);
            var left = growLeft ? x - boxW : x;
            var box = WaveformView.FullFlagRect(left, boxW, lane.Height);
            var xs = WpfControlHelpers.SnapDeviceCenter(x, pixelsPerDip);
            var inset = WpfControlHelpers.DeviceHairline(pixelsPerDip) * 0.5;
            box = WaveformView.AlignFlagToStem(box, xs, growLeft, inset);
            _crossfadeFlags.Add((part, box));
            var geo = WpfControlHelpers.FlagGeometry(box, radius, stemOnLeft: !growLeft);
            var fill = WpfControlHelpers.FrozenBrush(flagColor);
            var stem = WpfControlHelpers.FrozenHairline(flagColor, pixelsPerDip);
            dc.DrawGeometry(fill, null, geo);
            dc.PushClip(geo);
            dc.DrawText(
                text,
                new Point(box.X + padX, box.Y + Math.Max(0, (box.Height - text.Height) * 0.5)));
            dc.Pop();
            dc.DrawLine(stem, new Point(xs, box.Bottom), new Point(xs, lane.Bottom));
        }

        // Post を先・Pre を後に描き、重なり時は Pre が手前（エディタと同じ）。
        DrawFlag(
            draft.PostFlagFrame,
            UiStrings.CrossfadeMarkerPost,
            growLeft: false,
            postColor,
            WaveformView.CrossfadeDragPart.PostCrossfade);
        DrawFlag(
            draft.PreFlagFrame,
            UiStrings.CrossfadeMarkerPre,
            growLeft: true,
            preColor,
            WaveformView.CrossfadeDragPart.PreCrossfade);
    }

    /// <summary>エディタの時間ゲージと同じく、ルーラー上のループ帯と端ハンドル。</summary>
    private void DrawSampleLoopBar(DrawingContext dc, Rect lane, double viewSpan)
    {
        if (!TryGetLoopBarRects(lane, viewSpan, out var bar, out var startHandle, out var endHandle))
        {
            return;
        }

        WaveformView.DrawSampleLoopBarChrome(
            dc,
            bar,
            startHandle,
            endHandle,
            _loopStartSelected,
            _loopEndSelected,
            DesignMetrics.ControlCornerRadius);
    }

    internal bool TryHitSampleLoopHandle(
        Point pos,
        double width,
        double height,
        double viewSpan,
        out bool loopStart)
    {
        loopStart = false;
        var markerH = DesignMetrics.MarkerLaneRowHeight;
        if (pos.Y < markerH || pos.Y > height)
        {
            return false;
        }

        var lane = new Rect(0, markerH, width, Math.Max(1, height - markerH));
        if (!TryGetLoopBarRects(lane, viewSpan, out _, out var startHandle, out var endHandle))
        {
            return false;
        }

        return WaveformView.TryHitLoopHandle(pos, startHandle, endHandle, out loopStart);
    }

    private bool TryGetLoopBarRects(
        Rect lane,
        double viewSpan,
        out Rect bar,
        out Rect startHandle,
        out Rect endHandle) =>
        WaveformView.TryGetLoopBarRects(
            _sampleLoop,
            lane,
            _viewStart,
            viewSpan,
            out bar,
            out startHandle,
            out endHandle);

    private void DrawRegionFlags(DrawingContext dc, Rect lane, double viewSpan, double pixelsPerDip)
    {
        if (_regions.Count == 0 || lane.Height < 2 || viewSpan <= 0)
        {
            return;
        }

        var color = Theme.Get("RegionTimelineBrush");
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
        var split = _markers.Count > 0;
        for (var pass = 0; pass < 2; pass++)
        {
            var endPass = pass == 0;
            foreach (var region in _regions)
            {
                var frame = endPass ? region.EndFrame : region.StartFrame;
                if (!TryRegionFlagBox(lane, viewSpan, pixelsPerDip, region, frame, padX, split, out var box, out var xs))
                {
                    continue;
                }

                var selected = _selectedRegions.Contains(region.Range);
                var id = RegionNumber(region).ToString(CultureInfo.InvariantCulture);
                var label = WpfControlHelpers.MonoRegularText(
                    id,
                    10,
                    WpfControlHelpers.FrozenBrush(Theme.Get("MarkerLabelForeBrush")),
                    pixelsPerDip);
                var flag = WpfControlHelpers.FlagGeometry(box, radius, stemOnLeft: frame == region.StartFrame);
                dc.DrawGeometry(selected ? selectedFill : fill, selected ? selectedPen : null, flag);
                dc.PushClip(flag);
                dc.DrawText(
                    label,
                    new Point(box.X + padX, box.Y + Math.Max(0, (box.Height - label.Height) * 0.5)));
                dc.Pop();
                dc.DrawLine(
                    selected ? selectedLine : line,
                    new Point(xs, box.Bottom),
                    new Point(xs, lane.Bottom));
                _flagBoxes.Add(box);

                // 開始旗の右にリージョン名（エディタと同じ）。
                if (!endPass
                    && !string.IsNullOrEmpty(region.Name))
                {
                    DrawCueLabel(
                        dc,
                        lane,
                        box,
                        growLeft: false,
                        region.Name,
                        selected,
                        pixelsPerDip);
                }
            }
        }
    }

    internal bool TryHitRegionFlag(Point pos, double width, double viewSpan, out WaveRegion region)
    {
        region = WaveRegion.Empty;
        if (_regions.Count == 0 || width < 2 || viewSpan <= 0)
        {
            return false;
        }

        var markerH = DesignMetrics.MarkerLaneRowHeight;
        if (pos.Y < 0 || pos.Y > markerH)
        {
            return false;
        }

        var lane = new Rect(0, 0, width, markerH);
        var pixelsPerDip = UiDpi.Get(this).PixelsPerDip;
        var split = _markers.Count > 0;
        for (var i = _regions.Count - 1; i >= 0; i--)
        {
            var item = _regions[i];
            if (TryRegionFlagBox(lane, viewSpan, pixelsPerDip, item, item.StartFrame, 3.0, split, out var startBox, out _)
                && startBox.Contains(pos))
            {
                region = item;
                return true;
            }

            if (TryRegionFlagBox(lane, viewSpan, pixelsPerDip, item, item.EndFrame, 3.0, split, out var endBox, out _)
                && endBox.Contains(pos))
            {
                region = item;
                return true;
            }
        }

        return false;
    }

    private int RegionNumber(WaveRegion region)
    {
        var number = 0;
        foreach (var item in _regions)
        {
            number++;
            if (item.Range == region.Range)
            {
                return number;
            }
        }

        return 0;
    }

    private bool TryRegionFlagBox(
        Rect lane,
        double viewSpan,
        double pixelsPerDip,
        WaveRegion region,
        long frame,
        double padX,
        bool split,
        out Rect box,
        out double xs)
    {
        box = default;
        xs = 0;
        if (frame < 0 || frame > _timelineFrames)
        {
            return false;
        }

        if (frame < _viewStart - 1 || frame > _viewStart + viewSpan + 1)
        {
            return false;
        }

        var x = (frame - _viewStart) / viewSpan * lane.Width;
        if (x < -24 || x > lane.Width + 24)
        {
            return false;
        }

        var id = RegionNumber(region).ToString(CultureInfo.InvariantCulture);
        var label = WpfControlHelpers.MonoRegularText(
            id,
            10,
            WpfControlHelpers.FrozenBrush(Theme.Get("MarkerLabelForeBrush")),
            pixelsPerDip);
        var boxW = Math.Ceiling(label.Width + padX * 2);
        var growLeft = frame != region.StartFrame;
        xs = WpfControlHelpers.SnapDeviceCenter(x, pixelsPerDip);
        var inset = WpfControlHelpers.DeviceHairline(pixelsPerDip) * 0.5;
        box = WaveformView.LaneFlagRect(growLeft ? x - boxW : x, boxW, lane.Height, split, top: true);
        box = WaveformView.AlignFlagToStem(box, xs, growLeft, inset);
        return true;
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
        var split = _regions.Count > 0;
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
            var xs = WpfControlHelpers.SnapDeviceCenter(x, pixelsPerDip);
            var inset = WpfControlHelpers.DeviceHairline(pixelsPerDip) * 0.5;
            var box = WaveformView.LaneFlagRect(left, boxW, lane.Height, split, top: false);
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
            _flagBoxes.Add(box);

            if (marker.Frame == _commentEditFrame
                || string.IsNullOrEmpty(marker.Comment))
            {
                continue;
            }

            DrawCueLabel(
                dc,
                lane,
                box,
                growLeft,
                marker.Comment,
                selected,
                pixelsPerDip);
        }
    }

    private void DrawCueLabel(
        DrawingContext dc,
        Rect lane,
        Rect flagBox,
        bool growLeft,
        string text,
        bool selected,
        double pixelsPerDip)
    {
        var label = new FormattedText(
            MarkerRolePaint.TruncateComment(text),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            10,
            WpfControlHelpers.FrozenBrush(Theme.Get(MarkerRolePaint.CommentForeBrushKey(selected))),
            pixelsPerDip);
        const double gap = 2;
        var x = growLeft
            ? flagBox.X - gap - label.Width
            : flagBox.Right + gap;
        var y = flagBox.Y + Math.Max(0, (flagBox.Height - label.Height) * 0.5);
        var visible = growLeft
            ? x + label.Width > lane.X && x < lane.Right
            : x + label.Width <= lane.Right && x >= lane.X;
        if (!visible || TextOverlapsFlag(x, label.Width, y, label.Height, flagBox))
        {
            return;
        }

        dc.DrawText(label, new Point(x, y));
    }

    private bool TextOverlapsFlag(double x, double width, double y, double height, Rect except)
    {
        var text = new Rect(x, y, width, height);
        foreach (var box in _flagBoxes)
        {
            if (box != except && box.IntersectsWith(text))
            {
                return true;
            }
        }

        return false;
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

        var hasLoop = !_sampleLoop.IsEmpty;
        var loopX0 = hasLoop ? FrameToLaneX(_sampleLoop.StartFrame, lane, viewSpanFrames) : 0;
        var loopX1 = hasLoop ? FrameToLaneX(_sampleLoop.EndFrame, lane, viewSpanFrames) : 0;
        var loopFore = WpfControlHelpers.FrozenBrush(Theme.Get("SampleLoopTimeLabelForeBrush"));

        const double tickInset = 5;
        var first = Math.Floor(startSec / step) * step;
        dc.PushClip(new RectangleGeometry(lane));
        try
        {
            for (var t = first; t <= startSec + seconds + step * 0.5; t += step)
            {
                if (t < -1e-9)
                {
                    continue;
                }

                var x = seconds <= 0 ? 0 : (t - startSec) / seconds * lane.Width;
                var text = UiStrings.FormatDuration(Math.Max(0, t));
                var muted = new FormattedText(
                    text,
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    WpfControlHelpers.MonoTypeface,
                    fontSize,
                    fore,
                    pixelsPerDip);
                var onLoop = hasLoop
                    ? new FormattedText(
                        text,
                        CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight,
                        WpfControlHelpers.MonoTypeface,
                        fontSize,
                        loopFore,
                        pixelsPerDip)
                    : muted;
                WaveformView.DrawTimeLaneTickAndLabel(
                    dc,
                    lane,
                    lane.X + x + 0.5,
                    drawTick: x >= -1 && x <= lane.Width + 1,
                    muted,
                    onLoop,
                    onLoop,
                    WaveformView.TimeLabelOrigin(lane.X + x, lane, muted),
                    tick,
                    tickInset,
                    hasLoop ? (loopX0, loopX1) : null);
            }
        }
        finally
        {
            dc.Pop();
        }
    }

    private double FrameToLaneX(long frame, Rect lane, double viewSpan)
    {
        if (viewSpan <= 0)
        {
            return lane.X;
        }

        return lane.X + ((frame - _viewStart) / viewSpan) * lane.Width;
    }
}
