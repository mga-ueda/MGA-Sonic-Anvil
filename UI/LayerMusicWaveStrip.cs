using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.Editing;

namespace MgaSonicAnvil.UI;

/// <summary>
/// Layer Music Checker 用の波形帯。高さは親が与える。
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
    private int _peakColumnStart;
    private int _peakColumnCount;
    private float[] _peakScratchMins = [];
    private float[] _peakScratchMaxs = [];
    private double _waveOpacity = 1;
    private IReadOnlyList<WaveMarker> _sharedMarkers = [];
    private WaveSelection _sharedLoop = WaveSelection.Empty;
    private IReadOnlyList<WaveRegion> _sharedRegions = [];
    private WaveSelection _selection = WaveSelection.Empty;
    private WriteableBitmap? _bitmap;
    private WriteableBitmap? _invertBitmap;
    private int[] _invertPixels = [];
    private bool _waveDirty = true;
    private bool _invertDirty = true;
    private int _invertColStart;
    private int _invertColEnd = -1;
    private int _contentStamp;
    /// <summary>F3 スロット番号（0始まり）。レーン番号バッジと同じ ChannelSwatch。</summary>
    private int _laneIndex;
    /// <summary>他レーン拡大中の縮小行向け。見た目だけ 1 段のモノラル表示に畳む。</summary>
    private bool _compactMono;
    private int _waveBgra;
    private int _selectionWaveBgra;
    private int _selectionBackBgra;
    private CrossfadeEditState? _crossfadeDraft;
    private WriteableBitmap? _crossfadePreBitmap;
    private WriteableBitmap? _crossfadePostBitmap;
    private int _crossfadePreKey;
    private int _crossfadePostKey;
    private float[] _crossfadeScratchMins = [];
    private float[] _crossfadeScratchMaxs = [];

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

    /// <summary>選択範囲の表示位置が変わりうるときに通知する。</summary>
    public event EventHandler? SelectionBandChanged;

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
            InvalidateCrossfadeOverlayCache();
            InvalidateVisual();
        }
    }

    /// <summary>見た目だけ 1 段のモノラル表示にしているか。</summary>
    public bool CompactMono => _compactMono;

    /// <summary>縮小表示中の見た目だけモノラル 1 段表示へ切り替える。</summary>
    public void SetCompactMono(bool compactMono)
    {
        if (_compactMono == compactMono)
        {
            return;
        }

        _compactMono = compactMono;
        MinHeight = compactMono ? 0 : DesignMetrics.LayerMusicWaveStripMinHeight;
        _waveDirty = true;
        _invertDirty = true;
        InvalidateCrossfadeOverlayCache();
        InvalidateVisual();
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
        InvalidateCrossfadeOverlayCache();
        InvalidateVisual();
        SelectionBandChanged?.Invoke(this, EventArgs.Empty);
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
        InvalidateCrossfadeOverlayCache();
        InvalidateVisual();
        SelectionBandChanged?.Invoke(this, EventArgs.Empty);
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
        InvalidateCrossfadeOverlayCache();
        InvalidateVisual();
    }

    private double ResolvedViewSpan =>
        _viewSpan > 0 ? _viewSpan : Math.Max(1d, _timelineFrames);

    public void SetSharedCues(
        IReadOnlyList<WaveMarker>? markers,
        WaveSelection sampleLoop,
        IReadOnlyList<WaveRegion>? regions = null)
    {
        _sharedMarkers = markers ?? [];
        _sharedLoop = sampleLoop.IsEmpty
            ? WaveSelection.Empty
            : sampleLoop.Clamp(_timelineFrames);
        _sharedRegions = regions ?? [];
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
        SelectionBandChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>選択範囲が描かれる横位置（この波形帯の座標）。</summary>
    internal bool TryGetSelectionBand(out double x0, out double x1)
    {
        x0 = 0;
        x1 = 0;
        var width = ActualWidth;
        var viewSpan = ResolvedViewSpan;
        if (_selection.IsEmpty || width < 2 || ActualHeight < 2 || viewSpan <= 0)
        {
            return false;
        }

        var left = (_selection.StartFrame - _viewStart) / viewSpan * width;
        var right = (_selection.EndFrame - _viewStart) / viewSpan * width;
        if (right < 0 || left > width)
        {
            return false;
        }

        x0 = Math.Clamp(left, 0, width);
        x1 = x0 + Math.Max(1, Math.Clamp(right, 0, width) - x0);
        return true;
    }

    public void RefreshAppearance()
    {
        _waveBgra = 0;
        _zeroBgra = 0;
        _waveDirty = true;
        InvalidateCrossfadeOverlayCache();
        InvalidateVisual();
    }

    public void SetCrossfadeDraft(CrossfadeEditState? draft, bool rebuildBase = true)
    {
        var wasActive = _crossfadeDraft is { IsActive: true };
        var isActive = draft is { IsActive: true };
        _crossfadeDraft = draft;
        InvalidateCrossfadeOverlayCache();
        if (rebuildBase || wasActive != isActive)
        {
            _waveDirty = true;
        }

        InvalidateVisual();
    }

    public void InvalidateCrossfadeWave(bool rebuildBase)
    {
        InvalidateCrossfadeOverlayCache();
        if (rebuildBase)
        {
            _waveDirty = true;
        }

        InvalidateVisual();
    }

    public void ClearCrossfadeCaches()
    {
        InvalidateCrossfadeOverlayCache();
        _crossfadePreBitmap = null;
        _crossfadePostBitmap = null;
        _crossfadeScratchMins = [];
        _crossfadeScratchMaxs = [];
    }

    private void InvalidateCrossfadeOverlayCache()
    {
        _crossfadePreKey = 0;
        _crossfadePostKey = 0;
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
        SelectionBandChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
        if (bounds.Width < 2 || bounds.Height < 2)
        {
            return;
        }

        var viewSpan = ResolvedViewSpan;
        foreach (var region in _sharedRegions)
        {
            MarkerRolePaint.DrawRange(
                dc,
                region.Range,
                bounds,
                _viewStart,
                viewSpan,
                "RegionWaveFillBrush");
        }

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

        DrawCrossfadeBarBackgrounds(dc, bounds, _viewStart, viewSpan);

        MarkerRolePaint.DrawBackgrounds(
            dc,
            _sharedMarkers,
            _timelineFrames,
            bounds,
            _viewStart,
            viewSpan);

        EnsureWaveform(bounds);
        if (_bitmap is not null)
        {
            dc.DrawImage(_bitmap, bounds);
        }

        DrawCrossfadeOverlaps(dc, bounds, _viewStart, viewSpan);

        EnsureInvertForSelection(bounds);
        DrawInvertedSelection(dc, bounds);
    }

    private void DrawInvertedSelection(DrawingContext dc, Rect bounds)
    {
        if (_invertBitmap is null || !TryGetSelectionBand(out var x0, out var x1))
        {
            return;
        }

        // エディタ／サラウンド本体と同じく不透明で重ねる（WaveSelectionWaveFill=#262626 が黒く見える）。
        // SelectionInvertOpacity はプレイヤー SeekAndSelectOnly 専用。
        dc.PushClip(new RectangleGeometry(new Rect(x0, 0, x1 - x0, bounds.Height)));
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
        var drawChannels = _compactMono
            ? 1
            : Math.Max(1, hasPcm ? Math.Max(1, _document!.Channels) : 1);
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
                            waveBgra,
                            dpi.DpiScaleX,
                            mixMono: _compactMono);
                    }
                }
                else
                {
                    // 包絡はピーク（なければ PCM）でエディタ同様に隣列をつなぐ。
                    EnsurePeaks(width, forceInterleaved: false);
                    drawChannels = _compactMono ? 1 : Math.Max(1, _drawChannels);
                    laneGap = drawChannels > 1 ? 4d * dpi.DpiScaleY : 0d;
                    usable = height - laneGap * (drawChannels - 1);
                    laneHeight = Math.Max(1d, usable / drawChannels);
                    var connect = WaveformView.ShouldConnectEnvelopeNeighbors(rangeFrames, width);
                    var n = Math.Min(_peakWidth, width);
                    if (n > 0 && _mins.Length >= n * _peakChannels)
                    {
                        EnsureColumnEdges(n);
                        var hasCrossfade = _crossfadeDraft is { IsActive: true } draft
                            && (draft.PreCrossfadeFrames > 0 || draft.PostCrossfadeFrames > 0);
                        var fade = hasCrossfade ? LoopFadePreview.From(_crossfadeDraft!) : default;
                        var viewSpan = ResolvedViewSpan;
                        for (var ch = 0; ch < drawChannels; ch++)
                        {
                            var top = ch * (laneHeight + laneGap);
                            var mid = top + laneHeight * 0.5;
                            var amp = laneHeight * LayerMusicDbScale.WaveAmpFraction * _ampZoom;
                            var bottom = top + laneHeight;
                            var peakCh = Math.Min(ch, _peakChannels - 1);
                            var audio0 = Math.Clamp(_peakColumnStart, 0, n);
                            var audio1 = Math.Clamp(_peakColumnStart + _peakColumnCount, audio0, n);
                            for (var x = audio0; x < audio1; x++)
                            {
                                float maxSample;
                                float minSample;
                                if (_compactMono && _peakChannels > 1)
                                {
                                    var baseIdx = x * _peakChannels;
                                    maxSample = _maxs[baseIdx];
                                    minSample = _mins[baseIdx];
                                    for (var c = 1; c < _peakChannels; c++)
                                    {
                                        if (_maxs[baseIdx + c] > maxSample)
                                        {
                                            maxSample = _maxs[baseIdx + c];
                                        }

                                        if (_mins[baseIdx + c] < minSample)
                                        {
                                            minSample = _mins[baseIdx + c];
                                        }
                                    }
                                }
                                else
                                {
                                    var index = x * _peakChannels + peakCh;
                                    maxSample = _maxs[index];
                                    minSample = _mins[index];
                                }
                                if (hasCrossfade)
                                {
                                    var frame = (long)Math.Floor(_viewStart + (x + 0.5) / width * viewSpan);
                                    var gain = WaveformView.CrossfadeBaseFadeGainAt(frame, in fade);
                                    maxSample *= gain;
                                    minSample *= gain;
                                }

                                var y1 = Math.Clamp(mid - maxSample * amp, top, bottom - 1);
                                var y2 = Math.Clamp(mid - minSample * amp, top, bottom - 1);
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

                            for (var x = audio0; x < audio1; x++)
                            {
                                var hi = _columnYHi[x];
                                var lo = _columnYLo[x];
                                if (connect && x + 1 < audio1)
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
        if (_selection.IsEmpty || _bitmap is null)
        {
            return;
        }

        SelectionInvertColumns(_bitmap.PixelWidth, out var colStart, out var colEnd);
        if (!_invertDirty
            && _invertBitmap is not null
            && colStart >= _invertColStart
            && colEnd <= _invertColEnd)
        {
            return;
        }

        var dpi = UiDpi.Get(this);
        var channels = _compactMono ? 1 : Math.Max(1, _drawChannels);
        var laneGap = channels > 1 ? 4d * dpi.DpiScaleY : 0d;
        RebuildInvertBitmap(_bitmap.PixelWidth, _bitmap.PixelHeight, dpi, channels, laneGap, colStart, colEnd);
        _invertDirty = false;
        _invertColStart = colStart;
        _invertColEnd = colEnd;
    }

    private void SelectionInvertColumns(int width, out int colStart, out int colEnd)
    {
        var viewSpan = ResolvedViewSpan;
        if (_selection.IsEmpty || viewSpan <= 0 || width <= 0)
        {
            colStart = 0;
            colEnd = width;
            return;
        }

        var c0 = (_selection.StartFrame - _viewStart) / viewSpan * width;
        var c1 = (_selection.EndFrame - _viewStart) / viewSpan * width;
        colStart = Math.Clamp((int)Math.Floor(c0) - 1, 0, width);
        colEnd = Math.Clamp((int)Math.Ceiling(c1) + 1, colStart, width);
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
        int waveBgra,
        double scaleX,
        bool mixMono = false)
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
        var hasCrossfade = _crossfadeDraft is { IsActive: true } draft
            && (draft.PreCrossfadeFrames > 0 || draft.PostCrossfadeFrames > 0);
        var fade = hasCrossfade ? LoopFadePreview.From(_crossfadeDraft!) : default;
        var count = (int)(last - first + 1);
        var safeScaleX = Math.Max(1d, scaleX);
        var collectDots = WaveformView.ShouldDrawSamplePoints(count, width / safeScaleX);
        var dotRadius = Math.Max(1, (int)Math.Round(WaveformView.SamplePointRadius * safeScaleX));
        int SampleY(float sample)
        {
            var y = (int)Math.Round(mid - sample * amp);
            return Math.Clamp(y, clipTop, clipBottom - 1);
        }

        bool TryReadSample(long frame, out float sample)
        {
            var baseOff = (int)frame * channels;
            if (mixMono && channels > 1)
            {
                if (baseOff < 0 || baseOff + channels > samples.Length)
                {
                    sample = 0f;
                    return false;
                }

                double sum = 0;
                for (var c = 0; c < channels; c++)
                {
                    sum += samples[baseOff + c];
                }

                sample = (float)(sum / channels);
                return true;
            }

            var off = baseOff + channel;
            if ((uint)off >= (uint)samples.Length)
            {
                sample = 0f;
                return false;
            }

            sample = samples[off];
            return true;
        }

        double FrameToX(long frame) => (frame - start) / span * width;

        if (count == 1)
        {
            var x = (int)Math.Round(FrameToX(first));
            if (TryReadSample(first, out var sample))
            {
                if (hasCrossfade)
                {
                    sample *= WaveformView.CrossfadeBaseFadeGainAt(first, in fade);
                }

                var y = SampleY(sample);
                FillVLine(buffer, stride, width, clipTop, clipBottom, x, y - 3, y + 3, waveBgra);
                if (collectDots)
                {
                    WaveformView.FillDot(buffer, stride, width, clipTop, clipBottom, x, y, dotRadius, waveBgra);
                }
            }

            return;
        }

        var prevX = 0;
        var prevY = 0;
        var havePrev = false;
        for (var i = 0; i < count; i++)
        {
            var frame = first + i;
            if (!TryReadSample(frame, out var sample))
            {
                break;
            }

            if (hasCrossfade)
            {
                sample *= WaveformView.CrossfadeBaseFadeGainAt(frame, in fade);
            }

            var x = (int)Math.Round(FrameToX(frame));
            var y = SampleY(sample);
            if (havePrev)
            {
                DrawThickLine(buffer, stride, width, clipTop, clipBottom, prevX, prevY, x, y, waveBgra);
            }

            prevX = x;
            prevY = y;
            havePrev = true;
            if (collectDots)
            {
                WaveformView.FillDot(buffer, stride, width, clipTop, clipBottom, x, y, dotRadius, waveBgra);
            }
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

    private void RebuildInvertBitmap(
        int width,
        int height,
        DpiScale dpi,
        int channels,
        double laneGap,
        int colStart,
        int colEnd)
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

        var xStart = Math.Clamp(colStart, 0, width);
        var xEnd = Math.Clamp(colEnd < 0 ? width : colEnd, xStart, width);

        // 波形全体をコピーし直してから選択列だけ塗る。前回塗った列は素の波形で上書きされる。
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
            for (var x = xStart; x < xEnd; x++)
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

        var docChannels = Math.Max(1, _document.Channels);
        var hasPcm = _document.Interleaved.Length > 0;
        _peakColumnStart = 0;
        _peakColumnCount = 0;
        // センターロックの先頭／末尾は窓がファイル外へ出る。音声のある列だけ埋め、空白へ伸ばさない。
        if (!TryMapLaneWaveColumns(
                _viewStart,
                ResolvedViewSpan,
                width,
                timeline,
                out var viewStart,
                out var viewEnd,
                out var columnPixel,
                out var columnCount))
        {
            _peakChannels = docChannels;
            _drawChannels = docChannels;
            ClearPackedPeaks(width, docChannels);
            return;
        }

        if (forceInterleaved && hasPcm)
        {
            FillPeaksFromInterleaved(viewStart, viewEnd, width, columnCount, columnPixel, docChannels);
            _peakChannels = docChannels;
            _drawChannels = docChannels;
            return;
        }

        var peakChannels = _document.Peaks.IsEmpty
            ? docChannels
            : Math.Max(1, _document.Peaks.Channels);
        // プレイヤー包絡は 1ch。不一致のまま畳むとレーンがモノラルになり、ピーク差し替えでステレオへ戻る。
        if (ShouldFillPeaksFromInterleaved(hasPcm, _document.Peaks.IsEmpty, peakChannels, docChannels))
        {
            FillPeaksFromInterleaved(viewStart, viewEnd, width, columnCount, columnPixel, docChannels);
            _peakChannels = docChannels;
            _drawChannels = docChannels;
            return;
        }

        var peaksMatch = peakChannels == docChannels;
        if (!peaksMatch)
        {
            // PCM が無くてもモノラル包絡は出さない。文書チャンネル数の空レーンを保つ。
            _peakChannels = docChannels;
            _drawChannels = docChannels;
            ClearPackedPeaks(width, docChannels);
            return;
        }

        _peakChannels = peakChannels;
        _drawChannels = docChannels;
        ClearPackedPeaks(width, peakChannels);

        var count = ReadPackedPeaks(viewStart, viewEnd, columnCount, peakChannels);
        if (count <= 0)
        {
            if (hasPcm)
            {
                FillPeaksFromInterleaved(viewStart, viewEnd, width, columnCount, columnPixel, docChannels);
            }

            _peakChannels = docChannels;
            _drawChannels = docChannels;
            return;
        }

        PlacePackedPeaks(columnPixel, columnCount, peakChannels, count);
    }

    /// <summary>
    /// レーン波形の列を表示窓へ対応づける。窓がファイル外へ出た列は空白のまま残す。
    /// </summary>
    internal static bool TryMapLaneWaveColumns(
        double viewStart,
        double viewSpan,
        int width,
        long timeline,
        out long frameStart,
        out long frameEnd,
        out int columnPixel,
        out int columnCount) =>
        WaveformView.TryMapWaveColumns(
            viewStart,
            viewSpan,
            width,
            timeline,
            0,
            width,
            out frameStart,
            out frameEnd,
            out columnPixel,
            out columnCount);

    private void ClearPackedPeaks(int width, int channels)
    {
        WaveformRasterPeaks.EnsureBufferSize(width, channels, ref _mins, ref _maxs);
        var packedNeed = width * Math.Max(1, channels);
        Array.Clear(_mins, 0, Math.Min(packedNeed, _mins.Length));
        Array.Clear(_maxs, 0, Math.Min(packedNeed, _maxs.Length));
    }

    private int ReadPackedPeaks(long viewStart, long viewEnd, int columnCount, int peakChannels)
    {
        columnCount = Math.Max(1, columnCount);
        var needed = columnCount * peakChannels;
        if (_peakScratchMins.Length < needed)
        {
            _peakScratchMins = new float[needed];
            _peakScratchMaxs = new float[needed];
        }

        return _document!.Peaks.ReadRangePacked(
            viewStart,
            viewEnd,
            columnCount,
            _peakScratchMins,
            _peakScratchMaxs);
    }

    private void PlacePackedPeaks(int columnPixel, int columnCount, int peakChannels, int count)
    {
        columnCount = Math.Max(1, columnCount);
        count = Math.Clamp(count, 1, columnCount);
        for (var i = 0; i < columnCount; i++)
        {
            var bucket = count == columnCount
                ? i
                : (int)Math.Clamp((long)i * count / columnCount, 0, count - 1);
            var src = bucket * peakChannels;
            var dest = (columnPixel + i) * peakChannels;
            if (dest < 0 || dest + peakChannels > _mins.Length)
            {
                continue;
            }

            for (var ch = 0; ch < peakChannels; ch++)
            {
                _mins[dest + ch] = _peakScratchMins[src + ch];
                _maxs[dest + ch] = _peakScratchMaxs[src + ch];
            }
        }

        _peakColumnStart = columnPixel;
        _peakColumnCount = columnCount;
    }

    /// <summary>
    /// ピーク無し、またはプレイヤー包絡でチャンネル数が文書と違うときは PCM 列からレーンを埋める。
    /// </summary>
    internal static bool ShouldFillPeaksFromInterleaved(
        bool hasPcm,
        bool peaksEmpty,
        int peakChannels,
        int documentChannels)
    {
        if (!hasPcm)
        {
            return false;
        }

        if (peaksEmpty)
        {
            return true;
        }

        return Math.Max(1, peakChannels) != Math.Max(1, documentChannels);
    }

    private void FillPeaksFromInterleaved(
        long viewStart,
        long viewEnd,
        int fullWidth,
        int columnCount,
        int columnPixel,
        int channels)
    {
        ClearPackedPeaks(fullWidth, channels);
        WaveformRasterPeaks.FillFromInterleaved(
            _document!.Interleaved,
            channels,
            viewStart,
            viewEnd,
            columnCount,
            _mins,
            _maxs,
            destColumnOffset: columnPixel);
        _peakColumnStart = columnPixel;
        _peakColumnCount = columnCount;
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

    private void DrawCrossfadeBarBackgrounds(DrawingContext dc, Rect wave, double viewStart, double viewSpan)
    {
        var draft = _crossfadeDraft;
        if (draft is not { IsActive: true } || draft.LoopLength <= 0 || viewSpan <= 0)
        {
            return;
        }

        if (draft.PreCrossfadeFrames > 0)
        {
            DrawCrossfadeBackgroundWash(
                dc, wave, viewStart, viewSpan, draft.PreBarRange, Theme.Get("CrossfadePreBrush"));
        }

        if (draft.PostCrossfadeFrames > 0)
        {
            DrawCrossfadeBackgroundWash(
                dc, wave, viewStart, viewSpan, draft.PostBarRange, Theme.Get("CrossfadePostBrush"));
        }
    }

    private static void DrawCrossfadeBackgroundWash(
        DrawingContext dc,
        Rect wave,
        double viewStart,
        double viewSpan,
        WaveSelection range,
        Color primary)
    {
        if (!MarkerRolePaint.TryGetVisibleRangeRect(range, wave, viewStart, viewSpan, out var bar))
        {
            return;
        }

        var wash = Color.FromArgb(0x55, primary.R, primary.G, primary.B);
        dc.DrawRectangle(WpfControlHelpers.FrozenBrush(wash), null, bar);
    }

    private void DrawCrossfadeOverlaps(DrawingContext dc, Rect wave, double viewStart, double viewSpan)
    {
        var draft = _crossfadeDraft;
        if (draft is not { IsActive: true } || _document is null || draft.LoopLength <= 0 || viewSpan <= 0)
        {
            return;
        }

        if (draft.PreCrossfadeFrames > 0)
        {
            DrawCrossfadeOverlapZone(
                dc,
                wave,
                viewStart,
                viewSpan,
                draft.PreDrawStartFrame,
                draft.PreCrossfadeFrames,
                draft.PreFlagFrame,
                Theme.Get("CrossfadePreBrush"),
                draft.PreInShape,
                isPre: true);
        }

        if (draft.PostCrossfadeFrames > 0)
        {
            DrawCrossfadeOverlapZone(
                dc,
                wave,
                viewStart,
                viewSpan,
                draft.PostDrawStartFrame,
                draft.PostCrossfadeFrames,
                draft.StartFrame,
                Theme.Get("CrossfadePostBrush"),
                draft.PostOutShape,
                isPre: false);
        }
    }

    private void DrawCrossfadeOverlapZone(
        DrawingContext dc,
        Rect wave,
        double viewStart,
        double viewSpan,
        long viewStartFrame,
        long length,
        long sourceStart,
        Color color,
        FadeShape overlayShape,
        bool isPre)
    {
        if (_document is null || length <= 0 || wave.Width < 2 || wave.Height < 4)
        {
            return;
        }

        var x0Full = (viewStartFrame - viewStart) / viewSpan * wave.Width;
        var x1Full = (viewStartFrame + length - viewStart) / viewSpan * wave.Width;
        if (x1Full <= x0Full || x1Full < 0 || x0Full > wave.Width)
        {
            return;
        }

        var x0 = Math.Max(0, x0Full);
        var x1 = Math.Min(wave.Width, x1Full);
        if (x1 <= x0)
        {
            return;
        }

        var spanX = x1Full - x0Full;
        var offset0 = Math.Clamp((long)Math.Floor((x0 - x0Full) / spanX * length), 0, length);
        var offset1 = Math.Clamp((long)Math.Ceiling((x1 - x0Full) / spanX * length), offset0, length);
        var visibleLen = offset1 - offset0;
        if (visibleLen <= 0)
        {
            return;
        }

        var dpi = UiDpi.Get(this);
        var pixelW = Math.Max(1, (int)Math.Ceiling((x1 - x0) * dpi.DpiScaleX));
        var pixelH = Math.Max(1, (int)Math.Ceiling(wave.Height * dpi.DpiScaleY));
        var fillBgra = ScaleAlpha(ToBgra(color), _waveOpacity);
        var key = HashCode.Combine(
            _document.SampleRevision,
            viewStartFrame,
            length,
            sourceStart,
            offset0,
            offset1,
            HashCode.Combine(
                pixelW,
                pixelH,
                (int)overlayShape,
                fillBgra,
                _compactMono,
                BitConverter.DoubleToInt64Bits(_ampZoom)));

        ref var cachedBitmap = ref (isPre ? ref _crossfadePreBitmap : ref _crossfadePostBitmap);
        ref var cachedKey = ref (isPre ? ref _crossfadePreKey : ref _crossfadePostKey);
        if (cachedBitmap is null
            || cachedBitmap.PixelWidth != pixelW
            || cachedBitmap.PixelHeight != pixelH
            || cachedKey != key)
        {
            if (cachedBitmap is null
                || cachedBitmap.PixelWidth != pixelW
                || cachedBitmap.PixelHeight != pixelH)
            {
                cachedBitmap = new WriteableBitmap(
                    pixelW,
                    pixelH,
                    dpi.PixelsPerInchX,
                    dpi.PixelsPerInchY,
                    PixelFormats.Bgra32,
                    null);
            }

            RasterCrossfadeOverlapBitmap(
                cachedBitmap,
                pixelW,
                pixelH,
                dpi,
                length,
                sourceStart,
                offset0,
                offset1,
                overlayShape,
                isPre,
                fillBgra);
            cachedKey = key;
        }

        dc.DrawImage(cachedBitmap, new Rect(x0, wave.Top, x1 - x0, wave.Height));
    }

    private void RasterCrossfadeOverlapBitmap(
        WriteableBitmap bitmap,
        int width,
        int height,
        DpiScale dpi,
        long totalLength,
        long sourceStart,
        long offset0,
        long offset1,
        FadeShape overlayShape,
        bool isPre,
        int fillBgra)
    {
        var document = _document!;
        var channels = Math.Max(1, document.Channels);
        var drawChannels = _compactMono ? 1 : channels;
        var visibleLen = Math.Max(1L, offset1 - offset0);
        var hasPcm = document.Interleaved.Length >= channels;
        var polyline = hasPcm && WaveformView.IsPolylineZoom(visibleLen, width);
        var laneGap = drawChannels > 1 ? 4d * dpi.DpiScaleY : 0d;
        var usable = height - laneGap * (drawChannels - 1);
        var laneHeight = Math.Max(1d, usable / drawChannels);
        var fadeIn = isPre;

        bitmap.Lock();
        try
        {
            unsafe
            {
                var buffer = (int*)bitmap.BackBuffer;
                var stride = bitmap.BackBufferStride / 4;
                new Span<int>(buffer, stride * height).Clear();

                if (polyline)
                {
                    var samples = document.Interleaved;
                    var frameCount = document.FrameCount;
                    var safeScaleX = Math.Max(1d, dpi.DpiScaleX);
                    var dotCount = (int)Math.Min(int.MaxValue, visibleLen);
                    var collectDots = WaveformView.ShouldDrawSamplePoints(dotCount, width / safeScaleX);
                    var dotRadius = Math.Max(1, (int)Math.Round(WaveformView.SamplePointRadius * safeScaleX));
                    for (var ch = 0; ch < drawChannels; ch++)
                    {
                        var top = ch * (laneHeight + laneGap);
                        var mid = top + laneHeight * 0.5;
                        var amp = laneHeight * LayerMusicDbScale.WaveAmpFraction * _ampZoom;
                        var clipTop = Math.Max(0, (int)Math.Floor(top));
                        var clipBottom = Math.Min(height, (int)Math.Ceiling(top + laneHeight));
                        if (clipBottom <= clipTop)
                        {
                            continue;
                        }

                        var prevX = 0;
                        var prevY = 0;
                        var havePrev = false;
                        for (var i = 0L; i < visibleLen; i++)
                        {
                            var rel = offset0 + i;
                            var srcFrame = sourceStart + rel;
                            if (srcFrame < 0 || srcFrame >= frameCount)
                            {
                                havePrev = false;
                                continue;
                            }

                            var baseOff = (int)srcFrame * channels;
                            float sample;
                            if (_compactMono && channels > 1)
                            {
                                if (baseOff < 0 || baseOff + channels > samples.Length)
                                {
                                    break;
                                }

                                double sum = 0;
                                for (var c = 0; c < channels; c++)
                                {
                                    sum += samples[baseOff + c];
                                }

                                sample = (float)(sum / channels);
                            }
                            else
                            {
                                var off = baseOff + ch;
                                if ((uint)off >= (uint)samples.Length)
                                {
                                    break;
                                }

                                sample = samples[off];
                            }

                            var gain = FadeCurves.GainAtFrame(overlayShape, fadeIn, rel, 0, totalLength);
                            var y = Math.Clamp((int)Math.Round(mid - sample * gain * amp), clipTop, clipBottom - 1);
                            var x = visibleLen <= 1
                                ? width / 2
                                : (int)Math.Round(i / (double)(visibleLen - 1) * (width - 1));
                            if (havePrev)
                            {
                                DrawThickLine(buffer, stride, width, clipTop, clipBottom, prevX, prevY, x, y, fillBgra);
                            }
                            else if (visibleLen == 1)
                            {
                                FillVLine(buffer, stride, width, clipTop, clipBottom, x, y - 3, y + 3, fillBgra);
                            }

                            prevX = x;
                            prevY = y;
                            havePrev = true;
                            if (collectDots)
                            {
                                WaveformView.FillDot(buffer, stride, width, clipTop, clipBottom, x, y, dotRadius, fillBgra);
                            }
                        }
                    }
                }
                else
                {
                    var src0 = Math.Clamp(sourceStart + offset0, 0, document.FrameCount);
                    var src1 = Math.Clamp(sourceStart + offset1, src0, document.FrameCount);
                    if (src1 > src0)
                    {
                        var peakCh = document.Peaks.IsEmpty ? channels : Math.Max(1, document.Peaks.Channels);
                        var usePeaks = !document.Peaks.IsEmpty && peakCh == channels;
                        var cols = Math.Max(1, width);
                        WaveformRasterPeaks.EnsureBufferSize(cols, channels, ref _crossfadeScratchMins, ref _crossfadeScratchMaxs);
                        Array.Clear(_crossfadeScratchMins, 0, cols * channels);
                        Array.Clear(_crossfadeScratchMaxs, 0, cols * channels);
                        var count = usePeaks
                            ? document.Peaks.ReadRangePacked(src0, src1, cols, _crossfadeScratchMins, _crossfadeScratchMaxs)
                            : 0;
                        if (count <= 0 && hasPcm)
                        {
                            WaveformRasterPeaks.FillFromInterleaved(
                                document.Interleaved,
                                channels,
                                src0,
                                src1,
                                cols,
                                _crossfadeScratchMins,
                                _crossfadeScratchMaxs);
                            count = cols;
                        }

                        var n = Math.Min(count, width);
                        if (n > 0)
                        {
                            EnsureColumnEdges(n);
                            var connect = WaveformView.ShouldConnectEnvelopeNeighbors(visibleLen, width);
                            for (var ch = 0; ch < drawChannels; ch++)
                            {
                                var top = ch * (laneHeight + laneGap);
                                var mid = top + laneHeight * 0.5;
                                var amp = laneHeight * LayerMusicDbScale.WaveAmpFraction * _ampZoom;
                                var bottom = top + laneHeight;
                                for (var x = 0; x < n; x++)
                                {
                                    var rel = offset0 + (long)Math.Floor((x + 0.5) / n * visibleLen);
                                    var gain = FadeCurves.GainAtFrame(overlayShape, fadeIn, rel, 0, totalLength);
                                    float maxVal;
                                    float minVal;
                                    if (_compactMono && channels > 1)
                                    {
                                        var baseIdx = x * channels;
                                        maxVal = _crossfadeScratchMaxs[baseIdx];
                                        minVal = _crossfadeScratchMins[baseIdx];
                                        for (var c = 1; c < channels; c++)
                                        {
                                            if (_crossfadeScratchMaxs[baseIdx + c] > maxVal)
                                            {
                                                maxVal = _crossfadeScratchMaxs[baseIdx + c];
                                            }

                                            if (_crossfadeScratchMins[baseIdx + c] < minVal)
                                            {
                                                minVal = _crossfadeScratchMins[baseIdx + c];
                                            }
                                        }
                                    }
                                    else
                                    {
                                        var idx = x * channels + ch;
                                        maxVal = _crossfadeScratchMaxs[idx];
                                        minVal = _crossfadeScratchMins[idx];
                                    }

                                    var y1 = Math.Clamp(mid - maxVal * gain * amp, top, bottom - 1);
                                    var y2 = Math.Clamp(mid - minVal * gain * amp, top, bottom - 1);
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
                                        *p = fillBgra;
                                        p += stride;
                                    }
                                }
                            }
                        }
                    }
                }
            }

            bitmap.AddDirtyRect(new Int32Rect(0, 0, width, height));
        }
        finally
        {
            bitmap.Unlock();
        }
    }

    private static int ToBgra(Color color) =>
        color.B | (color.G << 8) | (color.R << 16) | (color.A << 24);
}
