using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

/// <summary>
/// Interactive Music Checker 用の波形帯。高さは親が与える。
/// 塗り・背景・拡大時の raw 列はエディタ波形に揃える。
/// </summary>
internal sealed class LayerMusicWaveStrip : FrameworkElement
{
    private int _zeroBgra;
    private AudioDocument? _document;
    private long _timelineFrames;
    private double _viewStart;
    private double _viewSpan;
    private double _ampZoom = 1;
    private float[] _mins = [];
    private float[] _maxs = [];
    private int[] _columnYHi = [];
    private int[] _columnYLo = [];
    private int _peakWidth;
    private int _peakSourceStamp;
    private int _peakChannels = 1;
    private int _drawChannels = 1;
    private double _waveOpacity = 1;
    private WaveSelection _sharedLoop = WaveSelection.Empty;
    private WaveSelection _selection = WaveSelection.Empty;
    private WriteableBitmap? _bitmap;
    private WriteableBitmap? _invertBitmap;
    private int[] _invertPixels = [];
    private bool _waveDirty = true;
    private bool _invertDirty = true;
    private int _contentStamp;
    /// <summary>F3 スロット番号（0始まり）。レーン番号バッジと同じ ChannelSwatch。</summary>
    private int _laneIndex;
    private int _waveBgra;
    private int _selectionWaveBgra;
    private int _selectionBackBgra;

    public LayerMusicWaveStrip()
    {
        Focusable = false;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        ClipToBounds = true;
        MinHeight = DesignMetrics.LayerMusicWaveStripMinHeight;
        IsHitTestVisible = false;
    }

    /// <summary>ミュート／フェード音量に応じた波形の不透明度（0〜1）。</summary>
    public double WaveOpacity
    {
        get => _waveOpacity;
        set
        {
            var next = double.IsFinite(value) ? Math.Clamp(value, 0.12, 1) : 1;
            if (Math.Abs(_waveOpacity - next) < 0.001)
            {
                return;
            }

            _waveOpacity = next;
            // 背景は不透明のまま、波形画素だけアルファを焼く（PushOpacity だと壁紙が透ける）。
            _waveDirty = true;
            InvalidateVisual();
        }
    }

    /// <summary>レーン番号色（サラウンド ChannelSwatch）を波形に使う。</summary>
    public void SetLaneIndex(int laneIndex)
    {
        var next = Math.Max(0, laneIndex);
        if (_laneIndex == next)
        {
            return;
        }

        _laneIndex = next;
        _waveDirty = true;
        InvalidateVisual();
    }

    public void SetDocument(AudioDocument? document, long timelineFrames)
    {
        _document = document;
        _timelineFrames = Math.Max(0, timelineFrames);
        if (_viewSpan <= 0)
        {
            _viewStart = 0;
            _viewSpan = _timelineFrames;
        }

        _peakWidth = 0;
        _peakSourceStamp = 0;
        _waveDirty = true;
        InvalidateVisual();
    }

    public void SetView(double viewStart, double viewSpanFrames)
    {
        var span = Math.Max(1d, _timelineFrames);
        var nextSpan = viewSpanFrames > 0
            ? Math.Clamp(viewSpanFrames, 1d, span)
            : span;
        // センターロックの先頭／末尾オーバーハングを残す（0 へ潰さない）。
        var nextStart = viewStart;
        if (Math.Abs(nextStart - _viewStart) < 1e-9 && Math.Abs(nextSpan - _viewSpan) < 1e-9)
        {
            return;
        }

        _viewStart = nextStart;
        _viewSpan = nextSpan;
        _peakWidth = 0;
        _waveDirty = true;
        InvalidateVisual();
    }

    public void SetAmpZoom(double ampZoom)
    {
        var next = Math.Clamp(ampZoom, 1d, WaveformView.AmpZoomMax);
        if (Math.Abs(next - _ampZoom) < 1e-12)
        {
            return;
        }

        _ampZoom = next;
        _waveDirty = true;
        InvalidateVisual();
    }

    private double ResolvedViewSpan =>
        _viewSpan > 0 ? _viewSpan : Math.Max(1d, _timelineFrames);

    public void SetSharedCues(IReadOnlyList<WaveMarker>? markers, WaveSelection sampleLoop)
    {
        _ = markers;
        _sharedLoop = sampleLoop.IsEmpty
            ? WaveSelection.Empty
            : sampleLoop.Clamp(_timelineFrames);
        InvalidateVisual();
    }

