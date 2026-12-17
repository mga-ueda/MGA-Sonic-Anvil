namespace MgaSonicAnvil.Domain;

/// <summary>
/// F3 Interactive Music Checker の表示用キューミラー。
/// マーカー／サンプルループの正は持ち込み文書の History。ここは読取と波形選択だけを持つ。
/// </summary>
internal sealed class LayerMusicScratchCues
{
    private readonly List<WaveMarker> _markers = [];
    private readonly List<WaveRegion> _regions = [];
    private WaveSelection _sampleLoop = WaveSelection.Empty;
    private WaveSelection _selection = WaveSelection.Empty;
    private long _timelineFrames;

    public IReadOnlyList<WaveMarker> Markers => _markers;

    public IReadOnlyList<WaveRegion> Regions => _regions;

    public WaveSelection SampleLoop => _sampleLoop;

    public WaveSelection Selection => _selection;

    public long TimelineFrames => _timelineFrames;

    public bool HasMarkers => _markers.Count > 0;

    public bool HasRegions => _regions.Count > 0;

    public bool HasSampleLoop => !_sampleLoop.IsEmpty;

    public void Reset(
        IReadOnlyList<WaveMarker>? sourceMarkers,
        WaveSelection sourceLoop,
        long timelineFrames,
        IReadOnlyList<WaveRegion>? sourceRegions = null)
    {
        _timelineFrames = Math.Max(0, timelineFrames);
        _markers.Clear();
        _regions.Clear();
        _sampleLoop = WaveSelection.Empty;
        _selection = WaveSelection.Empty;
        if (_timelineFrames <= 0)
        {
            return;
        }

        if (sourceMarkers is not null)
        {
            foreach (var marker in sourceMarkers)
            {
                if (marker.Frame < 0 || marker.Frame > _timelineFrames)
                {
                    continue;
                }

                _markers.Add(marker);
            }

            _markers.Sort((a, b) => a.Frame.CompareTo(b.Frame));
        }

        if (!sourceLoop.IsEmpty)
        {
            _sampleLoop = sourceLoop.Clamp(_timelineFrames);
        }

        if (sourceRegions is not null)
        {
            foreach (var region in sourceRegions)
            {
                var clamped = region.Clamp(_timelineFrames);
                if (!clamped.IsEmpty)
                {
                    _regions.Add(clamped);
                }
            }

            _regions.Sort(static (a, b) =>
            {
                var byStart = a.StartFrame.CompareTo(b.StartFrame);
                return byStart != 0 ? byStart : a.EndFrame.CompareTo(b.EndFrame);
            });
        }
    }

    public void Clear()
    {
        _markers.Clear();
        _regions.Clear();
        _sampleLoop = WaveSelection.Empty;
        _selection = WaveSelection.Empty;
        _timelineFrames = 0;
    }

    public void SetSelection(WaveSelection range)
    {
        _selection = range.IsEmpty ? WaveSelection.Empty : range.Clamp(_timelineFrames);
    }

    public void ClearSelection() => _selection = WaveSelection.Empty;

    public void SelectAll()
    {
        _selection = _timelineFrames <= 0
            ? WaveSelection.Empty
            : new WaveSelection(0, _timelineFrames);
    }

    public void ExtendSelectionTo(long fromAnchor, long toFrame)
    {
        if (_timelineFrames <= 0)
        {
            return;
        }

        _selection = WaveSelection.FromPoints(
            Math.Clamp(fromAnchor, 0, _timelineFrames),
            Math.Clamp(toFrame, 0, _timelineFrames));
    }

    public bool HasMarkerAt(long frame)
    {
        foreach (var marker in _markers)
        {
            if (marker.Frame == frame)
            {
                return true;
            }
        }

        return false;
    }

    public bool HasRegion(WaveSelection range)
    {
        foreach (var region in _regions)
        {
            if (region.Range == range)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>再生ヘッド／クリック位置を含むリージョン。重なるときは先頭から最初の1本。</summary>
    public WaveSelection RegionAt(long frame)
    {
        foreach (var region in _regions)
        {
            if (frame >= region.StartFrame && frame <= region.EndFrame)
            {
                return region.Range;
            }
        }

        return WaveSelection.Empty;
    }

    public WaveSelection DoubleClickSpanAt(long frame) =>
        TimelineDoubleClick.SpanAt(frame, _timelineFrames, _sampleLoop, CueFrames(), _regions);

    public long AdjacentMarkerFrame(long from, int direction) =>
        AdjacentInSorted(CueFrames(), from, direction, _timelineFrames);

    internal static WaveSelection DoubleClickSpanAt(
        long frame,
        long frameCount,
        WaveSelection loop,
        IReadOnlyList<long> cues) =>
        TimelineDoubleClick.SpanAt(frame, frameCount, loop, cues);

    internal static long AdjacentInSorted(
        IReadOnlyList<long> cues,
        long from,
        int direction,
        long frameCount)
    {
        if (cues.Count == 0)
        {
            return direction < 0 ? 0 : Math.Max(0, frameCount);
        }

        if (direction > 0)
        {
            foreach (var cue in cues)
            {
                if (cue > from)
                {
                    return cue;
                }
            }

            return Math.Max(0, frameCount);
        }

        for (var i = cues.Count - 1; i >= 0; i--)
        {
            if (cues[i] < from)
            {
                return cues[i];
            }
        }

        return 0;
    }

    private List<long> CueFrames()
    {
        var extras = new List<long>(4 + (_regions.Count * 2));
        AddRangeBounds(extras, _sampleLoop);
        foreach (var region in _regions)
        {
            AddRangeBounds(extras, region.Range);
        }

        var frames = new List<long>(_markers.Count);
        foreach (var marker in _markers)
        {
            frames.Add(marker.Frame);
        }

        if (extras.Count == 0)
        {
            return frames;
        }

        var points = new List<long>(frames.Count + extras.Count);
        points.AddRange(frames);
        foreach (var frame in extras)
        {
            if (!points.Contains(frame))
            {
                points.Add(frame);
            }
        }

        points.Sort();
        return points;
    }

    private void AddRangeBounds(List<long> frames, WaveSelection range)
    {
        if (range.IsEmpty)
        {
            return;
        }

        var start = Math.Clamp(range.StartFrame, 0, _timelineFrames);
        var end = Math.Clamp(range.EndFrame, 0, _timelineFrames);
        frames.Add(start);
        if (end != start)
        {
            frames.Add(end);
        }
    }

}
