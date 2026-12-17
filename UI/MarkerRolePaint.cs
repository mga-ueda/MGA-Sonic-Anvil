using System.Windows;
using System.Windows.Media;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

/// <summary>IM Importer と同じリージョン下塗り（-A/-L/-E/-R）。暗黙の -E は塗らない。</summary>
internal static class MarkerRolePaint
{
    public static void DrawBackgrounds(
        DrawingContext dc,
        AudioDocument document,
        Rect wave,
        double viewStart,
        double viewSpan) =>
        DrawBackgrounds(dc, document.Markers, document.FrameCount, wave, viewStart, viewSpan);

    /// <summary>F3 共有尺など、マーカー一覧と終端フレームを直指定する経路。</summary>
    public static void DrawBackgrounds(
        DrawingContext dc,
        IReadOnlyList<WaveMarker> markers,
        long frameCount,
        Rect wave,
        double viewStart,
        double viewSpan)
    {
        if (wave.Width <= 1 || wave.Height <= 1 || viewSpan <= 0 || markers.Count == 0)
        {
            return;
        }

        var radius = DesignMetrics.ControlCornerRadius;
        var frames = Math.Max(0, frameCount);
        for (var i = 0; i < markers.Count; i++)
        {
            var role = MarkerRoles.FromComment(markers[i].Comment);
            if (role is not (MarkerRole.Anacrusis or MarkerRole.Loop or MarkerRole.Exit or MarkerRole.Remove))
            {
                continue;
            }

            var start = markers[i].Frame;
            var end = i + 1 < markers.Count ? markers[i + 1].Frame : frames;
            if (end <= start)
            {
                continue;
            }

            var x0 = wave.X + ((start - viewStart) / viewSpan) * wave.Width;
            var x1 = wave.X + ((end - viewStart) / viewSpan) * wave.Width;
            if (x1 < wave.X || x0 > wave.Right)
            {
                continue;
            }

            x0 = Math.Clamp(x0, wave.X, wave.Right);
            x1 = Math.Clamp(x1, wave.X, wave.Right);
            var width = Math.Max(1, x1 - x0);
            // 帯ごとに四隅を既定の GUI 角丸で描く。
            dc.DrawRoundedRectangle(
                BrushOf(role),
                null,
                new Rect(x0, wave.Y, width, wave.Height),
                radius,
                radius);
        }
    }

    public static string TruncateComment(string comment) =>
        comment.Length <= 24 ? comment : comment[..23] + "…";

    public static void DrawSampleLoop(
        DrawingContext dc,
        AudioDocument document,
        Rect lane,
        double viewStart,
        double viewSpan,
        string brushKey)
    {
        DrawRange(dc, document.SampleLoop, lane, viewStart, viewSpan, brushKey);
    }

    public static void DrawRegion(
        DrawingContext dc,
        AudioDocument document,
        Rect lane,
        double viewStart,
        double viewSpan,
        string brushKey)
    {
        foreach (var region in document.Regions)
        {
            DrawRange(dc, region, lane, viewStart, viewSpan, brushKey);
        }
    }

    public static void DrawRange(
        DrawingContext dc,
        WaveSelection range,
        Rect lane,
        double viewStart,
        double viewSpan,
        string brushKey)
    {
        if (!TryGetVisibleRangeRect(range, lane, viewStart, viewSpan, out var bar))
        {
            return;
        }

        dc.DrawRectangle(WpfControlHelpers.FrozenBrush(Theme.Get(brushKey)), null, bar);
    }

    public static bool TryGetVisibleRangeRect(
        WaveSelection range,
        Rect lane,
        double viewStart,
        double viewSpan,
        out Rect bar)
    {
        bar = default;
        if (range.IsEmpty || lane.Width <= 1 || lane.Height <= 1 || viewSpan <= 0)
        {
            return false;
        }

        var x0 = lane.X + ((range.StartFrame - viewStart) / viewSpan) * lane.Width;
        var x1 = lane.X + ((range.EndFrame - viewStart) / viewSpan) * lane.Width;
        if (x1 < x0)
        {
            (x0, x1) = (x1, x0);
        }

        if (x1 < lane.X || x0 > lane.Right)
        {
            return false;
        }

        x0 = Math.Clamp(x0, lane.X, lane.Right);
        x1 = Math.Clamp(x1, lane.X, lane.Right);
        bar = new Rect(x0, lane.Y, Math.Max(1, x1 - x0), lane.Height);
        return true;
    }

    /// <summary>コメント／リージョン名の前景ブラシキー。役割なしは null。</summary>
    public static string? ForeBrushKeyOf(MarkerRole role) =>
        role switch
        {
            MarkerRole.Anacrusis => "MarkerRoleForeAnacrusisBrush",
            MarkerRole.Loop => "MarkerRoleForeLoopBrush",
            MarkerRole.Exit => "MarkerRoleForeExitBrush",
            MarkerRole.Remove => "MarkerRoleForeExcludedBrush",
            _ => null,
        };

    /// <summary>-A/-L/-E/-R は役割色。無ければ選択シアン／通常前景。</summary>
    public static string CommentForeBrushKey(string? text, bool selected = false) =>
        ForeBrushKeyOf(MarkerRoles.FromComment(text))
        ?? (selected ? "AccentCyanBrush" : "PrimaryForeBrush");

    private static Brush BrushOf(MarkerRole role) =>
        WpfControlHelpers.FrozenBrush(Theme.Get(role switch
        {
            MarkerRole.Anacrusis => "RegionWaveFillAnacrusisBrush",
            MarkerRole.Loop => "RegionWaveFillLoopBrush",
            MarkerRole.Exit => "RegionWaveFillExitBrush",
            MarkerRole.Remove => "RegionWaveFillExcludedBrush",
            _ => "WaveformBackBrush",
        }));
}