    public void SetSelection(WaveSelection selection)
    {
        var next = selection.IsEmpty
            ? WaveSelection.Empty
            : selection.Clamp(_timelineFrames);
        if (next.StartFrame == _selection.StartFrame && next.EndFrame == _selection.EndFrame)
        {
            return;
        }

        _selection = next;
        _invertDirty = true;
        InvalidateVisual();
    }

    public void RefreshAppearance()
    {
        _waveBgra = 0;
        _zeroBgra = 0;
        _waveDirty = true;
        InvalidateVisual();
    }

    public void RefreshIfSourceChanged()
    {
        // 拡縮では SetView が dirty にする。ここでは PCM／ピーク差し替えだけ見る。
        var stamp = ContentSourceStamp();
        if (stamp == 0 || stamp == _contentStamp)
        {
            return;
        }

        _contentStamp = stamp;
        _waveDirty = true;
        InvalidateVisual();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        _waveDirty = true;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
        if (bounds.Width < 2 || bounds.Height < 2)
        {
            return;
        }

        var viewSpan = ResolvedViewSpan;
        if (!_sharedLoop.IsEmpty)
        {
            MarkerRolePaint.DrawRange(
                dc,
                _sharedLoop,
                bounds,
                _viewStart,
                viewSpan,
                "SampleLoopWaveFillBrush");
        }

        EnsureWaveform(bounds);
        if (_bitmap is not null)
        {
            dc.DrawImage(_bitmap, bounds);
        }

        EnsureInvertForSelection(bounds);
        DrawInvertedSelection(dc, bounds, viewSpan);
    }

    private void DrawInvertedSelection(DrawingContext dc, Rect bounds, double viewSpan)
    {
        if (_selection.IsEmpty || _invertBitmap is null || viewSpan <= 0)
        {
            return;
        }

        var x0 = (_selection.StartFrame - _viewStart) / viewSpan * bounds.Width;
        var x1 = (_selection.EndFrame - _viewStart) / viewSpan * bounds.Width;
        if (x1 < 0 || x0 > bounds.Width)
        {
            return;
        }

        x0 = Math.Clamp(x0, 0, bounds.Width);
        x1 = Math.Clamp(x1, 0, bounds.Width);
        var width = Math.Max(1, x1 - x0);
        // エディタ／サラウンド本体と同じく不透明で重ねる（WaveSelectionWaveFill=#262626 が黒く見える）。
        // SelectionInvertOpacity はプレイヤー SeekAndSelectOnly 専用。
        dc.PushClip(new RectangleGeometry(new Rect(x0, 0, width, bounds.Height)));
        dc.DrawImage(_invertBitmap, bounds);
        dc.Pop();
    }

    private void EnsureWaveform(Rect bounds)
    {
        var dpi = UiDpi.Get(this);
        var width = Math.Max(1, (int)Math.Round(bounds.Width * dpi.DpiScaleX));
        var height = Math.Max(1, (int)Math.Round(bounds.Height * dpi.DpiScaleY));
        if (!_waveDirty
            && _bitmap is not null
            && _bitmap.PixelWidth == width
            && _bitmap.PixelHeight == height)
        {
            return;
        }

        RebuildWaveform(width, height, dpi);
        _waveDirty = false;
    }

