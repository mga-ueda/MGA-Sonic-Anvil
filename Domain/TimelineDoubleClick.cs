namespace MgaSonicAnvil.Domain;

/// <summary>
/// 波形ダブルクリックの区間決め。エディタ文書と F3 のキューミラーが同じ優先順を使う。
/// </summary>
internal static class TimelineDoubleClick
{
    /// <summary>
    /// サンプルループ内ならループ、リージョン内なら最内、それ以外はキュー区間。
    /// キュー区間がループまたはリージョンの内側に収まるときは、その範囲へ広げる。
    /// </summary>
    public static WaveSelection SpanAt(
        long frame,
        long frameCount,
        WaveSelection sampleLoop,
        IReadOnlyList<long> cues,
        IReadOnlyList<WaveRegion>? regions = null)
    {
        if (frameCount <= 0)
        {
            return WaveSelection.Empty;
        }

        if (!sampleLoop.IsEmpty && frame >= sampleLoop.StartFrame && frame < sampleLoop.EndFrame)
        {
            return sampleLoop;
        }

        if (TryGetRegionAt(regions, frame, out var region))
        {
            return region;
        }

        var range = CueSpanAt(frame, frameCount, cues);
        if (!sampleLoop.IsEmpty
            && !range.IsEmpty
            && range.StartFrame >= sampleLoop.StartFrame
            && range.EndFrame <= sampleLoop.EndFrame)
        {
            return sampleLoop;
        }

        if (TryGetRegionContaining(regions, range, out var enclosing))
        {
            return enclosing;
        }

        return range;
    }

    /// <summary>マーカーとループ／リージョン端だけで区間を決める。ループ内の即時選択は呼び出し側。</summary>
    public static WaveSelection CueSpanAt(long frame, long frameCount, IReadOnlyList<long> cues)
    {
        if (frameCount <= 0)
        {
            return WaveSelection.Empty;
        }

        if (cues.Count == 0)
        {
            return new WaveSelection(0, frameCount);
        }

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

    private static bool TryGetRegionAt(IReadOnlyList<WaveRegion>? regions, long frame, out WaveSelection region)
    {
        region = WaveSelection.Empty;
        if (regions is null || regions.Count == 0)
        {
            return false;
        }

        var found = false;
        foreach (var item in regions)
        {
            if (!item.Range.ContainsFrame(frame))
            {
                continue;
            }

            if (!found || item.Range.Length < region.Length)
            {
                region = item.Range;
                found = true;
            }
        }

        return found;
    }

    private static bool TryGetRegionContaining(
        IReadOnlyList<WaveRegion>? regions,
        WaveSelection range,
        out WaveSelection region)
    {
        region = WaveSelection.Empty;
        if (range.IsEmpty || regions is null || regions.Count == 0)
        {
            return false;
        }

        var found = false;
        foreach (var item in regions)
        {
            if (range.StartFrame < item.StartFrame || range.EndFrame > item.EndFrame)
            {
                continue;
            }

            if (!found || item.Range.Length < region.Length)
            {
                region = item.Range;
                found = true;
            }
        }

        return found;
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
