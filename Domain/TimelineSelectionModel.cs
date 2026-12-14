namespace MgaSonicAnvil.Domain;

/// <summary>
/// マーカー／サンプルループ端の選択状態。エディタ波形と F3 ホストで共有する薄いモデル。
/// </summary>
internal sealed class TimelineSelectionModel
{
    private readonly HashSet<long> _markers = [];
    private long? _anchor;
    private bool _loopStart;
    private bool _loopEnd;

    public bool HasSelectedMarkers => _markers.Count > 0;

    public bool HasSelectedTimelineItems =>
        HasSelectedMarkers || _loopStart || _loopEnd;

    public IReadOnlyCollection<long> SelectedMarkerFrames => _markers;

    public bool LoopStartSelected
    {
        get => _loopStart;
        set => _loopStart = value;
    }

    public bool LoopEndSelected
    {
        get => _loopEnd;
        set => _loopEnd = value;
    }

    public long? Anchor => _anchor;

    public bool ContainsMarker(long frame) => _markers.Contains(frame);

    public bool AddMarker(long frame) => _markers.Add(frame);

    public bool RemoveMarker(long frame) => _markers.Remove(frame);

    public int RemoveWhere(Predicate<long> match) => _markers.RemoveWhere(match);

    public void SetAnchor(long? anchor) => _anchor = anchor;

    /// <summary>マーカーとアンカーだけをクリアする。ループ端の選択状態は維持する。</summary>
    public void ClearMarkersOnly()
    {
        _markers.Clear();
        _anchor = null;
    }

    public bool Clear()
    {
        if (!HasSelectedTimelineItems)
        {
            return false;
        }

        _markers.Clear();
        _loopStart = false;
        _loopEnd = false;
        _anchor = null;
        return true;
    }

    public void Prune(Func<long, bool> hasMarker, bool hasLoop)
    {
        _markers.RemoveWhere(frame => !hasMarker(frame));
        if (!hasLoop)
        {
            _loopStart = false;
            _loopEnd = false;
        }

        if (_anchor is long anchor
            && !_markers.Contains(anchor)
            && !IsSelectedLoopFrame(anchor, hasLoop ? anchor : -1, hasLoop ? anchor : -1))
        {
            // ループ端アンカーは別途維持。マーカーだけ消えたとき null へ。
            if (!_loopStart && !_loopEnd)
            {
                _anchor = null;
            }
        }
    }

    public void Prune(Func<long, bool> hasMarker, WaveSelection loop)
    {
        _markers.RemoveWhere(frame => !hasMarker(frame));
        if (loop.IsEmpty)
        {
            _loopStart = false;
            _loopEnd = false;
        }

        if (_anchor is long anchor
            && !_markers.Contains(anchor)
            && !((_loopStart && loop.StartFrame == anchor) || (_loopEnd && loop.EndFrame == anchor)))
        {
            _anchor = null;
        }
    }

    public bool TrySelectAtPlayhead(
        long playhead,
        bool includePair,
        IEnumerable<WaveMarker> markers,
        WaveSelection loop)
    {
        var selected = new List<long>();
        long? previous = null;
        foreach (var marker in markers)
        {
            if (marker.Frame < playhead)
            {
                previous = marker.Frame;
                continue;
            }

            if (marker.Frame == playhead)
            {
                selected.Add(playhead);
                if (includePair && previous is long prev)
                {
                    selected.Insert(0, prev);
                }
            }

            break;
        }

        var loopStart = !loop.IsEmpty && loop.StartFrame == playhead;
        var loopEnd = !loop.IsEmpty && loop.EndFrame == playhead;
        if (includePair && (loopStart || loopEnd))
        {
            loopStart = true;
            loopEnd = true;
        }

        if (selected.Count == 0 && !loopStart && !loopEnd)
        {
            return false;
        }

        _markers.Clear();
        foreach (var frame in selected)
        {
            _markers.Add(frame);
        }

        _loopStart = loopStart;
        _loopEnd = loopEnd;
        _anchor = selected.Count > 0
            ? selected[^1]
            : loopStart
                ? loop.StartFrame
                : loop.EndFrame;
        return true;
    }

    public void RemapMarkers(IReadOnlyList<long> origins, long appliedDelta)
    {
        _markers.Clear();
        foreach (var frame in origins)
        {
            _markers.Add(frame + appliedDelta);
        }

        if (_anchor is long anchor)
        {
            foreach (var origin in origins)
            {
                if (origin == anchor)
                {
                    _anchor = origin + appliedDelta;
                    break;
                }
            }
        }
    }

    public void ReplaceMarkers(IEnumerable<long> frames, bool clearLoopEdges = true)
    {
        _markers.Clear();
        if (clearLoopEdges)
        {
            _loopStart = false;
            _loopEnd = false;
        }

        foreach (var frame in frames)
        {
            _markers.Add(frame);
        }

        _anchor = _markers.Count > 0 ? _markers.Max() : _anchor;
    }

    public bool ToggleMarker(long frame)
    {
        if (!_markers.Add(frame))
        {
            _markers.Remove(frame);
            _anchor = frame;
            return false;
        }

        _anchor = frame;
        return true;
    }

    public void SetLoopEdges(bool start, bool end, long? anchor = null)
    {
        _loopStart = start;
        _loopEnd = end;
        if (anchor is long at)
        {
            _anchor = at;
        }
    }

    public void SelectMarkerRange(
        long startFrame,
        long endFrame,
        IEnumerable<WaveMarker> markers,
        WaveSelection loop,
        bool additive)
    {
        if (!additive)
        {
            _markers.Clear();
            _loopStart = false;
            _loopEnd = false;
        }

        var lo = Math.Min(startFrame, endFrame);
        var hi = Math.Max(startFrame, endFrame);
        foreach (var marker in markers)
        {
            if (marker.Frame >= lo && marker.Frame <= hi)
            {
                _markers.Add(marker.Frame);
            }
        }

        if (!loop.IsEmpty)
        {
            if (loop.StartFrame >= lo && loop.StartFrame <= hi)
            {
                _loopStart = true;
            }

            if (loop.EndFrame >= lo && loop.EndFrame <= hi)
            {
                _loopEnd = true;
            }
        }

        _anchor = endFrame;
    }

    public long ResolveRangeAnchor(long fallback) => _anchor ?? fallback;

    private static bool IsSelectedLoopFrame(long frame, long loopStart, long loopEnd) =>
        frame == loopStart || frame == loopEnd;
}