    private void RebuildWaveform(int width, int height, DpiScale dpi)
    {
        if (_bitmap is null
            || _bitmap.PixelWidth != width
            || _bitmap.PixelHeight != height)
        {
            _bitmap = new WriteableBitmap(
                width,
                height,
                dpi.PixelsPerInchX,
                dpi.PixelsPerInchY,
                PixelFormats.Bgra32,
                null);
        }

        EnsureColors();
        var rangeFrames = Math.Max(1L, (long)Math.Round(ResolvedViewSpan));
        var hasPcm = _document is { Interleaved.Length: > 0 };
        var polylineZoom = WaveformView.IsPolylineZoom(rangeFrames, width);
        var drawChannels = Math.Max(1, hasPcm ? Math.Max(1, _document!.Channels) : 1);
        var laneGap = drawChannels > 1 ? 4d * dpi.DpiScaleY : 0d;
        var usable = height - laneGap * (drawChannels - 1);
        var laneHeight = Math.Max(1d, usable / drawChannels);
        var waveBgra = WaveBgraForDraw();
        var zeroBgra = ZeroBgraForDraw();

        _bitmap.Lock();
        try
        {
            unsafe
            {
                var buffer = (int*)_bitmap.BackBuffer;
                var stride = _bitmap.BackBufferStride / 4;
                var pixels = new Span<int>(buffer, stride * height);
                // エディタ同様、背景は透明（壁紙／アクリルを通す）。不透明の WaveformBack で埋めない。
                pixels.Clear();
                if (polylineZoom && hasPcm)
                {
                    // エディタと同じサンプル折れ線（太い線＋0線）。
                    for (var ch = 0; ch < drawChannels; ch++)
                    {
                        var top = ch * (laneHeight + laneGap);
                        var mid = top + laneHeight * 0.5;
                        var clipTop = Math.Max(0, (int)Math.Floor(top));
                        var clipBottom = Math.Min(height, (int)Math.Ceiling(top + laneHeight));
                        if (clipBottom <= clipTop)
                        {
                            continue;
                        }

                        var yMid = (int)Math.Round(mid);
                        if ((uint)yMid < (uint)height)
                        {
                            var row = buffer + yMid * stride;
                            for (var x = 0; x < width; x++)
                            {
                                row[x] = zeroBgra;
                            }
                        }

                        RasterSamplePolyline(
                            buffer,
                            stride,
                            width,
                            clipTop,
                            clipBottom,
                            ch,
                            _viewStart,
                            ResolvedViewSpan,
                            laneHeight,
                            mid,
                            waveBgra);
                    }
                }
                else
                {
                    // 包絡はピーク（なければ PCM）でエディタ同様に隣列をつなぐ。
                    EnsurePeaks(width, forceInterleaved: false);
                    drawChannels = Math.Max(1, _drawChannels);
                    laneGap = drawChannels > 1 ? 4d * dpi.DpiScaleY : 0d;
                    usable = height - laneGap * (drawChannels - 1);
                    laneHeight = Math.Max(1d, usable / drawChannels);
                    var connect = WaveformView.ShouldConnectEnvelopeNeighbors(rangeFrames, width);
                    var n = Math.Min(_peakWidth, width);
                    if (n > 0 && _mins.Length >= n * _peakChannels)
                    {
                        EnsureColumnEdges(n);
                        for (var ch = 0; ch < drawChannels; ch++)
                        {
                            var top = ch * (laneHeight + laneGap);
                            var mid = top + laneHeight * 0.5;
                            var amp = laneHeight * LayerMusicDbScale.WaveAmpFraction * _ampZoom;
                            var bottom = top + laneHeight;
                            var peakCh = Math.Min(ch, _peakChannels - 1);
                            for (var x = 0; x < n; x++)
                            {
                                var index = x * _peakChannels + peakCh;
                                var y1 = Math.Clamp(mid - _maxs[index] * amp, top, bottom - 1);
                                var y2 = Math.Clamp(mid - _mins[index] * amp, top, bottom - 1);
                                if (y2 < y1)
                                {
                                    (y1, y2) = (y2, y1);
                                }

                                if (y2 - y1 < 1)
                                {
                                    y2 = y1 + 1;
                                }

                                _columnYHi[x] = (int)Math.Floor(y1);
                                _columnYLo[x] = (int)Math.Ceiling(y2);
                            }

                            for (var x = 0; x < n; x++)
                            {
                                var hi = _columnYHi[x];
                                var lo = _columnYLo[x];
                                if (connect && x + 1 < n)
                                {
                                    hi = Math.Min(hi, _columnYHi[x + 1]);
                                    lo = Math.Max(lo, _columnYLo[x + 1]);
                                }

                                hi = Math.Clamp(hi, 0, height - 1);
                                lo = Math.Clamp(lo, hi, height - 1);
                                var p = buffer + hi * stride + x;
                                for (var y = hi; y <= lo; y++)
                                {
                                    *p = waveBgra;
                                    p += stride;
                                }
                            }
                        }
                    }
                }
            }

            _bitmap.AddDirtyRect(new Int32Rect(0, 0, width, height));
        }
        finally
        {
            _bitmap.Unlock();
        }

        _invertDirty = true;
    }

    private void EnsureInvertForSelection(Rect _)
    {
        if (_selection.IsEmpty || _bitmap is null || !_invertDirty)
        {
            return;
        }

        var dpi = UiDpi.Get(this);
        var channels = Math.Max(1, _drawChannels);
        var laneGap = channels > 1 ? 4d * dpi.DpiScaleY : 0d;
        RebuildInvertBitmap(_bitmap.PixelWidth, _bitmap.PixelHeight, dpi, channels, laneGap);
        _invertDirty = false;
    }

