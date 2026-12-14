namespace MgaSonicAnvil.Domain;

/// <summary>
/// F3 Interactive Music Checker の表示用キューミラー。
/// マーカー／サンプルループの正は持ち込み文書の History。ここは読取と波形選択だけを持つ。
/// </summary>
internal sealed class LayerMusicScratchCues
{
    private readonly List<WaveMarker> _markers = [];
    private WaveSelection _sampleLoop = WaveSelection.Empty;
    private WaveSelection _selection = WaveSelection.Empty;
    private long _timelineFrames;

    public IReadOnlyList<WaveMarker> Markers => _markers;

    public WaveSelection SampleLoop => _sampleLoop;

    public WaveSelection Selection => _selection;

    public long TimelineFrames => _timelineFrames;

    public bool HasMarkers => _markers.Count > 0;

    public bool HasSampleLoop => !_sampleLoop.IsEmpty;

    public void Reset(
        IReadOnlyList<WaveMarker>? sourceMarkers,
        WaveSelection sourceLoop,
        long timelineFrames)
    {
        _timelineFrames = Math.Max(0, timelineFrames);
        _markers.Clear();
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
    }

    public void Clear()
    {
        _markers.Clear();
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

    public WaveSelection DoubleClickSpanAt(long frame) =>
        DoubleClickSpanAt(frame, _timelineFrames, _sampleLoop, CueFrames());

    public long AdjacentMarkerFrame(long from, int direction) =>
        AdjacentInSorted(CueFrames(), from, direction, _timelineFrames);

    internal static WaveSelection DoubleClickSpanAt(
        long frame,
        long frameCount,
        WaveSelection loop,
        IReadOnlyList<long> cues)
    {
        if (frameCount <= 0)
        {
            return WaveSelection.Empty;
        }

        if (!loop.IsEmpty && frame >= loop.StartFrame && frame < loop.EndFrame)
        {
            return loop;
        }

        if (cues.Count == 0)
        {
            return new WaveSelection(0, frameCount);
        }

        // AudioDocument.DoubleClickSpanAt と同じ cue 区間決め。
        var index = BinarySearch(cues, frame);
        int left;
        int right;
        if (index >= 0)
        {
            left = index;
            right = index + 1;
        }
        else
        {
            right = ~index;
            left = right - 1;
        }

        var start = left < 0 ? 0 : cues[left];
        var end = right >= cues.Count ? frameCount : cues[right];
        return end <= start
            ? new WaveSelection(0, frameCount)
            : new WaveSelection(start, end);
    }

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
        var frames = new List<long>(_markers.Count);
        foreach (var marker in _markers)
        {
            frames.Add(marker.Frame);
        }

        return frames;
    }

    private static int BinarySearch(IReadOnlyList<long> cues, long frame)
    {
        var lo = 0;
        var hi = cues.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            var value = cues[mid];
            if (value == frame)
            {
                return mid;
            }

            if (value < frame)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return ~lo;
    }
}
