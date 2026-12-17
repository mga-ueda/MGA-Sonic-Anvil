using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;

namespace MgaSonicAnvil.UI;

/// <summary>
/// 再生出力のベクターオーディオスコープ（Mid/Side）と位相相関。
/// </summary>
internal sealed class VectorScopeView : FrameworkElement
{
    private const int MaxPoints = 360;
    private const double LayoutPad = 3;
    private const double CorrelationSidePad = 4;
    private const float SilentPeak = 0.0025f;
    private const double CorrelationAttack = 0.38;
    private const double CorrelationRelease = 0.16;
    private const float PersistFade = 0.78f;
    private const float SurroundPersistFade = 0.90f;
    private static readonly bool SurroundPersistEnabled = false;
    private const float BeamGhostFade = 0.88f;
    private const int BeamGhostHoldFrames = 36;
    private const float BeamHome = 0.07f;
    private const double BeamRadius = 1.4;
    private const double ScopeInset = 4;
    /// <summary>軌跡のピークを円半径のこの割合まで伸ばす。絶対音量は読ませない。</summary>
    private const float StereoFill = 0.88f;
    /// <summary>無音に近い信号まで形が見えるよう持ち上げる上限（約 +34 dB）。</summary>
    private const float StereoMaxGain = 48f;
    private const float SurroundMaxGain = 1.7f;
    private Color SurroundHullStroke =>
        PlayerMeterChrome.Grid("SurroundHullStrokeBrush", WashThrough);

    private Color SurroundLfeRim =>
        PlayerMeterChrome.Grid("SurroundLfeRimBrush", WashThrough);

    private readonly DispatcherTimer _timer;
    private readonly float[] _left = new float[LevelMeterEngine.WindowFrames];
    private readonly float[] _right = new float[LevelMeterEngine.WindowFrames];
    private readonly float[] _surroundPeaks = new float[ChannelLayout.MaxChannels];
    private readonly float[] _surroundPlanar = new float[LevelMeterEngine.WindowFrames * ChannelLayout.MaxChannels];
    private readonly float[] _surroundVis = new float[ChannelLayout.MaxChannels];
    private readonly float[] _surroundEnvelope = new float[SurroundScopeEngine.EnvelopeSteps];
    private readonly float[] _surroundHull = new float[SurroundScopeEngine.EnvelopeSteps];
    private readonly float[] _surroundHullNow = new float[SurroundScopeEngine.EnvelopeSteps];
    private readonly int[] _surroundHullHold = new int[SurroundScopeEngine.EnvelopeSteps];
    private readonly Point[] _trail = new Point[MaxPoints];
    private bool _surroundMode;
    private ChannelLayout _scopeLayout = ChannelLayout.Stereo;
    private int _surroundChannels = 2;
    private float _surroundLfe;
    private float _surroundPaint;
    private int _trailCount;
    private double _correlation;
    private float _displayGain = 1f;
    private float _paintFade = 1f;
    private float _beamNx;
    private float _beamNy;
    private float _beamFade;
    private float _prevBeamNx;
    private float _prevBeamNy;
    private bool _hasPrevBeam;
    private int _beamGhostHold;
    private bool _idle = true;
    private bool _beamSettled;
    private bool _wasHoming;
    private long _lastTickAt;
    private WriteableBitmap? _persist;
    private WriteableBitmap? _beamGhost;
    private int[] _persistPixels = [];
    private int[] _surroundFramePixels = [];
    private int[] _beamGhostPixels = [];
    private int _persistW;
    private int _persistH;

    /// <summary>プレイヤー中はクロム塗りをせず、ジャケットウォッシュを透かす。</summary>
    internal bool WashThrough { get; set; }

    /// <summary>動画本再生／ミニ限定。相関ラベルをファイル名と同じ白系にする。</summary>
    internal bool VideoOverlayLabels
    {
        get => _videoOverlayLabels;
        set
        {
            if (_videoOverlayLabels == value)
            {
                return;
            }

            _videoOverlayLabels = value;
            InvalidateVisual();
        }
    }

    private bool _videoOverlayLabels;