    private unsafe void RasterSamplePolyline(
        int* buffer,
        int stride,
        int width,
        int clipTop,
        int clipBottom,
        int channel,
        double start,
        double span,
        double ampHeight,
        double mid,
        int waveBgra)
    {
        var document = _document;
        if (document is null || span <= 0 || width <= 0)
        {
            return;
        }

        var channels = Math.Max(1, document.Channels);
        var samples = document.Interleaved;
        if (samples.Length == 0)
        {
            return;
        }

        var drawable = Math.Min(
            document.FrameCount,
            _timelineFrames > 0 ? _timelineFrames : document.FrameCount);
        var first = Math.Max(0L, (long)Math.Floor(start));
        var last = Math.Min(drawable - 1, (long)Math.Ceiling(start + span));
        if (last < first || channel < 0 || channel >= channels)
        {
            return;
        }

        var amp = ampHeight * LayerMusicDbScale.WaveAmpFraction * _ampZoom;
        var count = (int)(last - first + 1);
        int SampleY(float sample)
        {
            var y = (int)Math.Round(mid - sample * amp);
            return Math.Clamp(y, clipTop, clipBottom - 1);
        }

        double FrameToX(long frame) => (frame - start) / span * width;

        if (count == 1)
        {
            var x = (int)Math.Round(FrameToX(first));
            var off = (int)first * channels + channel;
            if ((uint)off < (uint)samples.Length)
            {
                var y = SampleY(samples[off]);
                FillVLine(buffer, stride, width, clipTop, clipBottom, x, y - 3, y + 3, waveBgra);
            }

            return;
        }

        var prevX = 0;
        var prevY = 0;
        var havePrev = false;
        for (var i = 0; i < count; i++)
        {
            var frame = first + i;
            var off = (int)frame * channels + channel;
            if ((uint)off >= (uint)samples.Length)
            {
                break;
            }

            var x = (int)Math.Round(FrameToX(frame));
            var y = SampleY(samples[off]);
            if (havePrev)
            {
                DrawThickLine(buffer, stride, width, clipTop, clipBottom, prevX, prevY, x, y, waveBgra);
            }

            prevX = x;
            prevY = y;
            havePrev = true;
        }
    }

    private static unsafe void FillVLine(
        int* buffer,
        int stride,
        int width,
        int clipTop,
        int clipBottom,
        int x,
        int y1,
        int y2,
        int color)
    {
        if ((uint)x >= (uint)width)
        {
            return;
        }

        if (y1 > y2)
        {
            (y1, y2) = (y2, y1);
        }

        y1 = Math.Max(y1, clipTop);
        y2 = Math.Min(y2, clipBottom - 1);
        if (y1 > y2)
        {
            return;
        }

        var p = buffer + y1 * stride + x;
        for (var y = y1; y <= y2; y++)
        {
            *p = color;
            p += stride;
        }
    }

    private static unsafe void DrawThickLine(
        int* buffer,
        int stride,
        int width,
        int clipTop,
        int clipBottom,
        int x0,
        int y0,
        int x1,
        int y1,
        int color)
    {
        DrawLine(buffer, stride, width, clipTop, clipBottom, x0, y0, x1, y1, color);
        DrawLine(buffer, stride, width, clipTop, clipBottom, x0, y0 + 1, x1, y1 + 1, color);
    }

    private static unsafe void DrawLine(
        int* buffer,
        int stride,
        int width,
        int clipTop,
        int clipBottom,
        int x0,
        int y0,
        int x1,
        int y1,
        int color)
    {
        var dx = Math.Abs(x1 - x0);
        var sx = x0 < x1 ? 1 : -1;
        var dy = -Math.Abs(y1 - y0);
        var sy = y0 < y1 ? 1 : -1;
        var err = dx + dy;
        while (true)
        {
            if ((uint)x0 < (uint)width && y0 >= clipTop && y0 < clipBottom)
            {
                buffer[y0 * stride + x0] = color;
            }

            if (x0 == x1 && y0 == y1)
            {
                break;
            }

            var e2 = 2 * err;
            if (e2 >= dy)
            {
                err += dy;
                x0 += sx;
            }

            if (e2 <= dx)
            {
                err += dx;
                y0 += sy;
            }
        }
    }

