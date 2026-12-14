using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace MgaSonicAnvil.UI;

/// <summary>F3 レーン用 dB スケール。エディタ波形左の目盛りと同系。</summary>
internal sealed class LayerMusicDbScale : FrameworkElement
{
    /// <summary>隙間が許す限り必ず出す目盛。</summary>
    private static readonly double[] RequiredMarks = [-1, -3, -6, -12];

    /// <summary>拡大時に埋める候補。</summary>
    private static readonly double[] OptionalMarks = BuildOptionalMarks();

    private const double OptionalMinGapPx = 11;
    private const int OptionalMarkFloor = -120;

    /// <summary>波形半振幅に対する倍率。エディタの ampZoom=1 と同じく 0.5。</summary>
    public const double WaveAmpFraction = 0.5;

    private double _ampZoom = 1d;

    public LayerMusicDbScale()
    {
        Width = DesignMetrics.DbScaleWidth;
        MinWidth = DesignMetrics.DbScaleWidth;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public void SetAmpZoom(double ampZoom)
    {
        var next = Math.Clamp(ampZoom, 1d, WaveformView.AmpZoomMax);
        if (Math.Abs(next - _ampZoom) < 1e-12)
        {
            return;
        }

        _ampZoom = next;
        InvalidateVisual();
    }

    public void RefreshAppearance() => InvalidateVisual();

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 8 || height < 8)
        {
            return;
        }

        var well = new Rect(0, 0, width, height);
        var pixelsPerDip = UiDpi.Get(this).PixelsPerDip;
        var scale = WpfControlHelpers.FrozenBrush(Theme.Get("DbScaleForeBrush"));
        var mid = height * 0.5;
        var amp = height * WaveAmpFraction * _ampZoom;

        dc.PushClip(new RectangleGeometry(well));
        DrawTick(dc, well, mid, "∞", pixelsPerDip, scale);

        var drawn = new List<double> { mid };
        var values = 1;
        foreach (var db in RequiredMarks)
        {
            if (TryDrawValue(dc, well, db, mid, amp, height, pixelsPerDip, scale, drawn, minGap: 0))
            {
                values++;
            }
        }

        foreach (var db in OptionalMarks)
        {
            if (TryDrawValue(dc, well, db, mid, amp, height, pixelsPerDip, scale, drawn, OptionalMinGapPx))
            {
                values++;
            }
        }

        if (values < 4)
        {
            foreach (var db in OptionalMarks)
            {
                if (TryDrawValue(dc, well, db, mid, amp, height, pixelsPerDip, scale, drawn, minGap: 0)
                    && ++values >= 4)
                {
                    break;
                }
            }
        }

        dc.Pop();
    }

    private static bool TryDrawValue(
        DrawingContext dc,
        Rect well,
        double db,
        double mid,
        double amp,
        double height,
        double pixelsPerDip,
        Brush fore,
        List<double> drawn,
        double minGap)
    {
        var dy = Math.Pow(10, db / 20d) * amp;
        if (dy < 3)
        {
            return false;
        }

        var label = db.ToString("0", CultureInfo.InvariantCulture);
        var up = TryDrawAt(dc, well, mid - dy, label, height, pixelsPerDip, fore, drawn, minGap);
        var down = TryDrawAt(dc, well, mid + dy, label, height, pixelsPerDip, fore, drawn, minGap);
        return up || down;
    }

    private static bool TryDrawAt(
        DrawingContext dc,
        Rect well,
        double y,
        string label,
        double height,
        double pixelsPerDip,
        Brush fore,
        List<double> drawn,
        double minGap)
    {
        if (y < -0.5 || y > height + 0.5)
        {
            return false;
        }

        y = Math.Clamp(y, 0.5, height - 0.5);
        var gap = Math.Max(minGap, 0.75);
        for (var i = 0; i < drawn.Count; i++)
        {
            if (Math.Abs(drawn[i] - y) < gap)
            {
                return false;
            }
        }

        DrawTick(dc, well, y, label, pixelsPerDip, fore);
        drawn.Add(y);
        return true;
    }

    private static void DrawTick(
        DrawingContext dc,
        Rect well,
        double y,
        string label,
        double pixelsPerDip,
        Brush fore)
    {
        var text = WpfControlHelpers.MonoRegularText(label, 9, fore, pixelsPerDip);
        var ty = y - text.Height * 0.5;
        var tx = well.Right - 2 - text.Width;
        dc.DrawText(text, new Point(Math.Max(well.X + 2, tx), ty));
    }

    private static double[] BuildOptionalMarks()
    {
        var marks = new double[-OptionalMarkFloor];
        var n = 0;
        for (var db = -2; db >= OptionalMarkFloor; db--)
        {
            if (db is -3 or -6 or -12)
            {
                continue;
            }

            marks[n++] = db;
        }

        return n == marks.Length ? marks : marks.AsSpan(0, n).ToArray();
    }
}