    public VectorScopeView()
    {
        Width = DesignMetrics.LevelMeterWidth;
        Height = DesignMetrics.VectorScopeHeight;
        MinWidth = DesignMetrics.LevelMeterWidth;
        MinHeight = DesignMetrics.VectorScopeHeight;
        MaxWidth = DesignMetrics.LevelMeterWidth;
        MaxHeight = DesignMetrics.VectorScopeHeight;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Top;
        Focusable = false;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        // 停止後の減衰用。再生中は MainWindow の CompositionTarget.Rendering から
        // Tick() が同期駆動される（Background だとマウス Input に飢餓する）。
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    public void StopTicks() => _timer.Stop();

    public void StartTicks()
    {
        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    public AudioPlayer? Player { get; set; }

    /// <summary>開いている文書のチャンネル数。未再生でもサラウンド表示へ切替える。</summary>
    public int DocumentChannels { get; private set; } = 2;

    public void ApplyLayout(int channels, ChannelLayout? speaker = null, int[]? fileChannelMap = null)
    {
        DocumentChannels = Math.Max(1, channels);
        _surroundChannels = DocumentChannels;
        _scopeLayout = ChannelLayout.ForFile(
            DocumentChannels,
            speaker ?? ChannelLayout.FromChannels(DocumentChannels),
            fileChannelMap);
        _surroundMode = SurroundScopeEngine.IsSurround(DocumentChannels);
        if (_surroundMode)
        {
            Array.Clear(_surroundVis);
            Array.Clear(_surroundEnvelope);
            Array.Clear(_surroundHull);
            Array.Clear(_surroundHullNow);
            Array.Clear(_surroundHullHold);
            _surroundLfe = 0;
            _surroundPaint = 0;
            _displayGain = 1f;
            ClearPersist();
            ClearBeamGhost();
        }

        InvalidateVisual();
    }

    private bool ShowSurround =>
        SurroundScopeEngine.IsSurround(DocumentChannels > 0 ? DocumentChannels : Player?.SourceChannels ?? 2);

    /// <summary>
    /// 更新を 1 回試みる。33ms 未満の連続呼び出しは無視するので、
    /// フレーム駆動とタイマーの両方から呼んでも二重更新しない。
    /// </summary>
    public void Tick()
    {
        var now = Environment.TickCount64;
        if (now - _lastTickAt < 33)
        {
            return;
        }

        _lastTickAt = now;
        UpdateScope();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var bounds = new Rect(RenderSize);
        if (bounds.Width <= 1 || bounds.Height <= 1)
        {
            return;
        }

        if (!WashThrough)
        {
            dc.DrawRectangle(WpfControlHelpers.FrozenBrush(Theme.Get("TransportBackBrush")), null, bounds);
        }

        var layout = MeasureLayout(bounds);
        if (ShowSurround)
        {
            DrawSurround(dc, layout.Scope);
        }
        else
        {
            DrawScope(dc, layout.Scope);
        }

        DrawCorrelation(dc, layout.Correlation);
    }

    internal static (Rect Scope, Rect Correlation) MeasureLayout(Rect bounds)
    {
        var corrHeight = DesignMetrics.VectorScopeCorrelationHeight;
        var side = Math.Max(8d, Math.Min(bounds.Width, bounds.Height - corrHeight));
        var scope = new Rect(
            bounds.Left + (bounds.Width - side) * 0.5,
            bounds.Top,
            side,
            side);
        var correlation = new Rect(
            bounds.Left,
            scope.Bottom,
            Math.Max(8d, bounds.Width),
            corrHeight);
        return (scope, correlation);
    }

    private void DrawScope(DrawingContext dc, Rect scope)
    {
        DrawScopeBack(dc, scope);

        var grid = PlayerMeterChrome.Grid("VectorScopeGridBrush", WashThrough);
        var gridPen = new Pen(WpfControlHelpers.FrozenBrush(grid), 0.6);
        gridPen.Freeze();
        var midX = scope.X + scope.Width * 0.5;
        var midY = scope.Y + scope.Height * 0.5;
        dc.DrawLine(gridPen, new Point(midX, scope.Y + 2), new Point(midX, scope.Bottom - 2));
        dc.DrawLine(gridPen, new Point(scope.X + 2, midY), new Point(scope.Right - 2, midY));

        var clip = new RectangleGeometry(scope, 3, 3);
        dc.PushClip(clip);
        if (_persist is not null)
        {
            dc.DrawImage(_persist, scope);
        }

        if (_beamGhost is not null)
        {
            dc.DrawImage(_beamGhost, scope);
        }

        DrawTrail(dc);
        DrawBeam(dc, scope);
        dc.Pop();
    }

    private void DrawBeam(DrawingContext dc, Rect scope)
    {
        if (_beamFade < 0.02f)
        {
            return;
        }

        var trace = Theme.Get("VectorScopeTraceBrush");
        var alpha = (byte)Math.Clamp((int)Math.Round(240 * _beamFade), 0, 255);
        if (alpha < 8)
        {
            return;
        }

        ScopeGeometry(scope, out var cx, out var cy, out var radius);
        dc.DrawEllipse(
            WpfControlHelpers.FrozenBrush(Color.FromArgb(alpha, trace.R, trace.G, trace.B)),
            null,
            new Point(cx + _beamNx * radius, cy - _beamNy * radius),
            BeamRadius,
            BeamRadius);
    }

    private static void ScopeGeometry(Rect scope, out double cx, out double cy, out double radius)
    {
        cx = scope.X + scope.Width * 0.5;
        cy = scope.Y + scope.Height * 0.5;
        radius = Math.Max(4d, Math.Min(scope.Width, scope.Height) * 0.5 - ScopeInset);
    }

    private void DrawTrail(DrawingContext dc)
    {
        var fade = _paintFade;
        if (_trailCount < 2 || fade < 0.04f)
        {
            return;
        }

        var trace = Theme.Get("VectorScopeTraceBrush");
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(_trail[0], false, false);
            for (var i = 1; i < _trailCount; i++)
            {
                ctx.LineTo(_trail[i], true, true);
            }
        }

        geometry.Freeze();
        var alpha = (byte)Math.Round(255 * fade);
        if (alpha < 8)
        {
            return;
        }

        var pen = new Pen(
            WpfControlHelpers.FrozenBrush(Color.FromArgb(alpha, trace.R, trace.G, trace.B)),
            0.7);
        pen.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }

    private void DrawCorrelation(DrawingContext dc, Rect area)
    {
        if (!WashThrough)
        {
            dc.DrawRectangle(WpfControlHelpers.FrozenBrush(Theme.Get("TransportBackBrush")), null, area);
        }

        var trackHeight = 5d;
        // 位相ゲージを 1dip 上げる。数値行は track 基準だと釣られるので下で打ち消す。
        var track = new Rect(
            area.X + CorrelationSidePad,
            area.Y + LayoutPad - 1,
            Math.Max(8d, area.Width - CorrelationSidePad * 2),
            trackHeight);
        var muted = LabelColor();
        dc.DrawRoundedRectangle(
            WpfControlHelpers.FrozenBrush(Color.FromArgb(70, muted.R, muted.G, muted.B)),
            null,
            track,
            1.5,
            1.5);

        var t = (_correlation + 1d) * 0.5;
        var needleX = track.X + Math.Clamp(t, 0d, 1d) * track.Width;
        var needle = Theme.Get("VectorScopeCorrelationBrush");
        if (_correlation < 0)
        {
            needle = Theme.Get("DirtyAccentBrush");
        }

        dc.DrawRectangle(
            WpfControlHelpers.FrozenBrush(needle),
            null,
            new Rect(needleX - 1.5, track.Y, 3, track.Height));

        var dpi = UiDpi.Get(this).PixelsPerDip;
        var dim = WpfControlHelpers.FrozenBrush(LabelColor());
        var left = Measure("-1", 8, dim, dpi);
        var right = Measure("+1", 8, dim, dpi);
        var value = Measure(VectorScopeEngine.FormatCorrelation(_correlation), 8, dim, dpi);
        // ゲージ上昇分を打ち消し、スペアナ Hz とのボトム揃えを維持。
        var labelY = track.Bottom;
        dc.DrawText(left, new Point(track.X, labelY));
        dc.DrawText(right, new Point(track.Right - right.Width, labelY));
        dc.DrawText(value, new Point(track.X + (track.Width - value.Width) * 0.5, labelY));
    }

    private Color LabelColor() =>
        VideoOverlayLabels
            ? LibraryPlayerMode.VideoOverlayLabelColor
            : Theme.Get("MutedForeBrush");

    private void UpdateCorrelation(AudioPlayer? player, bool active, bool resetWhenIdle)
    {
        if (active && player is not null)
        {
            player.CopyMeterWindow(_left, _right);
            var raw = VectorScopeEngine.Correlation(_left, _right);
            var mix = raw >= _correlation ? CorrelationAttack : CorrelationRelease;
            _correlation += (raw - _correlation) * mix;
            return;
        }

        _correlation *= 0.88;
        if (resetWhenIdle)
        {
            _correlation = 0;
        }
    }

    private void UpdateScope()
    {
        if (!IsVisible || ActualWidth < 8 || ActualHeight < 8)
        {
            return;
        }

        var player = Player;
        var surround = ShowSurround;
        if (surround != _surroundMode)
        {
            _surroundMode = surround;
            _surroundChannels = DocumentChannels > 0 ? DocumentChannels : player?.SourceChannels ?? 2;
            Array.Clear(_surroundVis);
            Array.Clear(_surroundEnvelope);
            Array.Clear(_surroundHull);
            Array.Clear(_surroundHullNow);
            Array.Clear(_surroundHullHold);
            _surroundLfe = 0;
            _surroundPaint = 0;
            _displayGain = 1f;
            ClearPersist();
            ClearBeamGhost();
        }

        var active = player is { IsPlaying: true } or { IsScrubbing: true };
        if (_surroundMode || surround)
        {
            UpdateSurround(player, active);
            UpdateCorrelation(player, active, resetWhenIdle: _surroundPaint < 0.04f);
            return;
        }

        if (active)
        {
            UpdateCorrelation(player, active: true, resetWhenIdle: false);
            CaptureTrail();
            _paintFade = 1f;
            _idle = false;
            _beamSettled = false;
            _beamGhostHold = 0;
            _beamFade = 1f;
            if (_wasHoming)
            {
                ClearBeamGhost();
                _wasHoming = false;
            }
        }
        else
        {
            UpdateCorrelation(player, active: false, resetWhenIdle: false);
            _displayGain += (1f - _displayGain) * 0.12f;
            _paintFade *= 0.86f;
            _beamFade += (1f - _beamFade) * BeamHome;
            EaseBeamToCenter();
            if (_paintFade < 0.04f)
            {
                _trailCount = 0;
                _correlation = 0;
                _paintFade = 0;
                ClearPersist();
                _idle = true;
            }

            if (_idle && BeamAtRest())
            {
                _beamNx = 0;
                _beamNy = 0;
                _beamFade = 1f;
                if (_beamSettled)
                {
                    return;
                }

                _beamGhostHold++;
                AdvancePersist();
                if (_beamGhostHold >= BeamGhostHoldFrames)
                {
                    ClearBeamGhost();
                    _hasPrevBeam = false;
                    _beamSettled = true;
                }

                InvalidateVisual();
                return;
            }

            _beamSettled = false;
            _beamGhostHold = 0;
            _wasHoming = true;
        }

        AdvancePersist();
        InvalidateVisual();
    }

    private void AdvancePersist()
    {
        var layout = MeasureLayout(new Rect(RenderSize));
        if (!EnsurePersist(layout.Scope))
        {
            return;
        }

        FadePixels(_persistPixels, PersistFade, cutoff: 6);
        if (_trailCount >= 2 && _paintFade > 0.04f)
        {
            StampTrail(layout.Scope, _trail, _trailCount, _paintFade);
        }

        _persist!.WritePixels(new Int32Rect(0, 0, _persistW, _persistH), _persistPixels, _persistW * 4, 0);

        FadePixels(_beamGhostPixels, BeamGhostFade, cutoff: 3);
        StampBeam(layout.Scope);
        _beamGhost!.WritePixels(new Int32Rect(0, 0, _persistW, _persistH), _beamGhostPixels, _persistW * 4, 0);
    }

    private bool EnsurePersist(Rect scope)
    {
        var dpi = UiDpi.Get(this).PixelsPerDip;
        var w = Math.Max(8, (int)Math.Round(scope.Width * dpi));
        var h = Math.Max(8, (int)Math.Round(scope.Height * dpi));
        if (_persist is not null && _persistW == w && _persistH == h)
        {
            return true;
        }

        _persistW = w;
        _persistH = h;
        _persistPixels = new int[w * h];
        _beamGhostPixels = new int[w * h];
        _persist = new WriteableBitmap(w, h, 96 * dpi, 96 * dpi, PixelFormats.Bgra32, null);
        _beamGhost = new WriteableBitmap(w, h, 96 * dpi, 96 * dpi, PixelFormats.Bgra32, null);
        _hasPrevBeam = false;
        return true;
    }

    internal static int FadePixel(int pixel, float fade, int cutoff)
    {
        if (pixel == 0)
        {
            return 0;
        }

        var a = (int)(((pixel >> 24) & 0xFF) * fade);
        return a < cutoff ? 0 : (a << 24) | (pixel & 0x00FFFFFF);
    }

    private static void FadePixels(int[] pixels, float fade, int cutoff)
    {
        for (var i = 0; i < pixels.Length; i++)
        {
            pixels[i] = FadePixel(pixels[i], fade, cutoff);
        }
    }

    private void ClearPersist()
    {
        if (_persistPixels.Length == 0)
        {
            return;
        }

        Array.Clear(_persistPixels);
        _persist?.WritePixels(new Int32Rect(0, 0, _persistW, _persistH), _persistPixels, _persistW * 4, 0);
    }

    private void ClearBeamGhost()
    {
        if (_beamGhostPixels.Length == 0)
        {
            return;
        }

        Array.Clear(_beamGhostPixels);
        _beamGhost?.WritePixels(new Int32Rect(0, 0, _persistW, _persistH), _beamGhostPixels, _persistW * 4, 0);
        _hasPrevBeam = false;
    }

    private void StampBeam(Rect scope)
    {
        if (_idle && _beamSettled)
        {
            return;
        }

        if (_beamGhostHold > 0 || _beamFade < 0.04f || BeamAtRest())
        {
            _prevBeamNx = _beamNx;
            _prevBeamNy = _beamNy;
            _hasPrevBeam = true;
            return;
        }

        var player = Player;
        if (player is { IsPlaying: true } or { IsScrubbing: true })
        {
            _prevBeamNx = _beamNx;
            _prevBeamNy = _beamNy;
            _hasPrevBeam = true;
            return;
        }

        var color = Theme.Get("VectorScopeTraceBrush");
        var alpha = (byte)Math.Clamp((int)Math.Round(255 * _beamFade), 0, 255);
        if (alpha < 8)
        {
            return;
        }

        ScopeGeometry(scope, out var cx, out var cy, out var radius);
        var sx = _persistW / Math.Max(1e-6, scope.Width);
        var sy = _persistH / Math.Max(1e-6, scope.Height);
        var x1 = (cx + _beamNx * radius - scope.X) * sx;
        var y1 = (cy - _beamNy * radius - scope.Y) * sy;
        if (_hasPrevBeam)
        {
            var x0 = (cx + _prevBeamNx * radius - scope.X) * sx;
            var y0 = (cy - _prevBeamNy * radius - scope.Y) * sy;
            StampSegment(_beamGhostPixels, x0, y0, x1, y1, color, alpha, glow: true);
        }
        else
        {
            StampDot(_beamGhostPixels, x1, y1, color, alpha, glow: true);
        }

        _prevBeamNx = _beamNx;
        _prevBeamNy = _beamNy;
        _hasPrevBeam = true;
    }

    private void StampTrail(Rect scope, Point[] points, int count, float fade)
    {
        var color = Theme.Get("VectorScopeTraceBrush");
        var alpha = (byte)Math.Clamp((int)Math.Round(210 * fade), 0, 255);
        if (alpha < 8)
        {
            return;
        }

        var sx = _persistW / Math.Max(1e-6, scope.Width);
        var sy = _persistH / Math.Max(1e-6, scope.Height);
        for (var i = 1; i < count; i++)
        {
            var x0 = (points[i - 1].X - scope.X) * sx;
            var y0 = (points[i - 1].Y - scope.Y) * sy;
            var x1 = (points[i].X - scope.X) * sx;
            var y1 = (points[i].Y - scope.Y) * sy;
            StampSegment(_persistPixels, x0, y0, x1, y1, color, alpha, glow: false);
        }
    }

    private void StampSegment(int[] dest, double x0, double y0, double x1, double y1, Color color, byte alpha, bool glow)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy))));
        var inv = 1d / steps;
        for (var i = 0; i <= steps; i++)
        {
            var t = i * inv;
            var x = x0 + dx * t;
            var y = y0 + dy * t;
            StampDot(dest, x, y, color, alpha, glow);
        }
    }

    private void StampDot(int[] dest, double x, double y, Color color, byte alpha, bool glow)
    {
        var ix = (int)Math.Round(x);
        var iy = (int)Math.Round(y);
        StampPixel(dest, ix, iy, color, alpha);
        if (!glow)
        {
            return;
        }

        var side = (byte)Math.Clamp(alpha * 160 / 255, 0, 255);
        StampPixel(dest, ix - 1, iy, color, side);
        StampPixel(dest, ix + 1, iy, color, side);
        StampPixel(dest, ix, iy - 1, color, side);
        StampPixel(dest, ix, iy + 1, color, side);
    }

    private void StampPixel(int[] dest, int ix, int iy, Color color, byte alpha)
    {
        if ((uint)ix >= (uint)_persistW || (uint)iy >= (uint)_persistH || alpha < 4)
        {
            return;
        }

        dest[iy * _persistW + ix] = StampBlend(dest[iy * _persistW + ix], color, alpha);
    }

    internal static int StampBlend(int dest, Color color, byte alpha)
    {
        var a1 = Math.Max((dest >> 24) & 0xFF, (int)alpha);
        return (a1 << 24) | (color.R << 16) | (color.G << 8) | color.B;
    }

    private bool BeamAtRest() =>
        Math.Abs(_beamNx) < 0.004f && Math.Abs(_beamNy) < 0.004f && _beamFade >= 0.995f;

    private void EaseBeamToCenter()
    {
        _beamNx += (0f - _beamNx) * BeamHome;
        _beamNy += (0f - _beamNy) * BeamHome;
        if (Math.Abs(_beamNx) < 0.004f)
        {
            _beamNx = 0;
        }

        if (Math.Abs(_beamNy) < 0.004f)
        {
            _beamNy = 0;
        }
    }

    private void SnapBeam(float x, float y)
    {
        _beamNx = Math.Clamp(x, -1f, 1f);
        _beamNy = Math.Clamp(y, -1f, 1f);
        _beamFade = 1f;
    }

    private void CaptureTrail()
    {
        var peak = VectorScopeEngine.PeakMidSide(_left, _right);
        if (peak < SilentPeak)
        {
            _trailCount = 0;
            _displayGain += (1f - _displayGain) * 0.08f;
            EaseBeamToCenter();
            return;
        }

        var targetGain = Math.Clamp(StereoFill / peak, 1f, StereoMaxGain);
        var follow = targetGain > _displayGain ? 0.45f : 0.06f;
        _displayGain += (targetGain - _displayGain) * follow;

        var layout = MeasureLayout(new Rect(RenderSize));
        ScopeGeometry(layout.Scope, out var cx, out var cy, out var radius);
        var scale = Math.Min(_displayGain, StereoFill / peak);

        var available = LevelMeterEngine.WindowFrames;
        var stride = Math.Max(1, available / MaxPoints);
        var dest = _trail;
        var count = 0;
        var minX = layout.Scope.X + ScopeInset;
        var maxX = layout.Scope.Right - ScopeInset;
        var minY = layout.Scope.Y + ScopeInset;
        var maxY = layout.Scope.Bottom - ScopeInset;
        for (var i = 0; i < available && count < MaxPoints; i += stride)
        {
            VectorScopeEngine.ScopeNormal(_left[i], _right[i], out var x, out var y);
            dest[count] = new Point(
                Math.Clamp(cx + x * radius * scale, minX, maxX),
                Math.Clamp(cy - y * radius * scale, minY, maxY));
            count++;
        }

        _trailCount = count;
        VectorScopeEngine.ScopeNormal(_left[available - 1], _right[available - 1], out var nowX, out var nowY);
        SnapBeam(nowX * scale, nowY * scale);
    }

    private void UpdateSurround(AudioPlayer? player, bool active)
    {
        var channels = Math.Clamp(
            DocumentChannels > 0 ? DocumentChannels : player?.SourceChannels ?? _surroundChannels,
            1,
            ChannelLayout.MaxChannels);
        _surroundChannels = channels;
        if (active && player is not null)
        {
            player.CopyMeterPeaks(_surroundPeaks);
            player.CopyMeterPlanar(_surroundPlanar);
            var loudest = 0f;
            for (var i = 0; i < channels; i++)
            {
                var target = SurroundScopeEngine.RadiusFromLinear(_surroundPeaks[i]);
                var vis = _surroundVis[i];
                var mix = target >= vis ? 0.42f : 0.16f;
                _surroundVis[i] = vis + (target - vis) * mix;
                if (_surroundVis[i] > loudest)
                {
                    loudest = _surroundVis[i];
                }
            }

            for (var i = channels; i < _surroundVis.Length; i++)
            {
                _surroundVis[i] *= 0.72f;
            }

            var targetGain = loudest < 0.08f ? 1f : Math.Clamp(0.88f / loudest, 1f, SurroundMaxGain);
            var gainMix = targetGain > _displayGain ? 0.10f : 0.06f;
            _displayGain += (targetGain - _displayGain) * gainMix;
            _surroundPaint = 1f;
            _idle = false;
        }
        else
        {
            for (var i = 0; i < _surroundVis.Length; i++)
            {
                _surroundVis[i] *= 0.86f;
                if (_surroundVis[i] < 0.002f)
                {
                    _surroundVis[i] = 0;
                }
            }

            _displayGain += (1f - _displayGain) * 0.08f;
            _surroundPaint *= 0.86f;
        }

        if (_surroundPaint >= 0.04f)
        {
            Span<float> radii = stackalloc float[channels];
            var gain = Math.Clamp(_displayGain, 1f, SurroundMaxGain);
            for (var i = 0; i < channels; i++)
            {
                radii[i] = Math.Clamp(_surroundVis[i] * gain, 0, 1);
            }

            var layout = ScopeLayout(channels);
            _surroundLfe += (SurroundScopeEngine.LfeLevel(radii, layout) - _surroundLfe) * (active ? 0.35f : 0.18f);
            SurroundScopeEngine.FillCombinedWrap(
                radii,
                layout,
                _surroundHullNow,
                _surroundPlanar,
                ChannelLayout.MaxChannels);
            SurroundScopeEngine.HoldWrap(_surroundHull, _surroundHullNow, _surroundHullHold);
        }
        else
        {
            Array.Clear(_surroundVis);
            Array.Clear(_surroundEnvelope);
            Array.Clear(_surroundHull);
            Array.Clear(_surroundHullNow);
            Array.Clear(_surroundHullHold);
            _surroundLfe = 0;
            _surroundPaint = 0;
        }

        if (SurroundPersistEnabled)
        {
            AdvanceSurroundPersist(SurroundScopeRect(new Rect(RenderSize)));
            if (_surroundPaint < 0.04f && !PersistHasInk())
            {
                _idle = true;
                ClearPersist();
            }
        }
        else
        {
            ClearPersist();
            if (_surroundPaint < 0.04f)
            {
                _idle = true;
            }
        }

        InvalidateVisual();
    }

    private void AdvanceSurroundPersist(Rect scope)
    {
        if (scope.Width < 8 || scope.Height < 8 || !EnsurePersist(scope))
        {
            return;
        }

        FadePixels(_persistPixels, SurroundPersistFade, cutoff: 4);
        var fade = Math.Clamp(_surroundPaint, 0, 1);
        if (fade >= 0.04f)
        {
            StampSurroundEnergy(scope, fade);
        }

        _persist!.WritePixels(new Int32Rect(0, 0, _persistW, _persistH), _persistPixels, _persistW * 4, 0);
    }

    private void StampSurroundEnergy(Rect scope, double fade)
    {
        var dpi = UiDpi.Get(this).PixelsPerDip;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            ScopeGeometry(new Rect(0, 0, scope.Width, scope.Height), out var cx, out var cy, out var radius);
            DrawSurroundLobes(dc, cx, cy, radius, fade, persist: true);
            DrawSurroundLfe(dc, cx, cy, radius, fade, persist: true);
            DrawSurroundHull(dc, cx, cy, radius, fade, persist: true);
        }

        var rtb = new RenderTargetBitmap(_persistW, _persistH, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
        rtb.Render(visual);
        if (_surroundFramePixels.Length != _persistPixels.Length)
        {
            _surroundFramePixels = new int[_persistPixels.Length];
        }

        rtb.CopyPixels(_surroundFramePixels, _persistW * 4, 0);
        BlendFrame(_persistPixels, _surroundFramePixels);
    }

    private static void BlendFrame(int[] dest, int[] src)
    {
        for (var i = 0; i < dest.Length; i++)
        {
            var s = src[i];
            var a1 = (s >> 24) & 0xFF;
            if (a1 < 4)
            {
                continue;
            }

            var r1 = (s >> 16) & 0xFF;
            var g1 = (s >> 8) & 0xFF;
            var b1 = s & 0xFF;
            if (a1 < 255)
            {
                r1 = r1 * 255 / a1;
                g1 = g1 * 255 / a1;
                b1 = b1 * 255 / a1;
            }

            var d = dest[i];
            var a0 = (d >> 24) & 0xFF;
            var r0 = (d >> 16) & 0xFF;
            var g0 = (d >> 8) & 0xFF;
            var b0 = d & 0xFF;
            dest[i] = (Math.Max(a0, a1) << 24)
                | (Math.Max(r0, r1) << 16)
                | (Math.Max(g0, g1) << 8)
                | Math.Max(b0, b1);
        }
    }

    private bool PersistHasInk()
    {
        for (var i = 0; i < _persistPixels.Length; i++)
        {
            if (_persistPixels[i] != 0)
            {
                return true;
            }
        }

        return false;
    }

    internal static Rect SurroundScopeRect(Rect bounds) => MeasureLayout(bounds).Scope;

    private void DrawScopeBack(DrawingContext dc, Rect scope)
    {
        if (WashThrough)
        {
            return;
        }

        dc.DrawRectangle(WpfControlHelpers.FrozenBrush(Theme.Get("VectorScopeBackBrush")), null, scope);
    }

    private void DrawSurround(DrawingContext dc, Rect scope)
    {
        DrawScopeBack(dc, scope);
        ScopeGeometry(scope, out var cx, out var cy, out var radius);
        DrawSurroundGrid(dc, cx, cy, radius);
        if (SurroundPersistEnabled && _persist is not null)
        {
            dc.DrawImage(_persist, scope);
        }

        var fade = Math.Clamp(_surroundPaint, 0, 1);
        if (fade < 0.04f)
        {
            return;
        }

        DrawSurroundLobes(dc, cx, cy, radius, fade, persist: false);
        DrawSurroundLfe(dc, cx, cy, radius, fade, persist: false);
        DrawSurroundHull(dc, cx, cy, radius, fade, persist: false);
    }

    private void DrawSurroundGrid(DrawingContext dc, double cx, double cy, double radius)
    {
        var grid = PlayerMeterChrome.Grid("VectorScopeGridBrush", WashThrough);
        var pen = new Pen(WpfControlHelpers.FrozenBrush(grid), 0.6);
        pen.Freeze();
        foreach (var t in new[] { 1d / 3d, 2d / 3d, 1d })
        {
            dc.DrawEllipse(null, pen, new Point(cx, cy), radius * t, radius * t);
        }

        dc.DrawLine(pen, new Point(cx, cy - radius), new Point(cx, cy + radius));
        dc.DrawLine(pen, new Point(cx - radius, cy), new Point(cx + radius, cy));
        var diag = radius * Math.Sqrt(0.5);
        dc.DrawLine(pen, new Point(cx - diag, cy - diag), new Point(cx + diag, cy + diag));
        dc.DrawLine(pen, new Point(cx - diag, cy + diag), new Point(cx + diag, cy - diag));
    }

    private void DrawSurroundLobes(DrawingContext dc, double cx, double cy, double radius, double fade, bool persist)
    {
        var layout = ScopeLayout(_surroundChannels);
        var n = Math.Min(_surroundChannels, layout.Channels);
        var fillScale = persist ? 1.15 : 1;
        var fillAlpha = (byte)Math.Clamp((int)Math.Round(140 * fade * fillScale), 0, 255);
        if (fillAlpha < 4)
        {
            return;
        }

        var gain = Math.Clamp(_displayGain, 1f, SurroundMaxGain);
        for (var i = 0; i < n; i++)
        {
            if (!TrySpeakerAzimuth(layout, i, out var azimuth))
            {
                continue;
            }

            var level = Math.Clamp((i < _surroundVis.Length ? _surroundVis[i] : 0) * gain, 0, 1);
            if (level < 0.02f)
            {
                continue;
            }

            SurroundScopeEngine.FillLobe(
                _surroundEnvelope,
                azimuth,
                level,
                _surroundPlanar,
                ChannelLayout.MaxChannels,
                i);
            DrawEnvelope(dc, _surroundEnvelope, cx, cy, radius, ChannelSwatch.Of(i), fillAlpha);
        }
    }

    private void DrawSurroundHull(DrawingContext dc, double cx, double cy, double radius, double fade, bool persist)
    {
        var alpha = (byte)Math.Clamp((int)Math.Round((persist ? 230 : 255) * fade), 0, 255);
        if (alpha < 8)
        {
            return;
        }

        DrawEnvelopeStroke(
            dc,
            _surroundHull,
            cx,
            cy,
            radius,
            Color.FromArgb(alpha, SurroundHullStroke.R, SurroundHullStroke.G, SurroundHullStroke.B),
            UiDpi.Get(this).PixelsPerDip);
    }

    private static void DrawEnvelope(
        DrawingContext dc,
        float[] envelope,
        double cx,
        double cy,
        double radius,
        Color color,
        byte fillAlpha)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            var first = true;
            for (var i = 0; i < envelope.Length; i++)
            {
                SurroundScopeEngine.PolarToXy(
                    SurroundScopeEngine.StepAzimuth(i, envelope.Length),
                    envelope[i],
                    cx,
                    cy,
                    radius,
                    out var x,
                    out var y);
                if (first)
                {
                    ctx.BeginFigure(new Point(x, y), isFilled: true, isClosed: true);
                    first = false;
                }
                else
                {
                    ctx.LineTo(new Point(x, y), isStroked: false, isSmoothJoin: true);
                }
            }
        }

        geometry.Freeze();
        dc.DrawGeometry(
            WpfControlHelpers.FrozenBrush(Color.FromArgb(fillAlpha, color.R, color.G, color.B)),
            null,
            geometry);
    }

    private static void DrawEnvelopeStroke(
        DrawingContext dc,
        float[] envelope,
        double cx,
        double cy,
        double radius,
        Color color,
        double pixelsPerDip)
    {
        var peak = 0f;
        for (var i = 0; i < envelope.Length; i++)
        {
            if (envelope[i] > peak)
            {
                peak = envelope[i];
            }
        }

        if (peak < 0.02f)
        {
            return;
        }

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            var first = true;
            for (var i = 0; i < envelope.Length; i++)
            {
                if (envelope[i] < 0.04f)
                {
                    continue;
                }

                SurroundScopeEngine.PolarToXy(
                    SurroundScopeEngine.StepAzimuth(i, envelope.Length),
                    envelope[i],
                    cx,
                    cy,
                    radius,
                    out var x,
                    out var y);
                if (first)
                {
                    ctx.BeginFigure(new Point(x, y), isFilled: false, isClosed: true);
                    first = false;
                }
                else
                {
                    ctx.LineTo(new Point(x, y), isStroked: true, isSmoothJoin: true);
                }
            }
        }

        geometry.Freeze();
        var pen = new Pen(WpfControlHelpers.FrozenBrush(color), WpfControlHelpers.DeviceHairline(pixelsPerDip));
        pen.LineJoin = PenLineJoin.Round;
        pen.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }

    private void DrawSurroundLfe(DrawingContext dc, double cx, double cy, double radius, double fade, bool persist)
    {
        var level = Math.Clamp(_surroundLfe, 0, 1);
        if (level < 0.01f || fade < 0.04f)
        {
            return;
        }

        var color = ChannelSwatch.Of(LfeChannelIndex(ScopeLayout(_surroundChannels)));
        var r = radius * SurroundScopeEngine.LfeRadius * level;
        var fillScale = persist ? 1.15 : 1;
        var fill = (byte)Math.Clamp((int)Math.Round(150 * fade * fillScale), 0, 255);
        // 塗りはレーン色のまま。枠色は色設定 SurroundLfeRimBrush。
        var rim = SurroundLfeRim;
        var rimAlpha = (byte)Math.Clamp((int)Math.Round(rim.A / 255d * 220 * fade), 0, 255);
        var pen = new Pen(
            WpfControlHelpers.FrozenBrush(Color.FromArgb(rimAlpha, rim.R, rim.G, rim.B)),
            1);
        pen.Freeze();
        dc.DrawEllipse(
            WpfControlHelpers.FrozenBrush(Color.FromArgb(fill, color.R, color.G, color.B)),
            pen,
            new Point(cx, cy),
            r,
            r);
    }

    private static int LfeChannelIndex(ChannelLayout layout)
    {
        for (var i = 0; i < layout.Channels; i++)
        {
            if (SurroundScopeEngine.IsLfeLabel(layout.LabelAt(i)))
            {
                return i;
            }
        }

        return 0;
    }

    private ChannelLayout ScopeLayout(int channels) =>
        _scopeLayout.Channels == channels ? _scopeLayout : ChannelLayout.FromChannels(channels);

    private static bool TrySpeakerAzimuth(ChannelLayout layout, int index, out double azimuth)
    {
        var label = layout.LabelAt(index);
        if (SurroundScopeEngine.IsLfeLabel(label))
        {
            azimuth = 0;
            return false;
        }

        if (SurroundScopeEngine.TryAzimuthDegrees(label, out azimuth))
        {
            return true;
        }

        azimuth = SurroundScopeEngine.AzimuthDegrees(index, layout.Channels);
        return true;
    }

    private static FormattedText Measure(string text, double size, Brush brush, double dpi) =>
        WpfControlHelpers.MonoRegularText(text, size, brush, dpi);
}