    private void RebuildInvertBitmap(int width, int height, DpiScale dpi, int channels, double laneGap)
    {
        if (_bitmap is null)
        {
            return;
        }

        if (_invertBitmap is null
            || _invertBitmap.PixelWidth != width
            || _invertBitmap.PixelHeight != height)
        {
            _invertBitmap = new WriteableBitmap(
                width,
                height,
                dpi.PixelsPerInchX,
                dpi.PixelsPerInchY,
                PixelFormats.Bgra32,
                null);
        }

        var needed = width * height;
        if (_invertPixels.Length < needed)
        {
            _invertPixels = new int[needed];
        }

        _bitmap.CopyPixels(new Int32Rect(0, 0, width, height), _invertPixels, width * 4, 0);
        // サラウンドと同じ反転: 波形画素→WaveSelectionWaveFill、背景→WaveSelectionBack を
        // レーン番号の ChannelSwatch で薄く色付け。縦グラデ（shadeLanes）は掛けない。
        EnsureColors();
        var selectionWave = _selectionWaveBgra;
        var selectionBack = ChannelWavePaint.Tint(
            _selectionBackBgra,
            ToBgra(ChannelSwatch.Of(_laneIndex)));
        for (var y = 0; y < height; y++)
        {
            var row = y * width;
            for (var x = 0; x < width; x++)
            {
                _invertPixels[row + x] = WaveformInvertPaint.InvertShaded(
                    _invertPixels[row + x],
                    selectionWave,
                    selectionBack,
                    y,
                    height,
                    shadeLanes: false,
                    UiThemeService.Painted,
                    channels,
                    laneGap);
            }
        }

        _invertBitmap.WritePixels(new Int32Rect(0, 0, width, height), _invertPixels, width * 4, 0);
    }

    private void EnsurePeaks(int width, bool forceInterleaved = false)
    {
        width = Math.Max(1, width);
        var stamp = PeakSourceStamp();
        if (!forceInterleaved
            && _peakWidth == width
            && _mins.Length >= width
            && stamp == _peakSourceStamp
            && stamp != 0)
        {
            return;
        }

        _peakWidth = width;
        _peakSourceStamp = stamp;
        _contentStamp = ContentSourceStamp();
        if (_document is null)
        {
            _peakChannels = 1;
            _drawChannels = 1;
            return;
        }

        var timeline = _timelineFrames > 0
            ? Math.Min(_document.FrameCount, _timelineFrames)
            : _document.FrameCount;
        if (timeline <= 0)
        {
            _peakChannels = 1;
            _drawChannels = 1;
            return;
        }

        var viewStart = (long)Math.Clamp(Math.Round(_viewStart), 0, timeline);
        var viewSpan = (long)Math.Clamp(Math.Round(ResolvedViewSpan), 1, timeline);
        var viewEnd = Math.Min(timeline, viewStart + viewSpan);
        if (viewEnd <= viewStart)
        {
            viewEnd = Math.Min(timeline, viewStart + 1);
        }

        var docChannels = Math.Max(1, _document.Channels);
        if (forceInterleaved && _document.Interleaved.Length > 0)
        {
            FillPeaksFromInterleaved(viewStart, viewEnd, width, docChannels);
            _peakChannels = docChannels;
            _drawChannels = docChannels;
            return;
        }

        var peakChannels = _document.Peaks.IsEmpty
            ? docChannels
            : Math.Max(1, _document.Peaks.Channels);
        var peaksMatch = peakChannels == docChannels;
        _peakChannels = peakChannels;
        _drawChannels = peaksMatch ? docChannels : 1;

        WaveformRasterPeaks.EnsureBufferSize(width, peakChannels, ref _mins, ref _maxs);
        var packedNeed = width * peakChannels;
        Array.Clear(_mins, 0, packedNeed);
        Array.Clear(_maxs, 0, packedNeed);
        var count = _document.Peaks.IsEmpty
            ? 0
            : _document.Peaks.ReadRangePacked(viewStart, viewEnd, width, _mins, _maxs);
        if (count <= 0)
        {
            FillPeaksFromInterleaved(viewStart, viewEnd, width, docChannels);
            _peakChannels = docChannels;
            _drawChannels = docChannels;
            return;
        }

        if (count != width)
        {
            // 返却列数が幅と違うときは packed を幅へ伸ばす（稀）。
            var srcMins = (float[])_mins.Clone();
            var srcMaxs = (float[])_maxs.Clone();
            for (var i = 0; i < width; i++)
            {
                var bucket = (int)Math.Clamp((long)i * count / width, 0, count - 1);
                var src = bucket * peakChannels;
                var dest = i * peakChannels;
                for (var ch = 0; ch < peakChannels; ch++)
                {
                    _mins[dest + ch] = srcMins[src + ch];
                    _maxs[dest + ch] = srcMaxs[src + ch];
                }
            }
        }

        if (!peaksMatch && peakChannels > 1)
        {
            ChannelMix.FoldPackedPeaksToUnion(_mins, _maxs, width, peakChannels);
            _peakChannels = 1;
            _drawChannels = 1;
        }
    }

    private void FillPeaksFromInterleaved(long viewStart, long viewEnd, int width, int channels)
    {
        WaveformRasterPeaks.EnsureBufferSize(width, channels, ref _mins, ref _maxs);
        WaveformRasterPeaks.FillFromInterleaved(
            _document!.Interleaved,
            channels,
            viewStart,
            viewEnd,
            width,
            _mins,
            _maxs);
    }

    private void EnsureColumnEdges(int width)
    {
        if (_columnYHi.Length >= width)
        {
            return;
        }

        _columnYHi = new int[width];
        _columnYLo = new int[width];
    }

    private void EnsureColors()
    {
        if (_waveBgra != 0)
        {
            return;
        }

        _waveBgra = ToBgra(Theme.Get("WaveFillBrush"));
        _zeroBgra = ToBgra(Theme.Get("WaveZeroLineBrush"));
        _selectionWaveBgra = ToBgra(Theme.Get("WaveSelectionWaveFillBrush"));
        _selectionBackBgra = ToBgra(Theme.Get("WaveSelectionBackBrush"));
    }

    private int WaveBgraForDraw()
    {
        // レーン番号バッジと同じ ChannelSwatch を、サラウンド波形と同様に WaveFill へ乗せる。
        EnsureColors();
        var tinted = ChannelWavePaint.Tint(
            _waveBgra,
            ToBgra(ChannelSwatch.Of(_laneIndex)));
        return ScaleAlpha(tinted, _waveOpacity);
    }

    private int ZeroBgraForDraw() => ScaleAlpha(_zeroBgra, Math.Max(_waveOpacity, 0.35));

    private static int ScaleAlpha(int bgra, double opacity)
    {
        if (opacity >= 0.999)
        {
            return bgra;
        }

        var a = (int)Math.Round(((bgra >>> 24) & 0xFF) * Math.Clamp(opacity, 0, 1));
        return (bgra & 0x00FFFFFF) | (a << 24);
    }

    private int PeakSourceStamp()
    {
        if (_document is null)
        {
            return 0;
        }

        var pcm = _document.Interleaved.Length;
        var peaks = _document.Peaks.IsEmpty ? 0 : 1;
        if (pcm <= 0 && peaks == 0)
        {
            return 0;
        }

        // 拡縮のたびに PCM 指紋を取り直さない（中身変化は SampleRevision で足りる）。
        return HashCode.Combine(
            pcm,
            peaks,
            (int)_document.FrameCount,
            (int)_timelineFrames,
            _document.SampleRevision,
            (int)_document.Peaks.FilledFrames,
            _document.Peaks.Channels,
            HashCode.Combine(
                BitConverter.DoubleToInt64Bits(_viewStart),
                BitConverter.DoubleToInt64Bits(ResolvedViewSpan),
                BitConverter.DoubleToInt64Bits(_ampZoom),
                BitConverter.DoubleToInt64Bits(_waveOpacity)));
    }

    private int ContentSourceStamp()
    {
        if (_document is null)
        {
            return 0;
        }

        var pcm = _document.Interleaved.Length;
        var peaks = _document.Peaks.IsEmpty ? 0 : 1;
        if (pcm <= 0 && peaks == 0)
        {
            return 0;
        }

        return HashCode.Combine(
            pcm,
            peaks,
            (int)_document.FrameCount,
            (int)_timelineFrames,
            _document.SampleRevision,
            (int)_document.Peaks.FilledFrames,
            _document.Peaks.Channels);
    }

    private static int ToBgra(Color color) =>
        color.B | (color.G << 8) | (color.R << 16) | (color.A << 24);
}
