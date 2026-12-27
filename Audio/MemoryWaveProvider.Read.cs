using System.Globalization;
using System.Threading;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.Editing;
using NAudio.Wave;

namespace MgaSonicAnvil.Audio;

internal sealed partial class PlaybackSampleProvider
{
    public int Read(float[] buffer, int offset, int count)
    {
        int written;
        VstTransport transport;
        lock (_gate)
        {
            var projectTime = ProjectTimeSamplesNoLock();
            var latency = _vstInserts?.RefreshActiveLatency() ?? 0;
            written = ReadCore(buffer, offset, count);
            ApplyFlushFade(buffer, offset, written);
            if (_flushFadeTotal > 0)
            {
                ClearSeekFadeNoLock();
            }
            else
            {
                ApplySeekCrossfade(buffer, offset, ref written);
            }

            var playing = !_paused && !_silenceOnly;
            // バッファを書き終えた時点のソース位置＋壁時計を UI 外挿の起点にする。
            // Floor(cursor) だけだと WASAPI 等の十〜百 ms 刻みに表示が縛られる。
            if (playing)
            {
                NotePlayheadVisualNoLock();
            }

            transport = VstTransport.Live(
                playing,
                VstTransport.AudibleProjectSamples(projectTime, latency, playing));
        }

        // VST は provider ロックの外（エンジン側ロックのみ）。UI Apply と順序が交差しても死なない。
        ApplyVstInserts(buffer, offset, written, transport);

        lock (_gate)
        {
            ApplyPlaybackPitch(buffer, offset, written);
            ApplyBpmMonitorNoLock(buffer, offset, written);
        }

        // メーターは聴こえる出力と同じ（VST／ピッチ／BPM 後）。書き込みは _gate の外。
        // UI は毎描画で CursorFrame（_gate）を読むため、長い保持はスクロールのジッターになる。
        if (written > 0)
        {
            PushMeterFromOutput(buffer, offset, written);
            PushOutputLoudness(buffer, offset, written);
        }

        return written;
    }

    private int ReadCore(float[] buffer, int offset, int count)
    {
        if (_silenceOnly)
        {
            Array.Clear(buffer, offset, count);
            return count;
        }

        // 一時停止中はカーソルを進めず無音を返す。デバイスを止めないことで、
        // ドライバ／仮想ミキサの先読みが常に無音で上書きされ、次の再生で
        // 古い音が出ない（停止時に洗い流す方式）。
        if (_paused)
        {
            Array.Clear(buffer, offset, count);
            if (_scrubbing)
            {
            }

            return count;
        }

        if (_scrubbing)
        {
            return ReadScrub(buffer, offset, count);
        }

        var srcCh = Math.Max(1, _channels);
        var outCh = Math.Max(1, _outputChannels);
        var framesWanted = count / outCh;
        // WaveOut は短読みをバッファ末尾ゼロ埋めするので、リードインと実音を同じ Read で繋ぐ。
        var leadFrames = TakeOutputLeadInNoLock(buffer, offset, framesWanted, outCh);
        if (leadFrames >= framesWanted)
        {
            return leadFrames * outCh;
        }

        offset += leadFrames * outCh;
        framesWanted -= leadFrames;

        if (_usedSamples <= 0 || Ended)
        {
            if (_flushFadeTotal > 0)
            {
                Array.Clear(buffer, offset, framesWanted * outCh);
                return (leadFrames + framesWanted) * outCh;
            }

            var eofFrames = TakeEofSilenceNoLock(buffer, offset, framesWanted, outCh);
            return (leadFrames + eofFrames) * outCh;
        }

        var writtenFrames = _stream is not null
            ? ReadCoreStream(buffer, offset, framesWanted, srcCh, outCh)
            : UsesNativeRead()
                ? ReadCoreNative(buffer, offset, framesWanted, srcCh, outCh)
                : UsesShuttleRead()
                    ? ReadCoreShuttle(buffer, offset, framesWanted, srcCh, outCh)
                    : ReadCoreResampled(buffer, offset, framesWanted, srcCh, outCh);
        if (_flushFadeTotal > 0 && writtenFrames < framesWanted)
        {
            Array.Clear(buffer, offset + writtenFrames * outCh, (framesWanted - writtenFrames) * outCh);
            return (leadFrames + framesWanted) * outCh;
        }

        // 終端の短読みはそのまま返す（WaveOut はバッファ末尾をゼロ埋め、既存テストもこれに依存）。
        // EOF 無音パッドは次の Read から TakeEofSilenceNoLock で返す。
        return (leadFrames + writtenFrames) * outCh;
    }

    private int TakeOutputLeadInNoLock(float[] buffer, int offset, int framesWanted, int outCh)
    {
        if (_outputLeadInRemaining <= 0 || framesWanted <= 0)
        {
            return 0;
        }

        var frames = Math.Min(framesWanted, _outputLeadInRemaining);
        Array.Clear(buffer, offset, frames * outCh);
        _outputLeadInRemaining -= frames;
        return frames;
    }

    private int TakeEofSilenceNoLock(float[] buffer, int offset, int framesWanted, int outCh)
    {
        if (_eofSilenceRemaining <= 0 || framesWanted <= 0)
        {
            return 0;
        }

        var frames = Math.Min(framesWanted, _eofSilenceRemaining);
        Array.Clear(buffer, offset, frames * outCh);
        _eofSilenceRemaining -= frames;
        return frames;
    }

    private bool UsesNativeRead() =>
        _sourceRate == _deviceRate && Math.Abs(_playbackSpeed - 1d) < 1e-9;

    // メモリ再生の早送り／早戻し。ストリームは Read 側で先に分岐するのでここには来ない。
    private bool UsesShuttleRead() =>
        Math.Abs(_playbackSpeed) > 1.5;

    private double PlaybackStep(bool resampled) =>
        (resampled ? _sourceRate / (double)_deviceRate : 1d) * _playbackSpeed;

    private void ApplyVstInserts(float[] buffer, int offset, int written, VstTransport transport)
    {
        if (written <= 0)
        {
            return;
        }

        VstInsertEngine? engine;
        int channels;
        lock (_gate)
        {
            engine = _vstInserts;
            channels = Math.Max(1, _outputChannels);
        }

        engine?.Process(buffer, offset, written, channels, transport);
    }

    /// <summary>
    /// WaveOut / WASAPI は停止でコールバックが止まる。最後の process が再生中のままだと
    /// Melodyne がシークバーを自走させるので、止めたあと停止位置を一度送る。
    /// </summary>
    internal void NotifyVstTransportStopped()
    {
        VstInsertEngine? engine;
        int channels;
        long projectTime;
        lock (_gate)
        {
            engine = _vstInserts;
            channels = Math.Max(1, _outputChannels);
            projectTime = ProjectTimeSamplesNoLock();
        }

        if (engine is null)
        {
            return;
        }

        var silence = new float[64 * channels];
        engine.Process(silence, 0, silence.Length, channels, VstTransport.Live(false, projectTime));
    }

    private long ProjectTimeSamplesNoLock()
    {
        var sourceRate = Math.Max(1, _sourceRate);
        var deviceRate = Math.Max(1, _deviceRate);
        var frame = _sourceFrame < 0 ? 0 : _sourceFrame;
        return (long)Math.Round(frame * deviceRate / (double)sourceRate);
    }

    private void ApplyPlaybackPitch(float[] buffer, int offset, int written)
    {
        if (_playbackSemitones == 0 || written <= 0 || _paused || _silenceOnly)
        {
            return;
        }

        var channels = Math.Max(1, _outputChannels);
        if (written < channels || offset % channels != 0 || written % channels != 0)
        {
            return;
        }

        _pitch.Process(buffer, offset / channels, written / channels, channels, _deviceRate, _playbackSemitones);
    }

    private void ApplyFlushFade(float[] buffer, int offset, int count)
    {
        if (_flushFadeTotal <= 0 || count <= 0)
        {
            return;
        }

        var outCh = Math.Max(1, _outputChannels);
        var frames = count / outCh;
        for (var i = 0; i < frames; i++)
        {
            if (_flushFadeRemaining <= 0)
            {
                Array.Clear(buffer, offset + i * outCh, count - i * outCh);
                _silenceOnly = true;
                return;
            }

            var gain = _flushFadeRemaining / (float)_flushFadeTotal;
            var at = offset + i * outCh;
            for (var channel = 0; channel < outCh; channel++)
            {
                buffer[at + channel] *= gain;
            }

            _flushFadeRemaining--;
        }

        if (_flushFadeRemaining <= 0)
        {
            _silenceOnly = true;
        }
    }

    private void ApplySeekCrossfade(float[] buffer, int offset, ref int written)
    {
        if (_seekFadePhase == 0 || written <= 0)
        {
            return;
        }

        var srcCh = Math.Max(1, _channels);
        var outCh = Math.Max(1, _outputChannels);
        var frames = written / outCh;
        if (_seekFadeOutSrc.Length < srcCh)
        {
            _seekFadeOutSrc = new float[srcCh];
        }

        if (_seekFadeMix.Length < outCh)
        {
            _seekFadeMix = new float[outCh];
        }

        var outStep = PlaybackStep(_sourceRate != _deviceRate || Math.Abs(_playbackSpeed - 1d) > 1e-9);
        if (Math.Abs(outStep) < 1e-6)
        {
            outStep = outStep < 0 ? -1e-6 : 1e-6;
        }

        var i = 0;
        while (i < frames && _seekFadePhase == 1)
        {
            var t = _seekFadeFrames <= 0 ? 1f : _seekFadePos / (float)_seekFadeFrames;
            var gOut = MathF.Cos(0.5f * MathF.PI * Math.Clamp(t, 0f, 1f));
            var gIn = MathF.Sin(0.5f * MathF.PI * Math.Clamp(t, 0f, 1f));
            ReadSeekFadeOutSource(srcCh, outStep, _seekFadeOutSrc);
            Array.Clear(_seekFadeMix, 0, outCh);
            EmitFrame(_seekFadeMix, 0, 0, outCh, _seekFadeOutSrc, 1f, mixClicks: false);
            var dest = offset + i * outCh;
            for (var channel = 0; channel < outCh; channel++)
            {
                buffer[dest + channel] = _seekFadeMix[channel] * gOut + buffer[dest + channel] * gIn;
            }

            _seekFadePos++;
            i++;
            if (_seekFadePos >= _seekFadeFrames)
            {
                ClearSeekFadeNoLock();
            }
        }
    }

    private void ReadSeekFadeOutSource(int srcCh, double outStep, Span<float> dest)
    {
        if (_seekFadeOutPcmFrames > 0)
        {
            ReadSeekFadeOutPcm(srcCh, dest);
            _seekFadeOutPcmPos += outStep;
            return;
        }

        if (_seekFadeOutStream is not null)
        {
            ReadSeekFadeOutStream(srcCh, dest);
            _seekFadeOutFrame += outStep;
            return;
        }

        var frameCount = UsedFrameCountNoLock(srcCh);
        ReadShuttleSource(_seekFadeOutFrame, srcCh, frameCount, dest);
        _seekFadeOutFrame += outStep;
    }

    private void ReadSeekFadeOutPcm(int srcCh, Span<float> dest)
    {
        if (_seekFadeOutPcmFrames <= 0 || _seekFadeOutPcm.Length < srcCh)
        {
            dest.Clear();
            return;
        }

        if (UsesStreamRateConvert())
        {
            FormatConvert.ResampleFrameBandlimited(
                _seekFadeOutPcm,
                srcCh,
                _seekFadeOutPcmPos,
                _seekFadeOutPcmFrames,
                _sourceRate,
                _deviceRate,
                dest);
            return;
        }

        var index = (int)Math.Floor(_seekFadeOutPcmPos);
        if (index < 0 || index >= _seekFadeOutPcmFrames || _seekFadeOutPcm.Length < (index + 1) * srcCh)
        {
            dest.Clear();
            return;
        }

        _seekFadeOutPcm.AsSpan(index * srcCh, srcCh).CopyTo(dest);
    }

    /// <summary>
    /// 推移元ストリームもフェードインと同じソース歩幅で進める。
    /// 出力レートと違うと、1 出力フレーム＝1 ソースフレームではピッチがずれる。
    /// </summary>
    private void ReadSeekFadeOutStream(int srcCh, Span<float> dest)
    {
        var stream = _seekFadeOutStream;
        if (stream is null)
        {
            dest.Clear();
            return;
        }

        if (_seekFadeOutCached.Length < srcCh)
        {
            _seekFadeOutCached = new float[srcCh];
        }

        var want = (long)Math.Floor(_seekFadeOutFrame);
        if (want < 0)
        {
            dest.Clear();
            return;
        }

        if (_seekFadeOutCachedAt == want)
        {
            _seekFadeOutCached.AsSpan(0, srcCh).CopyTo(dest);
            return;
        }

        var skipped = 0;
        while (stream.Frame < want && skipped < 4096)
        {
            if (!stream.TryReadFrame(_seekFadeOutCached.AsSpan(0, srcCh), timeoutMs: 0))
            {
                dest.Clear();
                _seekFadeOutCachedAt = -1;
                return;
            }

            skipped++;
        }

        if (stream.Frame != want
            || !stream.TryReadFrame(_seekFadeOutCached.AsSpan(0, srcCh), timeoutMs: 0))
        {
            dest.Clear();
            _seekFadeOutCachedAt = -1;
            return;
        }

        _seekFadeOutCachedAt = want;
        _seekFadeOutCached.AsSpan(0, srcCh).CopyTo(dest);
    }

    /// <summary>
    /// ストリーム再生。プレイヤー専用。速度変更は可変速（ピッチも変わる）で、
    /// メモリ再生のピッチ据え置きグレインシャトルには触れない。
    /// </summary>
    private int ReadCoreStream(float[] buffer, int offset, int framesWanted, int srcCh, int outCh)
    {
        if (_stream is null)
        {
            return 0;
        }

        var playEndFrame = srcCh <= 0 ? 0 : _playEnd / (double)srcCh;
        var loopStartFrame = srcCh <= 0 ? 0 : _loopStart / (double)srcCh;
        var step = PlaybackStep(resampled: _sourceRate != _deviceRate || Math.Abs(_playbackSpeed - 1d) > 1e-9);
        if (Math.Abs(step) < 1e-6)
        {
            step = step < 0 ? -1e-6 : 1e-6;
        }

        if (step < 0)
        {
            return ReadCoreStreamReverse(buffer, offset, framesWanted, srcCh, outCh, step, playEndFrame, loopStartFrame);
        }

        var writtenFrames = 0;
        var source = _streamFrame.AsSpan(0, srcCh);
        _streamSkipBudget = StreamSilentSkipMaxFrames;
        _streamSkipYield = false;
        while (writtenFrames < framesWanted)
        {
            if (_streamSkipYield)
            {
                source.Clear();
                while (writtenFrames < framesWanted)
                {
                    EmitFrame(buffer, offset, writtenFrames, outCh, source, 0f);
                    writtenFrames++;
                }

                break;
            }

            if (_sourceFrame >= playEndFrame)
            {
                if (_loop && playEndFrame > loopStartFrame)
                {
                    _sourceFrame = loopStartFrame;
                    _stream.SeekFrame((long)Math.Floor(loopStartFrame), prebufferTimeoutMs: 0);
                    InvalidateStreamCursorCacheNoLock();
                    continue;
                }

                if (TryHandoffGapless(playEndFrame))
                {
                    srcCh = Math.Max(1, _channels);
                    outCh = Math.Max(1, _outputChannels);
                    playEndFrame = srcCh <= 0 ? 0 : _playEnd / (double)srcCh;
                    loopStartFrame = srcCh <= 0 ? 0 : _loopStart / (double)srcCh;
                    step = PlaybackStep(resampled: _sourceRate != _deviceRate || Math.Abs(_playbackSpeed - 1d) > 1e-9);
                    source = _streamFrame.AsSpan(0, srcCh);
                    continue;
                }

                MarkEndedNoLock();
                break;
            }

            if (TrySkipStreamSilenceNoLock(playEndFrame))
            {
                continue;
            }

            if (!TryReadStreamPlayFrameNoLock(source, srcCh))
            {
                if (TryHandoffGapless(playEndFrame))
                {
                    srcCh = Math.Max(1, _channels);
                    outCh = Math.Max(1, _outputChannels);
                    playEndFrame = srcCh <= 0 ? 0 : _playEnd / (double)srcCh;
                    loopStartFrame = srcCh <= 0 ? 0 : _loopStart / (double)srcCh;
                    step = PlaybackStep(resampled: _sourceRate != _deviceRate || Math.Abs(_playbackSpeed - 1d) > 1e-9);
                    source = _streamFrame.AsSpan(0, srcCh);
                    continue;
                }

                if (StreamExhausted(playEndFrame))
                {
                    MarkEndedNoLock();
                    break;
                }

                // 先読み不足でヘッドを進めると、次の読みがリングより先へ離れて
                // SeekFrame が _gate を握ったままポンプ再起動を待つ。無音のまま位置を保つ。
                // ジャンプ直後のフェード中だけはヘッドを止めるとシークバーが硬直する。
                source.Clear();
                while (writtenFrames < framesWanted)
                {
                    EmitFrame(buffer, offset, writtenFrames, outCh, source, 0f);
                    if (_seekFadePhase == 1)
                    {
                        _sourceFrame += step;
                    }

                    writtenFrames++;
                }

                break;
            }

            var gain = _frameGain is { } gainAt ? gainAt((long)Math.Floor(_sourceFrame)) : 1f;
            EmitFrame(buffer, offset, writtenFrames, outCh, source, gain);
            _sourceFrame += step;
            writtenFrames++;
        }

        _cursor = checked((int)Math.Clamp(_sourceFrame, 0, UsedFrameCountNoLock(srcCh)) * srcCh);
        return writtenFrames;
    }

    /// <summary>ストリーム早戻し。まとめて読んでから逆方向へ可変速再生する（シーク連打を避ける）。</summary>
    private int ReadCoreStreamReverse(
        float[] buffer,
        int offset,
        int framesWanted,
        int srcCh,
        int outCh,
        double step,
        double playEndFrame,
        double loopStartFrame)
    {
        var frameCount = FrameCountOrStreamEnd(srcCh);
        var writtenFrames = 0;
        var source = _streamFrame.AsSpan(0, srcCh);
        var chunkFrames = Math.Max(1024, (int)Math.Round(_sourceRate * StreamReverseChunkSeconds));
        var overlapFrames = Math.Max(256, (int)Math.Round(_sourceRate * StreamReverseOverlapSeconds));
        EnsureReverseLast(srcCh);
        while (writtenFrames < framesWanted)
        {
            var canLoop = _loop && playEndFrame > loopStartFrame;
            if (_sourceFrame < loopStartFrame && canLoop)
            {
                _sourceFrame = playEndFrame - (loopStartFrame - _sourceFrame);
                if (_sourceFrame >= playEndFrame)
                {
                    _sourceFrame = Math.Max(loopStartFrame, playEndFrame - 1);
                }

                ClearStreamReverseBuf();
                continue;
            }

            if (_sourceFrame <= loopStartFrame && !canLoop)
            {
                _sourceFrame = loopStartFrame;
                source.Clear();
                EmitFrame(buffer, offset, writtenFrames, outCh, source, 0f);
                writtenFrames++;
                continue;
            }

            var frame = (long)Math.Floor(_sourceFrame);
            var got = TryReadStreamReverseFrame(
                frame, srcCh, frameCount, loopStartFrame, chunkFrames, overlapFrames, source);

            if (got && UsesStreamRateConvert())
            {
                TryResampleReversePlayFrame(srcCh, source);
            }

            if (!got)
            {
                // 届くまで音声スレッドでは待たない（Seek 完了待ちは 7/9・1/3 を重くする）。
                // このコールバックの残りは無音。次のデバイス周期でチャンクを取り直す。
                source.Clear();
                while (writtenFrames < framesWanted)
                {
                    EmitFrame(buffer, offset, writtenFrames, outCh, source, 0f);
                    writtenFrames++;
                }

                break;
            }

            source.CopyTo(_streamReverseLast.AsSpan(0, srcCh));
            var gain = _frameGain is { } gainAt ? gainAt(Math.Clamp(frame, 0, Math.Max(0, frameCount - 1))) : 1f;
            EmitFrame(buffer, offset, writtenFrames, outCh, source, gain);
            _sourceFrame += step;
            writtenFrames++;
        }

        _cursor = checked((int)Math.Clamp(_sourceFrame, 0, frameCount) * srcCh);
        return writtenFrames;
    }

    /// <summary>
    /// 逆方向チャンクの中を sinc する。窓の先頭を毎フレームずらさない。
    /// 端に足りなければ整数コピーのまま（早戻しは止めない）。
    /// </summary>
    private void TryResampleReversePlayFrame(int srcCh, Span<float> dest)
    {
        if (TryResampleReverseBuf(
                _streamReverseBuf, _streamReverseBufStart, _streamReverseBufFrames, srcCh, dest))
        {
            return;
        }

        TryResampleReverseBuf(
            _streamReverseNext, _streamReverseNextStart, _streamReverseNextFrames, srcCh, dest);
    }

    private bool TryResampleReverseBuf(
        float[] buf,
        long start,
        int frames,
        int srcCh,
        Span<float> dest)
    {
        if (start < 0 || frames <= 0 || buf.Length < srcCh)
        {
            return false;
        }

        var local = _sourceFrame - start;
        if (local < 0 || local >= frames)
        {
            return false;
        }

        FormatConvert.ResampleFrameBandlimited(
            buf,
            srcCh,
            local,
            frames,
            _sourceRate,
            _deviceRate,
            dest);
        return true;
    }

    private bool TryReadStreamReverseFrame(
        long frame,
        int srcCh,
        long frameCount,
        double loopStartFrame,
        int chunkFrames,
        int overlapFrames,
        Span<float> dest)
    {
        if (frame < 0 || frame >= frameCount)
        {
            dest.Clear();
            return false;
        }

        var fromCurrent = TryCopyReverseBuf(frame, _streamReverseBufStart, _streamReverseBufFrames, _streamReverseBuf, srcCh, dest);
        if (fromCurrent)
        {
            // 今のチャンクがメモリにあるときだけ次を先読みする。先にシークするとポンプを奪う。
            PrefetchStreamReverseNext(frame, srcCh, frameCount, loopStartFrame, chunkFrames, overlapFrames);
        }

        var nextIndex = (int)(frame - _streamReverseNextStart);
        var fromNext = _streamReverseNextStart >= 0
            && _streamReverseNextFrames > 0
            && _streamReverseNext.Length >= srcCh
            && (uint)nextIndex < (uint)_streamReverseNextFrames;
        if (fromCurrent && fromNext)
        {
            var t = overlapFrames <= 0
                ? 0f
                : Math.Clamp((frame - _streamReverseBufStart) / (float)overlapFrames, 0f, 1f);
            var gCurrent = MathF.Sin(0.5f * MathF.PI * t);
            var gNext = MathF.Cos(0.5f * MathF.PI * t);
            var nextAt = nextIndex * srcCh;
            for (var i = 0; i < srcCh; i++)
            {
                dest[i] = dest[i] * gCurrent + _streamReverseNext[nextAt + i] * gNext;
            }

            return true;
        }

        if (fromCurrent)
        {
            return true;
        }

        if (fromNext)
        {
            _streamReverseNext.AsSpan(nextIndex * srcCh, srcCh).CopyTo(dest);
            if (frame < _streamReverseBufStart)
            {
                PromoteReverseNext();
            }

            return true;
        }

        return FillStreamReverseCurrent(frame, srcCh, frameCount, loopStartFrame, chunkFrames, dest);
    }

    private static bool TryCopyReverseBuf(
        long frame,
        long start,
        int filled,
        float[] buf,
        int srcCh,
        Span<float> dest)
    {
        var index = (int)(frame - start);
        if (start < 0 || filled <= 0 || buf.Length < srcCh || (uint)index >= (uint)filled)
        {
            return false;
        }

        buf.AsSpan(index * srcCh, srcCh).CopyTo(dest);
        return true;
    }

    private bool FillStreamReverseCurrent(
        long frame,
        int srcCh,
        long frameCount,
        double loopStartFrame,
        int chunkFrames,
        Span<float> dest)
    {
        var end = frame;
        if (UsesStreamRateConvert())
        {
            end = Math.Min(frameCount - 1, frame + FormatConvert.ResampleMargin(_sourceRate, _deviceRate));
        }

        // 時刻シークが手前に着地しても、再生ヘッドのサンプルが窓に残るようにする。
        var alignSlack = Math.Max(0, (int)Math.Round(_sourceRate * 0.08));
        end = Math.Min(frameCount - 1, end + alignSlack);

        var start = Math.Max((long)Math.Floor(loopStartFrame), frame - chunkFrames + 1);
        start = Math.Clamp(start, 0, Math.Max(0, frameCount - 1));
        end = Math.Clamp(end, start, Math.Max(0, frameCount - 1));
        FillReverseWindow(
            ref _streamReverseBuf,
            ref _streamReverseBufStart,
            ref _streamReverseBufFrames,
            start,
            end,
            frame,
            srcCh);
        var index = (int)(frame - _streamReverseBufStart);
        if (_streamReverseBufFrames <= 0 || (uint)index >= (uint)_streamReverseBufFrames)
        {
            dest.Clear();
            return false;
        }

        _streamReverseBuf.AsSpan(index * srcCh, srcCh).CopyTo(dest);
        return true;
    }

    private void PrefetchStreamReverseNext(
        long frame,
        int srcCh,
        long frameCount,
        double loopStartFrame,
        int chunkFrames,
        int overlapFrames)
    {
        if (_streamReverseBufFrames <= 0 || _streamReverseBufStart < 0)
        {
            return;
        }

        // 後ろ向きに進むので、チャンク先頭に近づいたら次を先に埋める。
        // 早すぎる先読みは本チャンク充填中の Seek とぶつかるので overlap 付近に留める。
        if (frame - _streamReverseBufStart > overlapFrames * 2)
        {
            return;
        }

        var loopStart = (long)Math.Floor(loopStartFrame);
        var nextEnd = Math.Min(frameCount - 1, _streamReverseBufStart + overlapFrames - 1);
        var nextStart = Math.Max(loopStart, nextEnd - chunkFrames + 1);
        nextStart = Math.Clamp(nextStart, 0, Math.Max(0, frameCount - 1));
        if (nextStart >= _streamReverseBufStart)
        {
            return;
        }

        FillReverseWindow(
            ref _streamReverseNext,
            ref _streamReverseNextStart,
            ref _streamReverseNextFrames,
            nextStart,
            nextEnd,
            nextEnd,
            srcCh);
    }

    private void FillReverseWindow(
        ref float[] buf,
        ref long bufStart,
        ref int bufFrames,
        long start,
        long end,
        long mustContain,
        int srcCh)
    {
        var len = (int)(end - start + 1);
        if (len <= 0)
        {
            return;
        }

        if (bufFrames >= len && mustContain >= bufStart && mustContain < bufStart + bufFrames)
        {
            return;
        }

        var need = len * srcCh;
        if (buf.Length < need)
        {
            buf = new float[need];
        }

        long filledFrom;
        if (bufStart == start)
        {
            filledFrom = start + bufFrames;
        }
        else
        {
            Array.Clear(buf, 0, need);
            bufStart = start;
            bufFrames = 0;
            filledFrom = start;
        }

        // Seek / プリロールは FillStreamReverseRange 側。ここで Seek するとプライミング捨てが効かない。
        bufFrames += FillStreamReverseRange(buf, start, filledFrom, end, srcCh);
        if (bufFrames >= len && bufStart == start)
        {
            TryAlignReverseBuf(buf, ref bufStart, bufFrames, mustContain, srcCh);
        }
    }

    private void PromoteReverseNext()
    {
        _streamReverseBuf = _streamReverseNext;
        _streamReverseBufStart = _streamReverseNextStart;
        _streamReverseBufFrames = _streamReverseNextFrames;
        _streamReverseNext = [];
        _streamReverseNextStart = -1;
        _streamReverseNextFrames = 0;
    }

    private int FillStreamReverseRange(float[] buf, long start, long from, long end, int srcCh)
    {
        if (_stream is null || from > end)
        {
            return 0;
        }

        var want = (int)(end - from + 1);
        if (want <= 0)
        {
            return 0;
        }

        // 連続読みならそのまま。Seek が要るときだけ手前をデコードしてプライミングを捨てる。
        // 未着で return 0 したあと、同じ窓へ毎回流 Seek するとリングが毎回空になり永久に埋まらない。
        if (_stream.Frame != from)
        {
            var preroll = Math.Max(0, (int)Math.Round(_sourceRate * StreamReversePrerollSeconds));
            var decodeFrom = Math.Max(0, from - preroll);
            if (_stream.Frame < decodeFrom || _stream.Frame > from)
            {
                _stream.SeekFrame(decodeFrom, prebufferTimeoutMs: 0);
                InvalidateStreamCursorCacheNoLock();
            }

            if (_stream.Frame < from
                && !DiscardStreamReversePreroll(from - _stream.Frame, srcCh))
            {
                return 0;
            }
        }

        var got = _stream.ReadFrames(buf, (int)(from - start) * srcCh, want, timeoutMs: 0);
        if (got > 0)
        {
            InvalidateStreamCursorCacheNoLock();
        }

        return got;
    }

    /// <summary>早戻し Seek 後の手前フレームを捨てる。未着なら false（次コールで Seek せず続きを待つ）。</summary>
    private bool DiscardStreamReversePreroll(long frames, int srcCh)
    {
        if (_stream is null || frames <= 0)
        {
            return true;
        }

        var remaining = (int)Math.Min(frames, int.MaxValue);
        var chunk = Math.Min(remaining, 2048);
        var need = chunk * srcCh;
        if (_streamReversePrerollScratch.Length < need)
        {
            _streamReversePrerollScratch = new float[need];
        }

        while (remaining > 0)
        {
            var take = Math.Min(remaining, chunk);
            var got = _stream.ReadFrames(_streamReversePrerollScratch, 0, take, timeoutMs: 0);
            if (got <= 0)
            {
                return false;
            }

            InvalidateStreamCursorCacheNoLock();
            remaining -= got;
        }

        return true;
    }

    private void EnsureReverseLast(int srcCh)
    {
        if (_streamReverseLast.Length < srcCh)
        {
            _streamReverseLast = new float[srcCh];
        }
    }

    private void ClearStreamReverseBuf()
    {
        _streamReverseBufStart = -1;
        _streamReverseBufFrames = 0;
        _streamReverseNextStart = -1;
        _streamReverseNextFrames = 0;
    }

    private void InvalidateStreamRecentNoLock()
    {
        _streamRecentValid = false;
        _streamRecentCount = 0;
        _streamRecentWrite = 0;
        _streamRecentNext = -1;
    }

    private void NoteStreamRecentFrame(long frame, ReadOnlySpan<float> pcm)
    {
        if (_playbackSpeed < 0 || pcm.Length <= 0)
        {
            return;
        }

        var srcCh = pcm.Length;
        if (!_streamRecentValid || frame != _streamRecentNext || _streamRecentChannels != srcCh)
        {
            _streamRecentValid = true;
            _streamRecentChannels = srcCh;
            _streamRecentNext = frame;
            _streamRecentCount = 0;
            _streamRecentWrite = 0;
        }

        var need = StreamRecentMaxFrames * srcCh;
        if (_streamRecentPcm.Length < need)
        {
            _streamRecentPcm = new float[need];
        }

        pcm.CopyTo(_streamRecentPcm.AsSpan(_streamRecentWrite * srcCh, srcCh));
        _streamRecentWrite++;
        if (_streamRecentWrite >= StreamRecentMaxFrames)
        {
            _streamRecentWrite = 0;
        }

        if (_streamRecentCount < StreamRecentMaxFrames)
        {
            _streamRecentCount++;
        }

        _streamRecentNext = frame + 1;
    }

    private bool CopyStreamRecentTail(int frames, float[] dest)
    {
        if (!_streamRecentValid || frames <= 0 || _streamRecentCount < frames)
        {
            return false;
        }

        var srcCh = Math.Max(1, _streamRecentChannels);
        var start = _streamRecentWrite - frames;
        if (start < 0)
        {
            start += StreamRecentMaxFrames;
        }

        var first = Math.Min(frames, StreamRecentMaxFrames - start);
        _streamRecentPcm.AsSpan(start * srcCh, first * srcCh).CopyTo(dest);
        if (first < frames)
        {
            _streamRecentPcm.AsSpan(0, (frames - first) * srcCh).CopyTo(dest.AsSpan(first * srcCh));
        }

        return true;
    }

    /// <summary>
    /// 早戻し窓の中から、順再生で読んだ末尾を探す。
    /// 見つかったら bufStart をそのフレーム番号へずらす。
    /// </summary>
    private void TryAlignReverseBuf(float[] buf, ref long bufStart, int bufFrames, long endFrame, int srcCh)
    {
        if (bufFrames < StreamReverseAlignFrames || srcCh <= 0 || !_streamRecentValid)
        {
            return;
        }

        var needleFrames = Math.Min(StreamReverseAlignFrames, _streamRecentCount);
        if (needleFrames < 64)
        {
            return;
        }

        var needleStart = _streamRecentNext - needleFrames;
        var maxLag = Math.Min(bufFrames - needleFrames, Math.Max(256, _sourceRate / 8));
        if (maxLag <= 0)
        {
            return;
        }

        var needle = _streamReversePrerollScratch;
        var needleSamples = needleFrames * srcCh;
        if (needle.Length < needleSamples)
        {
            needle = new float[needleSamples];
            _streamReversePrerollScratch = needle;
        }

        if (!CopyStreamRecentTail(needleFrames, needle))
        {
            return;
        }

        if (!TryFindAlignDelta(
                buf,
                bufFrames,
                bufStart,
                needle,
                needleFrames,
                needleStart,
                srcCh,
                maxLag,
                out var delta))
        {
            return;
        }

        var aligned = bufStart + delta;
        if (endFrame < aligned || endFrame >= aligned + bufFrames)
        {
            return;
        }

        bufStart = aligned;
    }

    /// <summary>
    /// haystack の中で needle が最も合う位置を探し、haystackStart に足す差分を返す。
    /// 正の差分は、サンプルがラベルより後ろの音である（シークが遅れた）。
    /// </summary>
    internal static bool TryFindAlignDelta(
        ReadOnlySpan<float> haystack,
        int haystackFrames,
        long haystackStart,
        ReadOnlySpan<float> needle,
        int needleFrames,
        long needleStart,
        int channels,
        int maxLag,
        out int deltaFrames)
    {
        deltaFrames = 0;
        channels = Math.Max(1, channels);
        if (needleFrames < 64
            || haystackFrames < needleFrames
            || haystack.Length < haystackFrames * channels
            || needle.Length < needleFrames * channels)
        {
            return false;
        }

        var peak = 0f;
        for (var i = 0; i < needleFrames * channels; i++)
        {
            peak = Math.Max(peak, Math.Abs(needle[i]));
        }

        if (peak < 1e-4f)
        {
            return false;
        }

        var claimed = (int)(needleStart - haystackStart);
        maxLag = Math.Max(0, maxLag);
        var bestLag = 0;
        var best = float.MaxValue;
        var second = float.MaxValue;
        ScoreAlignLags(haystack, needle, needleFrames, channels, claimed, haystackFrames, -maxLag, maxLag, 4, ref bestLag, ref best, ref second);
        ScoreAlignLags(haystack, needle, needleFrames, channels, claimed, haystackFrames, bestLag - 4, bestLag + 4, 1, ref bestLag, ref best, ref second);

        if (best > 0.05f)
        {
            return false;
        }

        // 谷が広いときは無音や周期音の誤認なので、ずらさない。
        if (best > 0.003f && second < float.MaxValue && second - best < 0.004f)
        {
            return false;
        }

        deltaFrames = -bestLag;
        return true;
    }

    private static void ScoreAlignLags(
        ReadOnlySpan<float> haystack,
        ReadOnlySpan<float> needle,
        int needleFrames,
        int channels,
        int claimed,
        int haystackFrames,
        int lagFrom,
        int lagTo,
        int step,
        ref int bestLag,
        ref float best,
        ref float second)
    {
        step = Math.Max(1, step);
        for (var lag = lagFrom; lag <= lagTo; lag += step)
        {
            var index = claimed + lag;
            if (index < 0 || index + needleFrames > haystackFrames)
            {
                continue;
            }

            var mae = MeanAbsDiff(haystack, index * channels, needle, needleFrames * channels);
            if (mae < best)
            {
                second = best;
                best = mae;
                bestLag = lag;
            }
            else if (mae < second)
            {
                second = mae;
            }
        }
    }

    private static float MeanAbsDiff(ReadOnlySpan<float> haystack, int haystackOffset, ReadOnlySpan<float> needle, int samples)
    {
        var sum = 0d;
        for (var i = 0; i < samples; i++)
        {
            sum += Math.Abs(haystack[haystackOffset + i] - needle[i]);
        }

        return (float)(sum / Math.Max(1, samples));
    }

    private long FrameCountOrStreamEnd(int srcCh) =>
        _stream?.FrameCount ?? UsedFrameCountNoLock(srcCh);

    private bool UsesStreamRateConvert() =>
        _sourceRate != _deviceRate;

    private void InvalidateStreamSrcWinNoLock()
    {
        _streamSrcWinStart = -1;
        _streamSrcWinFrames = 0;
    }

    private void InvalidateStreamCursorCacheNoLock()
    {
        _streamCachedAt = -1;
        InvalidateStreamSrcWinNoLock();
    }

    private bool StreamSrcWinContainsFrame(long frame) =>
        _streamSrcWinStart >= 0
        && frame >= _streamSrcWinStart
        && frame < _streamSrcWinStart + _streamSrcWinFrames;

    private bool TryCopyStreamSrcWin(long frame, Span<float> dest)
    {
        var srcCh = Math.Max(1, _channels);
        var index = (int)(frame - _streamSrcWinStart);
        if (!StreamSrcWinContainsFrame(frame)
            || dest.Length < srcCh
            || _streamSrcWin.Length < (index + 1) * srcCh)
        {
            return false;
        }

        _streamSrcWin.AsSpan(index * srcCh, srcCh).CopyTo(dest);
        return true;
    }

    private void EnsureStreamSrcWinCapacity(int frames, int srcCh)
    {
        srcCh = Math.Max(1, srcCh);
        var capFrames = _streamSrcWin.Length / srcCh;
        if (capFrames >= frames)
        {
            return;
        }

        var nextFrames = Math.Max(frames, Math.Max(64, capFrames * 2));
        var next = new float[nextFrames * srcCh];
        if (_streamSrcWinFrames > 0 && _streamSrcWin.Length >= _streamSrcWinFrames * srcCh)
        {
            Array.Copy(_streamSrcWin, next, _streamSrcWinFrames * srcCh);
        }

        _streamSrcWin = next;
    }

    private void DropStreamSrcWinBefore(long from, int srcCh)
    {
        var drop = (int)(from - _streamSrcWinStart);
        if (drop <= 0)
        {
            return;
        }

        var remain = _streamSrcWinFrames - drop;
        if (remain <= 0)
        {
            _streamSrcWinStart = from;
            _streamSrcWinFrames = 0;
            return;
        }

        Array.Copy(_streamSrcWin, drop * srcCh, _streamSrcWin, 0, remain * srcCh);
        _streamSrcWinStart = from;
        _streamSrcWinFrames = remain;
    }

    private bool FillStreamSrcWinToNoLock(long toInclusive, int srcCh)
    {
        while (_streamSrcWinStart + _streamSrcWinFrames <= toInclusive)
        {
            var frame = _streamSrcWinStart + _streamSrcWinFrames;
            EnsureStreamSrcWinCapacity(_streamSrcWinFrames + 1, srcCh);
            var dest = _streamSrcWin.AsSpan(_streamSrcWinFrames * srcCh, srcCh);
            if (!ReadStreamFrameRawNoLock(frame, dest))
            {
                return _streamSrcWinFrames > 0;
            }

            if (_streamCached.Length < srcCh)
            {
                _streamCached = new float[srcCh];
            }

            dest.CopyTo(_streamCached.AsSpan(0, srcCh));
            _streamCachedAt = frame;
            _streamSrcWinFrames++;
        }

        return true;
    }

    private bool EnsureStreamSrcWinNoLock(long from, long to, int srcCh)
    {
        if (_stream is null || srcCh <= 0)
        {
            return false;
        }

        var maxFrame = Math.Max(0, UsedFrameCountNoLock(srcCh) - 1);
        from = Math.Clamp(from, 0, maxFrame);
        to = Math.Clamp(to, from, maxFrame);
        var streamPos = _stream.Frame;
        if (_streamSrcWinStart >= 0 && _streamSrcWinFrames > 0)
        {
            var winEnd = _streamSrcWinStart + _streamSrcWinFrames;
            if (from < _streamSrcWinStart)
            {
                // 左側が足りなくても巻き戻しシークしない。範囲外は sinc が 0 として畳む。
                from = _streamSrcWinStart;
                if (to < from)
                {
                    to = from;
                }
            }

            if (from >= _streamSrcWinStart && from < winEnd)
            {
                DropStreamSrcWinBefore(from, srcCh);
            }
            else
            {
                InvalidateStreamSrcWinNoLock();
                _streamSrcWinStart = Math.Clamp(Math.Max(from, streamPos), 0, maxFrame);
                _streamSrcWinFrames = 0;
            }
        }
        else
        {
            _streamSrcWinStart = Math.Clamp(Math.Max(from, streamPos), 0, maxFrame);
            _streamSrcWinFrames = 0;
        }

        var slackTo = Math.Min(maxFrame, Math.Max(to, _streamSrcWinStart) + StreamSrcWinSlack);
        FillStreamSrcWinToNoLock(slackTo, srcCh);
        return _streamSrcWinFrames > 0;
    }

    private bool TryReadStreamPlayFrameNoLock(Span<float> dest, int srcCh)
    {
        if (!UsesStreamRateConvert())
        {
            return EnsureStreamFrameNoLock((long)Math.Floor(_sourceFrame), dest);
        }

        var pad = FormatConvert.ResampleMargin(_sourceRate, _deviceRate);
        var center = (long)Math.Floor(_sourceFrame);
        EnsureStreamSrcWinNoLock(center - pad, center + pad, srcCh);
        if (_streamSrcWinFrames <= 0 || _streamSrcWinStart < 0)
        {
            dest.Clear();
            return false;
        }

        FormatConvert.ResampleFrameBandlimited(
            _streamSrcWin,
            srcCh,
            _sourceFrame - _streamSrcWinStart,
            _streamSrcWinFrames,
            _sourceRate,
            _deviceRate,
            dest);
        return true;
    }

    /// <summary>
    /// リングから 1 フレーム読む。音声スレッドでは巻き戻しシークしない。
    /// </summary>
    private bool ReadStreamFrameRawNoLock(long frame, Span<float> dest)
    {
        if (_stream is null)
        {
            dest.Clear();
            return false;
        }

        var current = _stream.Frame;
        if (frame < current)
        {
            dest.Clear();
            return false;
        }

        if (frame > current)
        {
            if (frame - current > 4096)
            {
                dest.Clear();
                return false;
            }

            while (_stream.Frame < frame)
            {
                var skipped = _stream.Frame;
                if (!_stream.TryReadFrame(_streamCached.AsSpan(0, _channels), timeoutMs: 0))
                {
                    dest.Clear();
                    return false;
                }

                NoteStreamRecentFrame(skipped, _streamCached.AsSpan(0, _channels));
            }
        }

        var readAt = _stream.Frame;
        if (!_stream.TryReadFrame(dest, timeoutMs: 0))
        {
            dest.Clear();
            return false;
        }

        NoteStreamRecentFrame(readAt, dest);
        return true;
    }

    private bool EnsureStreamFrameNoLock(long frame, Span<float> dest)
    {
        if (_stream is null)
        {
            dest.Clear();
            return false;
        }

        if (frame < 0 || frame >= UsedFrameCountNoLock(_channels))
        {
            dest.Clear();
            return false;
        }

        if (TryCopyStreamSrcWin(frame, dest))
        {
            return true;
        }

        if (_streamCachedAt == frame)
        {
            _streamCached.AsSpan(0, _channels).CopyTo(dest);
            return true;
        }

        EnsureStreamSrcWinNoLock(frame, frame, Math.Max(1, _channels));
        if (!TryCopyStreamSrcWin(frame, dest))
        {
            dest.Clear();
            _streamCachedAt = -1;
            return false;
        }

        if (_streamCached.Length < dest.Length)
        {
            _streamCached = new float[Math.Max(_channels, dest.Length)];
        }

        dest.CopyTo(_streamCached.AsSpan(0, dest.Length));
        _streamCachedAt = frame;
        return true;
    }

    private bool TrySkipStreamSilenceNoLock(double playEndFrame)
    {
        if (_stream is null || !_silentSkip || Math.Abs(_playbackSpeed - 1d) > 1e-9)
        {
            return false;
        }

        var start = (long)Math.Floor(_sourceFrame);
        var end = (long)Math.Floor(playEndFrame);
        if (start < 0 || start >= end)
        {
            return false;
        }

        // ピークのバケットへ CurrentTime で飛ばすと、MP3 はデコード位置がバーより先に出る。
        // リングの実サンプルを捨てて進むと、波形と同じ順デコードの位置のままになる。
        return TrySkipStreamSilenceFromRingNoLock(start, end);
    }

    private bool TrySkipStreamSilenceFromRingNoLock(long start, long end)
    {
        if (_stream is null)
        {
            return false;
        }

        if (_streamSkipBudget <= 0)
        {
            _streamSkipYield = true;
            return true;
        }

        var dest = _streamFrame.AsSpan(0, _channels);
        if (!EnsureStreamFrameNoLock(start, dest) || !IsScratchFrameSilent())
        {
            return false;
        }

        // 瞬間無音だけではトーンのゼロ交差を落とす。先の 50ms も谷なら本格的な無音。
        var hold = SilentSkip.PeakHoldFrames(_sourceRate);
        if (!_stream.TryPeekAbsPeak(0, hold, out var ahead) || ahead >= _silentSkipLinear)
        {
            return false;
        }

        var frame = start;
        var skipped = 0;
        var maxSkip = _streamSkipBudget;
        while (frame < end && skipped < maxSkip)
        {
            if (!EnsureStreamFrameNoLock(frame, dest))
            {
                break;
            }

            if (!IsScratchFrameSilent())
            {
                _sourceFrame = frame;
                return skipped > 0;
            }

            frame++;
            skipped++;
        }

        if (skipped <= 0)
        {
            return false;
        }

        _streamSkipBudget -= skipped;
        _sourceFrame = frame;
        _cursor = CursorSampleFromFrame(frame);
        if (frame < end && _streamSkipBudget <= 0)
        {
            _streamSkipYield = true;
        }

        return true;
    }

    private int CursorSampleFromFrame(long frame)
    {
        var srcCh = Math.Max(1, _channels);
        var maxFrame = UsedFrameCountNoLock(srcCh);
        return checked((int)Math.Clamp(frame, 0, maxFrame) * srcCh);
    }

    private bool IsScratchFrameSilent()
    {
        var floor = Math.Max(0f, _silentSkipLinear);
        for (var i = 0; i < _channels; i++)
        {
            if (!ChannelSolo.Contains(_soloMask, i))
            {
                continue;
            }

            if (Math.Abs(_streamFrame[i]) >= floor)
            {
                return false;
            }
        }

        return true;
    }

    private int ReadCoreNative(float[] buffer, int offset, int framesWanted, int srcCh, int outCh)
    {
        var writtenFrames = 0;
        var exitMixedFrames = 0;
        _cursor = checked((int)_sourceFrame * srcCh);
        while (writtenFrames < framesWanted)
        {
            if (_cursor >= _playEnd)
            {
                if (_loop && _playEnd > _loopStart)
                {
                    // 折り返し前までの Exit を先に乗せてから、Exit を -E 先頭から（再）開始する。
                    MixExitLayer(buffer, offset, exitMixedFrames, writtenFrames, srcCh, outCh, resampled: false);
                    exitMixedFrames = writtenFrames;
                    _cursor = _loopStart;
                    _sourceFrame = _loopStart / (double)srcCh;
                    BeginExitOnLoopWrapNoLock();
                    continue;
                }

                if (TryConsumeGaplessNoLock())
                {
                    srcCh = Math.Max(1, _channels);
                    outCh = Math.Max(1, _outputChannels);
                    _cursor = checked((int)_sourceFrame * srcCh);
                    continue;
                }

                MarkEndedNoLock();
                break;
            }

            if (TrySkipSilenceNoLock(srcCh, _cursor / srcCh))
            {
                continue;
            }

            var frames = Math.Min(framesWanted - writtenFrames, (_playEnd - _cursor) / srcCh);
            if (frames <= 0)
            {
                MarkEndedNoLock();
                break;
            }

            var skipArmed = SilentSkipArmedNoLock();
            for (var i = 0; i < frames; i++)
            {
                if (i > 0
                    && skipArmed
                    && SilentSkip.IsFrameSilent(
                        _samples,
                        srcCh,
                        _cursor / srcCh,
                        _silentSkipLinear,
                        _soloMask,
                        SilentSkip.PeakWindowRadiusFrames(_sourceRate)))
                {
                    break;
                }

                EmitSourceFrame(buffer, offset, writtenFrames, srcCh, outCh, _cursor, _cursor / srcCh);
                _cursor += srcCh;
                writtenFrames++;
            }
        }

        _sourceFrame = srcCh <= 0 ? 0 : _cursor / (double)srcCh;
        MixExitLayer(buffer, offset, exitMixedFrames, writtenFrames, srcCh, outCh, resampled: false);
        return writtenFrames;
    }

    private int ReadCoreResampled(float[] buffer, int offset, int framesWanted, int srcCh, int outCh)
    {
        var playEndFrame = srcCh <= 0 ? 0 : _playEnd / (double)srcCh;
        var loopStartFrame = srcCh <= 0 ? 0 : _loopStart / (double)srcCh;
        var frameCount = UsedFrameCountNoLock(srcCh);
        var step = PlaybackStep(resampled: true);
        var writtenFrames = 0;
        var exitMixedFrames = 0;
        Span<float> frame = stackalloc float[ChannelLayout.MaxChannels];
        var source = frame[..Math.Min(srcCh, ChannelLayout.MaxChannels)];
        while (writtenFrames < framesWanted)
        {
            if (step < 0)
            {
                var canLoop = _loop && playEndFrame > loopStartFrame;
                if (_sourceFrame < loopStartFrame && canLoop)
                {
                    _sourceFrame = playEndFrame - (loopStartFrame - _sourceFrame);
                    if (_sourceFrame >= playEndFrame)
                    {
                        _sourceFrame = Math.Max(loopStartFrame, playEndFrame - 1);
                    }

                    continue;
                }

                if (_sourceFrame <= loopStartFrame && !canLoop)
                {
                    _sourceFrame = loopStartFrame;
                    source.Clear();
                    EmitFrame(buffer, offset, writtenFrames, outCh, source, 0f);
                    writtenFrames++;
                    continue;
                }
            }
            else if (_sourceFrame >= playEndFrame)
            {
                if (_loop && playEndFrame > loopStartFrame)
                {
                    // 折り返し前までの Exit を先に乗せてから、Exit を -E 先頭から（再）開始する。
                    MixExitLayer(buffer, offset, exitMixedFrames, writtenFrames, srcCh, outCh, resampled: true);
                    exitMixedFrames = writtenFrames;
                    _sourceFrame = loopStartFrame;
                    BeginExitOnLoopWrapNoLock();
                    continue;
                }

                if (TryConsumeGaplessNoLock())
                {
                    srcCh = Math.Max(1, _channels);
                    outCh = Math.Max(1, _outputChannels);
                    playEndFrame = srcCh <= 0 ? 0 : _playEnd / (double)srcCh;
                    loopStartFrame = srcCh <= 0 ? 0 : _loopStart / (double)srcCh;
                    frameCount = UsedFrameCountNoLock(srcCh);
                    step = PlaybackStep(resampled: true);
                    continue;
                }

                MarkEndedNoLock();
                break;
            }

            if (TrySkipSilenceNoLock(srcCh, (long)Math.Floor(_sourceFrame)))
            {
                continue;
            }

            // ホールドだと折り返しイメージ（ジャリつく偽の高域）が乗る。帯域制限補間で再構成する。
            // フェード調整のプリ／ポストはネイティブ経路と同じくここで合成する（44100→48000 等でも効かせる）。
            FillResampledSourceWithLoopFade(source, srcCh, _sourceFrame, frameCount);
            var gain = ResolveFrameGain((long)Math.Floor(_sourceFrame));
            EmitFrame(buffer, offset, writtenFrames, outCh, source, gain);

            _sourceFrame += step;
            writtenFrames++;
        }

        _cursor = checked((int)Math.Clamp(_sourceFrame, 0, frameCount) * srcCh);
        MixExitLayer(buffer, offset, exitMixedFrames, writtenFrames, srcCh, outCh, resampled: true);
        return writtenFrames;
    }

    /// <summary>
    /// リサンプル 1 フレーム。LoopFadePreview があればアウト／イン側を別々に補間してからミックス。
    /// </summary>
    private void FillResampledSourceWithLoopFade(
        Span<float> dest,
        int srcCh,
        double sourceFrame,
        int frameCount)
    {
        var frame = (long)Math.Floor(sourceFrame);
        if (_layerMixer is { } layers)
        {
            var layerFrames = layers.TimelineFrames;
            if (_loopFadePreview is { } layerPreview
                && layerPreview.TryCrossfadeMix(
                    frame,
                    out var layerOutFrame,
                    out var layerInFrame,
                    out var layerOutGain,
                    out var layerInGain)
                && layerOutFrame >= 0
                && layerInFrame >= 0
                && layerOutFrame < layerFrames
                && layerInFrame < layerFrames)
            {
                var frac = sourceFrame - frame;
                Span<float> outSide = stackalloc float[ChannelLayout.MaxChannels];
                Span<float> inSide = stackalloc float[ChannelLayout.MaxChannels];
                var n = Math.Min(srcCh, ChannelLayout.MaxChannels);
                var outDest = outSide[..n];
                var inDest = inSide[..n];
                layers.MixFrameInterpolated(layerOutFrame + frac, outDest);
                layers.MixFrameInterpolated(layerInFrame + frac, inDest);
                for (var ch = 0; ch < n; ch++)
                {
                    dest[ch] = outDest[ch] * layerOutGain + inDest[ch] * layerInGain;
                }

                return;
            }

            // ホスト無音バッファではなくレイヤー加算。可変速スクラブ等で端数が出るときは線形補間。
            layers.MixFrameInterpolated(sourceFrame, dest[..srcCh]);
            return;
        }

        if (_loopFadePreview is { } preview
            && preview.TryCrossfadeMix(
                frame,
                out var outSideFrame,
                out var inSideFrame,
                out var outGain,
                out var inGain)
            && outSideFrame >= 0
            && inSideFrame >= 0
            && outSideFrame < frameCount
            && inSideFrame < frameCount)
        {
            var frac = sourceFrame - frame;
            Span<float> outSide = stackalloc float[ChannelLayout.MaxChannels];
            Span<float> inSide = stackalloc float[ChannelLayout.MaxChannels];
            var outDest = outSide[..Math.Min(srcCh, ChannelLayout.MaxChannels)];
            var inDest = inSide[..Math.Min(srcCh, ChannelLayout.MaxChannels)];
            FormatConvert.ResampleFrameBandlimited(
                _samples,
                srcCh,
                outSideFrame + frac,
                frameCount,
                _sourceRate,
                _deviceRate,
                outDest);
            FormatConvert.ResampleFrameBandlimited(
                _samples,
                srcCh,
                inSideFrame + frac,
                frameCount,
                _sourceRate,
                _deviceRate,
                inDest);
            for (var ch = 0; ch < srcCh; ch++)
            {
                dest[ch] = outDest[ch] * outGain + inDest[ch] * inGain;
            }

            return;
        }

        FormatConvert.ResampleFrameBandlimited(
            _samples,
            srcCh,
            sourceFrame,
            frameCount,
            _sourceRate,
            _deviceRate,
            dest);
    }

    /// <summary>
    /// ピッチ据え置きの早送り／巻き戻し。グレインを原速で出し、ヘッドだけ倍速で動かす。
    /// </summary>
    private int ReadCoreShuttle(float[] buffer, int offset, int framesWanted, int srcCh, int outCh)
    {
        var playEndFrame = srcCh <= 0 ? 0 : _playEnd / (double)srcCh;
        var loopStartFrame = srcCh <= 0 ? 0 : _loopStart / (double)srcCh;
        var frameCount = UsedFrameCountNoLock(srcCh);
        var step = PlaybackStep(resampled: true);
        var grainStep = _sourceRate / (double)Math.Max(1, _deviceRate);
        var grainFrames = Math.Max(64, (int)Math.Round(ShuttleGrainSeconds * _sourceRate));
        var taper = Math.Clamp((int)Math.Round(ShuttleTaperSeconds * _sourceRate), 1, grainFrames / 4);
        var rewind = _playbackSpeed < 0;
        var dir = rewind ? -1 : 1;
        var writtenFrames = 0;
        Span<float> frame = stackalloc float[ChannelLayout.MaxChannels];
        var source = frame[..Math.Min(srcCh, ChannelLayout.MaxChannels)];
        while (writtenFrames < framesWanted)
        {
            if (rewind)
            {
                var canLoop = _loop && playEndFrame > loopStartFrame;
                if (_sourceFrame < loopStartFrame && canLoop)
                {
                    _sourceFrame = playEndFrame - (loopStartFrame - _sourceFrame);
                    if (_sourceFrame >= playEndFrame)
                    {
                        _sourceFrame = Math.Max(loopStartFrame, playEndFrame - grainStep);
                    }

                    _shuttlePrimed = false;
                    continue;
                }

                if (_sourceFrame <= loopStartFrame && !canLoop)
                {
                    _sourceFrame = loopStartFrame;
                    source.Clear();
                    EmitFrame(buffer, offset, writtenFrames, outCh, source, 0f);
                    writtenFrames++;
                    continue;
                }
            }
            else if (_sourceFrame >= playEndFrame)
            {
                if (_loop && playEndFrame > loopStartFrame)
                {
                    _sourceFrame = loopStartFrame + (_sourceFrame - playEndFrame);
                    _shuttlePrimed = false;
                    BeginExitOnLoopWrapNoLock();
                    continue;
                }

                MarkEndedNoLock();
                break;
            }

            if (!_shuttlePrimed || _shuttleRead >= grainFrames)
            {
                _shuttleFadeIn = _shuttlePrimed;
                _shuttleOrigin = _sourceFrame;
                _shuttleRead = 0;
                _shuttlePrimed = true;
            }

            var audioFrame = _shuttleOrigin + dir * _shuttleRead;
            ReadShuttleSource(audioFrame, srcCh, frameCount, source);
            var window = ShuttleWindow(_shuttleRead, grainFrames, taper, _shuttleFadeIn);
            var gain = _frameGain is { } gainAt
                ? gainAt((long)Math.Floor(Math.Clamp(audioFrame, 0, Math.Max(0, frameCount - 1)))) * window
                : window;
            EmitFrame(buffer, offset, writtenFrames, outCh, source, gain);
            _shuttleRead += grainStep;
            _sourceFrame += step;
            writtenFrames++;
        }

        _cursor = checked((int)Math.Clamp(_sourceFrame, 0, frameCount) * srcCh);
        return writtenFrames;
    }

    private void ReadShuttleSource(double sourceFrame, int srcCh, int frameCount, Span<float> dest)
    {
        var used = UsedSampleCountNoLock();
        if (sourceFrame < 0 || sourceFrame >= frameCount || used < srcCh)
        {
            dest.Clear();
            return;
        }

        if (_layerMixer is { } layers)
        {
            var n = Math.Min(srcCh, dest.Length);
            layers.MixFrame((long)Math.Floor(sourceFrame), dest[..n]);
            if (n < dest.Length)
            {
                dest[n..].Clear();
            }

            return;
        }

        if (_sourceRate == _deviceRate && Math.Abs(sourceFrame - Math.Round(sourceFrame)) < 1e-6)
        {
            var at = checked((int)Math.Round(sourceFrame) * srcCh);
            if ((uint)at > (uint)(used - srcCh))
            {
                dest.Clear();
                return;
            }

            _samples.AsSpan(at, srcCh).CopyTo(dest);
            return;
        }

        FormatConvert.ResampleFrameBandlimited(
            _samples,
            srcCh,
            sourceFrame,
            frameCount,
            _sourceRate,
            _deviceRate,
            dest);
    }

    private static float ShuttleWindow(double read, int grainFrames, int taper, bool fadeIn)
    {
        if (fadeIn && read < taper)
        {
            return 0.5f * (1f - MathF.Cos((float)(Math.PI * read / taper)));
        }

        if (read > grainFrames - taper)
        {
            return 0.5f * (1f - MathF.Cos((float)(Math.PI * (grainFrames - read) / taper)));
        }

        return 1f;
    }

    /// <returns>カーソルを動かした（続きの判定が必要）。</returns>
    private bool TrySkipSilenceNoLock(int srcCh, long start)
    {
        if (!SilentSkipArmedNoLock() || _usedSamples <= 0 || UsesShuttleRead() || _playbackSpeed < 0)
        {
            return false;
        }

        var end = srcCh <= 0 ? 0 : _playEnd / srcCh;
        if (start < 0 || start >= end)
        {
            return false;
        }

        var hold = SilentSkip.PeakWindowRadiusFrames(_sourceRate);
        if (!SilentSkip.IsFrameSilent(_samples, srcCh, start, _silentSkipLinear, _soloMask, hold))
        {
            return false;
        }

        var next = SilentSkip.FindNextAudible(
            _samples,
            srcCh,
            start,
            end,
            _silentSkipLinear,
            _soloMask,
            hold);
        if (next < end)
        {
            ApplySilentSkipJump(next, srcCh, wrapped: false);
            return true;
        }

        if (_loop && _playEnd > _loopStart)
        {
            var loopStart = _loopStart / (double)srcCh;
            var wrap = SilentSkip.FindNextAudible(
                _samples,
                srcCh,
                (long)loopStart,
                end,
                _silentSkipLinear,
                _soloMask,
                hold);
            if (wrap < end)
            {
                ApplySilentSkipJump(wrap, srcCh, wrapped: true);
                return true;
            }

            // ループ全域が無音。return false のまま毎回走査すると固まるので、この再生では休止する。
            _silentSkipIdleLoop = true;
            return false;
        }

        ApplySilentSkipJump(end, srcCh, wrapped: false);
        MarkEndedNoLock();
        return true;
    }

    private bool SilentSkipArmedNoLock() =>
        _silentSkip && !_silentSkipIdleLoop && _layerMixer is null;

    private void ApplySilentSkipJump(long frame, int srcCh, bool wrapped)
    {
        _sourceFrame = frame;
        _cursor = checked((int)frame * srcCh);
        _exitPlaying = false;
        if (wrapped)
        {
            BeginExitOnLoopWrapNoLock();
        }
    }

    /// <summary>
    /// ループ末端→頭の折り返しと同時に Exit 二重再生を開始／頭から再開する（Wwise 相当）。
    /// </summary>
    private void BeginExitOnLoopWrapNoLock()
    {
        _loopWrapPending = true;
        if (!_playExitLayer || _exitSpanStartFrame < 0 || _exitSpanEndFrame <= _exitSpanStartFrame)
        {
            return;
        }

        _exitFrame = _exitSpanStartFrame;
        _exitPlaying = true;
    }

    /// <summary>ループ頭へ戻ったことを UI 側で一度だけ取る。取ったら false に戻す。</summary>
    public bool ConsumeLoopWrap()
    {
        lock (_gate)
        {
            if (!_loopWrapPending)
            {
                return false;
            }

            _loopWrapPending = false;
            return true;
        }
    }

    /// <summary>
    /// buffer の [fromFrame, toFrame) へ Exit レイヤーを加算ミックスする。
    /// -E 終端へ達したら Exit を止める。
    /// </summary>
    private void MixExitLayer(
        float[] buffer,
        int offset,
        int fromFrame,
        int toFrame,
        int srcCh,
        int outCh,
        bool resampled)
    {
        if (!_exitPlaying || toFrame <= fromFrame)
        {
            return;
        }

        var frameCount = UsedFrameCountNoLock(srcCh);
        var endFrame = Math.Min(_exitSpanEndFrame, frameCount);
        var step = PlaybackStep(resampled);
        for (var i = fromFrame; i < toFrame; i++)
        {
            if (_exitFrame >= endFrame)
            {
                _exitPlaying = false;
                return;
            }

            float left;
            float right;
            if (_soloMask != 0)
            {
                ChannelMix.Downmix(
                    ApplySolo(_samples.AsSpan(checked((int)_exitFrame * srcCh), srcCh)),
                    out left,
                    out right);
            }
            else if (resampled)
            {
                FormatConvert.DownmixBandlimited(
                    _samples,
                    srcCh,
                    _exitFrame,
                    frameCount,
                    _sourceRate,
                    _deviceRate,
                    out left,
                    out right);
            }
            else
            {
                ChannelMix.Downmix(_samples, checked((int)_exitFrame * srcCh), srcCh, out left, out right);
            }

            var exitGain = ResolveFrameGain((long)Math.Floor(_exitFrame));
            if (exitGain != 1f)
            {
                left *= exitGain;
                right *= exitGain;
            }

            AddFrame(buffer, offset, i, outCh, left, right);
            _exitFrame += step;
        }
    }

    private void EmitSourceFrame(
        float[] buffer,
        int offset,
        int writtenFrames,
        int srcCh,
        int outCh,
        int sourceIndex,
        long sourceFrame)
    {
        var gain = ResolveFrameGain(sourceFrame);
        if (_layerMixer is { } layers)
        {
            var layerFrames = layers.TimelineFrames;
            if (_loopFadePreview is { } layerPreview
                && layerPreview.TryCrossfadeMix(
                    sourceFrame,
                    out var layerEndFrame,
                    out var layerStartFrame,
                    out var layerOutGain,
                    out var layerInGain)
                && layerEndFrame >= 0
                && layerStartFrame >= 0
                && layerEndFrame < layerFrames
                && layerStartFrame < layerFrames)
            {
                EnsureFadeMixScratch(srcCh);
                var dest = _fadeMixScratch.AsSpan(0, srcCh);
                Span<float> outSide = stackalloc float[ChannelLayout.MaxChannels];
                Span<float> inSide = stackalloc float[ChannelLayout.MaxChannels];
                var n = Math.Min(srcCh, ChannelLayout.MaxChannels);
                var outDest = outSide[..n];
                var inDest = inSide[..n];
                layers.MixFrame(layerEndFrame, outDest);
                layers.MixFrame(layerStartFrame, inDest);
                for (var ch = 0; ch < n; ch++)
                {
                    dest[ch] = outDest[ch] * layerOutGain + inDest[ch] * layerInGain;
                }

                EmitFrame(buffer, offset, writtenFrames, outCh, dest, gain, sourceFrame);
                return;
            }

            if (_layerMixScratch.Length < srcCh)
            {
                _layerMixScratch = new float[srcCh];
            }

            var mixed = _layerMixScratch.AsSpan(0, srcCh);
            layers.MixFrame(sourceFrame, mixed);
            EmitFrame(buffer, offset, writtenFrames, outCh, mixed, gain, sourceFrame);
            return;
        }

        if (_loopFadePreview is { } preview
            && preview.TryCrossfadeMix(
                sourceFrame,
                out var endSideFrame,
                out var startSideFrame,
                out var outGain,
                out var inGain)
            && endSideFrame >= 0
            && startSideFrame >= 0
            && endSideFrame < UsedFrameCountNoLock(srcCh)
            && startSideFrame < UsedFrameCountNoLock(srcCh))
        {
            EnsureFadeMixScratch(srcCh);
            var dest = _fadeMixScratch.AsSpan(0, srcCh);
            var endSide = _samples.AsSpan(checked((int)endSideFrame * srcCh), srcCh);
            var startSide = _samples.AsSpan(checked((int)startSideFrame * srcCh), srcCh);
            for (var ch = 0; ch < srcCh; ch++)
            {
                dest[ch] = endSide[ch] * outGain + startSide[ch] * inGain;
            }

            EmitFrame(buffer, offset, writtenFrames, outCh, dest, gain, sourceFrame);
            return;
        }

        var source = _samples.AsSpan(sourceIndex, srcCh);
        EmitFrame(buffer, offset, writtenFrames, outCh, source, gain, sourceFrame);
    }

    private float ResolveFrameGain(long sourceFrame)
    {
        if (_frameGain is { } gainAt)
        {
            return gainAt(sourceFrame);
        }

        return 1f;
    }

    private void EnsureFadeMixScratch(int channels)
    {
        if (_fadeMixScratch.Length >= channels)
        {
            return;
        }

        _fadeMixScratch = new float[channels];
    }

    /// <summary>1 フレーム分をルーティングして出力へ書く。メーターは Read 末尾の処理後バッファから取る。</summary>
    private void EmitFrame(
        float[] buffer,
        int offset,
        int writtenFrames,
        int outCh,
        ReadOnlySpan<float> source,
        float gain,
        long? clickSourceFrame = null,
        bool mixClicks = true)
    {
        gain *= _shuttleOutputGain;
        // レイヤーミックスは編集ソロで潰さない。メーター／アナライザは出力バッファを見る。
        if (_layerMixer is null)
        {
            source = ApplySolo(source);
        }
        var playGain = _monitorDim ? gain * _monitorDimLinear : gain;
        if (_directRoute)
        {
            var dest = buffer.AsSpan(offset + writtenFrames * outCh, outCh);
            if (ChannelRouter.ShouldMirrorMono(source.Length, outCh))
            {
                dest.Clear();
                var sample = source[0] * playGain;
                dest[_monoLeftPort] = sample;
                dest[_monoRightPort] = sample;
                MixRangeClick(buffer, offset, writtenFrames, outCh, clickSourceFrame, mixClicks);
                ApplyMonitorLowCut(dest);
                return;
            }

            var logical = ToSpeakerFrame(source);
            if (_monitorMono)
            {
                // スピーカー役割ラベル（無ければ従来インデックス）で畳んで L/R へ鏡写し。
                dest.Clear();
                var mid = ChannelMixMatrix.FoldToMono(logical, _playbackStereoFold) * playGain;
                var leftPort = Math.Clamp(_monoLeftPort, 0, dest.Length - 1);
                var rightPort = Math.Clamp(_monoRightPort, 0, dest.Length - 1);
                dest[leftPort] = mid;
                dest[rightPort] = mid;
                MixRangeClick(buffer, offset, writtenFrames, outCh, clickSourceFrame, mixClicks);
                ApplyMonitorLowCut(dest);
                return;
            }

            ChannelRouter.Scatter(logical, dest, _routeMap);
            if (playGain != 1f)
            {
                for (var i = 0; i < dest.Length; i++)
                {
                    dest[i] *= playGain;
                }
            }

            MixRangeClick(buffer, offset, writtenFrames, outCh, clickSourceFrame, mixClicks);
            ApplyMonitorLowCut(dest);
            return;
        }

        ChannelMixMatrix.FoldToStereo(ToSpeakerFrame(source), _playbackStereoFold, out var left, out var right);
        if (playGain != 1f)
        {
            left *= playGain;
            right *= playGain;
        }

        if (_monitorMono)
        {
            var mid = 0.5f * (left + right);
            left = mid;
            right = mid;
        }

        WriteFrame(buffer, offset, writtenFrames, outCh, left, right);
        MixRangeClick(buffer, offset, writtenFrames, outCh, clickSourceFrame, mixClicks);
        ApplyMonitorLowCut(buffer.AsSpan(offset + writtenFrames * outCh, outCh));
    }

    private void ApplyBpmMonitorNoLock(float[] buffer, int offset, int writtenSamples)
    {
        if (_bpmMonitorMode == BpmMonitorMode.Off || _bpmMonitor is null || writtenSamples <= 0)
        {
            return;
        }

        // 停止／ポーズ／無音のみのときは解析もクリックも止める（止まってもカチカチ鳴らない）。
        if (_paused || _silenceOnly || Ended)
        {
            _bpmClicks.Reset();
            return;
        }

        var channels = Math.Max(1, WaveFormat.Channels);
        var frames = writtenSamples / channels;
        if (frames <= 0)
        {
            return;
        }

        if (_bpmScratch.Length < writtenSamples)
        {
            _bpmScratch = new float[writtenSamples];
        }

        Buffer.BlockCopy(buffer, offset * sizeof(float), _bpmScratch, 0, writtenSamples * sizeof(float));
        // scratch 上だけ合成クリックを混ぜ、拍頭を差分で取る。出力バッファには合成音を残さない。
        _bpmMonitor.ProcessInterleaved(_bpmScratch, 0, writtenSamples, channels, _deviceRate, mixSynthClick: true);
        BpmMonitorClickMixer.CollectOnsetsFromSynthDiff(
            buffer,
            offset,
            _bpmScratch,
            frames,
            channels,
            _bpmOnsets,
            _deviceRate);

        _bpmClicks.EnsureSample();
        _bpmClicks.SetDeviceRate(_deviceRate);
        var dim = _monitorDim ? _monitorDimLinear : 1f;
        _bpmClicks.MixBuffer(buffer, offset, channels, frames, _bpmOnsets, dim);
    }

    /// <summary>
    /// RBJ Audio EQ Cookbook のローシェルフ。
    /// 低域は固定 −20 dB へ漸近、高域は 0 dB。Q≈0.707。周波数のみ設定可（20〜500 Hz）。
    /// </summary>
    private void EnsureLowCutCoeffNoLock()
    {
        var fs = Math.Max(8000.0, _deviceRate);
        var fc = ClampMonitorLowCutHz(_monitorLowCutHz);
        fc = Math.Min(fc, fs * 0.45);
        const double gainDb = FixedMonitorLowCutGainDb;
        var a = Math.Pow(10.0, gainDb / 40.0);
        var w0 = 2.0 * Math.PI * fc / fs;
        var cosw0 = Math.Cos(w0);
        var sinw0 = Math.Sin(w0);
        const double q = 0.7071067811865476; // 1/√2 — RME 系の緩いシェルフ
        var alpha = sinw0 / (2.0 * q);
        var twoSqrtAAlpha = 2.0 * Math.Sqrt(a) * alpha;
        var b0 = a * ((a + 1.0) - (a - 1.0) * cosw0 + twoSqrtAAlpha);
        var b1 = 2.0 * a * ((a - 1.0) - (a + 1.0) * cosw0);
        var b2 = a * ((a + 1.0) - (a - 1.0) * cosw0 - twoSqrtAAlpha);
        var a0 = (a + 1.0) + (a - 1.0) * cosw0 + twoSqrtAAlpha;
        var a1 = -2.0 * ((a - 1.0) + (a + 1.0) * cosw0);
        var a2 = (a + 1.0) + (a - 1.0) * cosw0 - twoSqrtAAlpha;
        _lowCutB0 = (float)(b0 / a0);
        _lowCutB1 = (float)(b1 / a0);
        _lowCutB2 = (float)(b2 / a0);
        _lowCutA1 = (float)(a1 / a0);
        _lowCutA2 = (float)(a2 / a0);
        _lowCutCoeffReady = true;
    }

    private void ResetLowCutStateNoLock()
    {
        EnsureLowCutCoeffNoLock();
        _lowCutS1L = 0;
        _lowCutS2L = 0;
        _lowCutS1R = 0;
        _lowCutS2R = 0;
    }

    private void ApplyMonitorLowCut(Span<float> dest)
    {
        if (!_monitorLowCut || dest.IsEmpty)
        {
            return;
        }

        if (!_lowCutCoeffReady)
        {
            EnsureLowCutCoeffNoLock();
        }

        var leftPort = Math.Clamp(_monoLeftPort, 0, dest.Length - 1);
        var rightPort = Math.Clamp(_monoRightPort, 0, dest.Length - 1);
        dest[leftPort] = StepLowCut(dest[leftPort], ref _lowCutS1L, ref _lowCutS2L);
        if (rightPort != leftPort)
        {
            dest[rightPort] = StepLowCut(dest[rightPort], ref _lowCutS1R, ref _lowCutS2R);
        }
    }

    private float StepLowCut(float x, ref float s1, ref float s2)
    {
        var y = _lowCutB0 * x + s1;
        s1 = _lowCutB1 * x - _lowCutA1 * y + s2;
        s2 = _lowCutB2 * x - _lowCutA2 * y;
        return y;
    }

    private void MixRangeClick(
        float[] buffer,
        int offset,
        int writtenFrames,
        int outCh,
        long? clickSourceFrame,
        bool mixClicks)
    {
        if (!mixClicks || !_rangeClicks.Enabled)
        {
            return;
        }

        var sample = _rangeClicks.Advance(clickSourceFrame ?? (long)Math.Floor(_sourceFrame));
        if (sample == 0f || outCh <= 0)
        {
            return;
        }

        if (_monitorDim)
        {
            sample *= _monitorDimLinear;
        }

        var dest = offset + writtenFrames * outCh;
        for (var channel = 0; channel < outCh; channel++)
        {
            buffer[dest + channel] += sample;
        }
    }

    private ReadOnlySpan<float> ApplySolo(ReadOnlySpan<float> source)
    {
        if (_soloMask == 0)
        {
            return source;
        }

        if (_soloScratch.Length < source.Length)
        {
            _soloScratch = new float[source.Length];
        }

        var dest = _soloScratch.AsSpan(0, source.Length);
        dest.Clear();
        for (var i = 0; i < source.Length; i++)
        {
            if (ChannelSolo.Contains(_soloMask, i))
            {
                dest[i] = source[i];
            }
        }

        return dest;
    }

    private ReadOnlySpan<float> ToSpeakerFrame(ReadOnlySpan<float> source)
    {
        if (_fileMap.Length == 0)
        {
            return source;
        }

        if (_speakerScratch.Length < _fileMap.Length)
        {
            _speakerScratch = new float[_fileMap.Length];
        }

        var dest = _speakerScratch.AsSpan(0, _fileMap.Length);
        ChannelRouter.Gather(source, dest, _fileMap);
        return dest;
    }

    private static void WriteFrame(float[] buffer, int offset, int frame, int outCh, float left, float right)
    {
        var dest = offset + frame * outCh;
        buffer[dest] = left;
        if (outCh > 1)
        {
            buffer[dest + 1] = right;
        }
    }

    private static void AddFrame(float[] buffer, int offset, int frame, int outCh, float left, float right)
    {
        var dest = offset + frame * outCh;
        buffer[dest] += left;
        if (outCh > 1)
        {
            buffer[dest + 1] += right;
        }
    }

    private int ReadScrub(float[] buffer, int offset, int count)
    {
        if (UsesTapeScrubNoLock())
        {
            return ReadScrubTape(buffer, offset, count);
        }

        var outCh = Math.Max(1, _outputChannels);
        var framesWanted = Math.Max(0, count / outCh);
        var sourceFrames = _sourceRate == _deviceRate
            ? framesWanted
            : Math.Max(1, (int)Math.Round(framesWanted * (_sourceRate / (double)_deviceRate)));
        var needed = Math.Max(framesWanted, sourceFrames) * 2;
        if (_scrubScratch.Length < needed)
        {
            _scrubScratch = new float[needed];
        }

        // スクラブは L/R しか書かないため、サラウンド出力では ch2 以降に
        // 再利用バッファへ残った直前の再生音がそのまま鳴り続けてしまう。
        // 通常再生の EmitFrame と同じく、先にクリアしてから書く。
        if (outCh > 2)
        {
            Array.Clear(buffer, offset, framesWanted * outCh);
        }

        _scrub.Read(_scrubScratch, 0, sourceFrames, 1f);
        var dim = _monitorDim ? _monitorDimLinear : 1f;
        if (_sourceRate == _deviceRate)
        {
            for (var i = 0; i < framesWanted; i++)
            {
                var left = _scrubScratch[i * 2] * dim;
                var right = _scrubScratch[i * 2 + 1] * dim;
                if (_monitorMono)
                {
                    var mid = 0.5f * (left + right);
                    left = mid;
                    right = mid;
                }

                WriteFrame(buffer, offset, i, outCh, left, right);
                ApplyMonitorLowCut(buffer.AsSpan(offset + i * outCh, outCh));
            }
        }
        else
        {
            var step = sourceFrames / (double)Math.Max(1, framesWanted);
            for (var i = 0; i < framesWanted; i++)
            {
                FormatConvert.DownmixBandlimited(
                    _scrubScratch,
                    2,
                    i * step,
                    sourceFrames,
                    _sourceRate,
                    _deviceRate,
                    out var left,
                    out var right);
                left *= dim;
                right *= dim;
                if (_monitorMono)
                {
                    var mid = 0.5f * (left + right);
                    left = mid;
                    right = mid;
                }

                WriteFrame(buffer, offset, i, outCh, left, right);
                ApplyMonitorLowCut(buffer.AsSpan(offset + i * outCh, outCh));
            }
        }

        MemoryScrubVoice.SoftClip(buffer, offset, framesWanted * outCh);
        Ended = false;
        return framesWanted * outCh;
    }

    /// <summary>
    /// テープ風スクラブ＝可変速の再生／巻き戻しのみ。
    /// ヘッド飛ばし・グレイン切り貼り・急なゲイン断ちはせず、レートだけ滑らかに変える。
    /// 再生↔逆再生の切替は短い等パワー・クロスフェードで折り返しクリックを隠す。
    /// </summary>
    private int ReadScrubTape(float[] buffer, int offset, int count)
    {
        var outCh = Math.Max(1, _outputChannels);
        var srcCh = Math.Max(1, _channels);
        var framesWanted = Math.Max(0, count / outCh);
        if (framesWanted <= 0)
        {
            return 0;
        }

        // サラウンド直出しでも残留チャンネルを鳴らさない。
        Array.Clear(buffer, offset, framesWanted * outCh);

        var frameCount = UsedFrameCountNoLock(srcCh);
        if (frameCount <= 0 || _scrubTargetFrame < 0)
        {
            _scrubTapeRate = 0;
            _scrubTapeEnv = 0;
            _scrubTapeDirXfade = 0;
            Ended = false;
            return framesWanted * outCh;
        }

        var deviceRate = Math.Max(1, _deviceRate);
        var sourceRate = Math.Max(1, _sourceRate);
        // 1 フレーム以内＝到達。大きな settle は拡大表示で無音になるので使わない。
        const double settle = 1.0;
        var easeFrames = Math.Max(settle, ResolveScrubEaseFramesNoLock(sourceRate));
        var rateSmooth = 1.0 - Math.Exp(-1.0 / Math.Max(1, deviceRate * ScrubTapeRateSmoothSeconds));
        var envAttack = 1f / Math.Max(1, (int)(0.008 * deviceRate));
        var settleRelease = 1f / Math.Max(1, (int)(deviceRate * ScrubTapeSettleReleaseSeconds));
        // 実際に触ったスクラブ範囲（ソース秒）で xfade を切り詰め、表示幅には依存しない。
        NoteScrubRangeNoLock(_scrubTargetFrame);
        NoteScrubRangeNoLock((long)Math.Floor(_sourceFrame));
        var scrubRangeSeconds = ResolveScrubRangeSecondsNoLock(sourceRate);
        var dirXfadeSeconds = ResolveScrubTapeDirCrossfadeSeconds(scrubRangeSeconds);
        var dirXfadeStep = 1f / Math.Max(1, (int)(deviceRate * dirXfadeSeconds));
        var arriveDuckFrames = Math.Max(settle, ScrubTapeArriveDuckSeconds * sourceRate);
        var rate = _scrubTapeRate;
        var env = _scrubTapeEnv;
        var dirXfade = _scrubTapeDirXfade;
        var dirXfadeOutFrame = _scrubTapeDirXfadeOutFrame;
        var dirXfadeOutRate = _scrubTapeDirXfadeOutRate;
        var dirSign = _scrubTapeDirSign;
        var target = Math.Clamp((double)_scrubTargetFrame, 0, Math.Max(0, frameCount - 1e-6));
        var maxFrame = Math.Max(0, frameCount - 1e-6);
        var hadDirXfade = dirXfade > 0f;
        Span<float> frame = stackalloc float[ChannelLayout.MaxChannels];
        Span<float> outFrame = stackalloc float[ChannelLayout.MaxChannels];
        var source = frame[..Math.Min(srcCh, ChannelLayout.MaxChannels)];
        var outgoing = outFrame[..Math.Min(srcCh, ChannelLayout.MaxChannels)];

        for (var i = 0; i < framesWanted; i++)
        {
            var lag = target - _sourceFrame;
            var absLag = Math.Abs(lag);

            if (absLag <= settle)
            {
                _sourceFrame = target;
                rate = 0;
                env = Math.Max(0f, env - settleRelease);
                if (dirXfade > 0f)
                {
                    // 旧向きのレートでブースト判定し、rate=0 瞬間にメイクアップが跳ねないようにする。
                    dirXfade = AdvanceScrubTapeDirXfade(
                        buffer,
                        offset,
                        i,
                        outCh,
                        srcCh,
                        frameCount,
                        maxFrame,
                        sourceRate,
                        deviceRate,
                        env,
                        absRate: Math.Abs(dirXfadeOutRate),
                        ref dirXfade,
                        ref dirXfadeOutFrame,
                        ref dirXfadeOutRate,
                        dirXfadeStep,
                        outgoing);
                }
                else if (env > 1e-4f)
                {
                    // 停止位置をホールドしてフェード。無音への硬断ちだとプチる。
                    EmitScrubTapeFreezeFrame(
                        buffer, offset, i, outCh, srcCh, frameCount, source, env, deviceRate);
                }
                else
                {
                    UpdateScrubBoostNoLock(0, 0f, deviceRate);
                }

                continue;
            }

            var speed = ScrubTapeMaxRate;
            if (absLag < easeFrames)
            {
                speed = ScrubTapeMaxRate * (absLag / easeFrames);
            }

            var desired = Math.Sign(lag) * speed;
            if ((_sourceFrame <= 0 && desired < 0) || (_sourceFrame >= maxFrame && desired > 0))
            {
                desired = 0;
            }

            var desiredSign = Math.Sign(desired);
            if (desiredSign != 0
                && dirSign != 0
                && desiredSign != dirSign
                && Math.Abs(rate) > 1e-4)
            {
                // 旧向きを残して等パワーで混ぜ、折り返しのプチを隠す。
                // 本体レートは一旦 0 にし、新向きは止まってから立ち上がる。
                // 短い範囲で連続折り返しされても、進行中 xfade を打ち切って張り直す。
                // 張り直し時点の実スクラブ範囲で step を再計算する。
                NoteScrubRangeNoLock((long)Math.Floor(_sourceFrame));
                NoteScrubRangeNoLock((long)Math.Floor(target));
                scrubRangeSeconds = ResolveScrubRangeSecondsNoLock(sourceRate);
                dirXfadeSeconds = ResolveScrubTapeDirCrossfadeSeconds(scrubRangeSeconds);
                dirXfadeStep = 1f / Math.Max(1, (int)(deviceRate * dirXfadeSeconds));
                dirXfade = 1f;
                dirXfadeOutFrame = _sourceFrame;
                // 範囲より xfade が長いときは旧向きの走行を抑え、範囲外の音が長く残らないようにする。
                dirXfadeOutRate = scrubRangeSeconds > 1e-6 && scrubRangeSeconds < dirXfadeSeconds
                    ? rate * (scrubRangeSeconds / dirXfadeSeconds)
                    : rate;
                rate = 0;
                hadDirXfade = true;
            }

            if (desiredSign != 0)
            {
                dirSign = desiredSign;
            }

            rate += (desired - rate) * rateSmooth;
            if (Math.Abs(rate) < 1e-5)
            {
                rate = 0;
            }

            if (rate == 0 && dirXfade <= 0f)
            {
                env = Math.Max(0f, env - settleRelease);
                if (env > 1e-4f)
                {
                    EmitScrubTapeFreezeFrame(
                        buffer, offset, i, outCh, srcCh, frameCount, source, env, deviceRate);
                }
                else
                {
                    UpdateScrubBoostNoLock(0, 0f, deviceRate);
                }

                continue;
            }

            if (rate != 0)
            {
                env = Math.Min(1f, env + envAttack);
            }
            else
            {
                env = Math.Max(0f, env - settleRelease);
            }

            // 目標手前で env を絞り、停止瞬間に音量が残らないようにする。
            // 向き反転 xfade 中は旧向きを消さない。
            if (dirXfade <= 0f && absLag < arriveDuckFrames)
            {
                var t = (float)Math.Clamp(absLag / arriveDuckFrames, 0, 1);
                var ceil = 0.5f - 0.5f * MathF.Cos(MathF.PI * t);
                if (env > ceil)
                {
                    env = ceil;
                }
            }

            if (_sourceFrame < 0)
            {
                _sourceFrame = 0;
            }
            else if (_sourceFrame > maxFrame)
            {
                _sourceFrame = maxFrame;
            }

            if (rate != 0)
            {
                FillResampledSourceWithLoopFade(source, srcCh, _sourceFrame, frameCount);
                // 折り返し中は旧向きレートも見て、ブーストが rate=0 側へ跳ねないようにする。
                var boostRate = dirXfade > 0f
                    ? Math.Max(Math.Abs(rate), Math.Abs(dirXfadeOutRate))
                    : Math.Abs(rate);
                var scrubBoost = UpdateScrubBoostNoLock(boostRate, PeakAbs(source), deviceRate);
                var inGain = ResolveFrameGain((long)Math.Floor(_sourceFrame)) * env * scrubBoost;
                if (dirXfade > 0f)
                {
                    EmitScrubTapeDirXfadeFrame(
                        buffer,
                        offset,
                        i,
                        outCh,
                        srcCh,
                        frameCount,
                        maxFrame,
                        sourceRate,
                        deviceRate,
                        source,
                        inGain,
                        env,
                        scrubBoost,
                        ref dirXfade,
                        ref dirXfadeOutFrame,
                        ref dirXfadeOutRate,
                        dirXfadeStep,
                        outgoing);
                }
                else
                {
                    EmitFrame(buffer, offset, i, outCh, source, inGain, mixClicks: false);
                }
            }
            else if (dirXfade > 0f)
            {
                dirXfade = AdvanceScrubTapeDirXfade(
                    buffer,
                    offset,
                    i,
                    outCh,
                    srcCh,
                    frameCount,
                    maxFrame,
                    sourceRate,
                    deviceRate,
                    env,
                    absRate: Math.Abs(dirXfadeOutRate),
                    ref dirXfade,
                    ref dirXfadeOutFrame,
                    ref dirXfadeOutRate,
                    dirXfadeStep,
                    outgoing);
            }

            if (rate == 0)
            {
                continue;
            }

            var step = (sourceRate / (double)deviceRate) * rate;
            if ((lag > 0 && step >= lag) || (lag < 0 && step <= lag))
            {
                _sourceFrame = target;
                rate = 0;
                // env は硬断ちせず、settle 側のリリースに任せる。
            }
            else
            {
                _sourceFrame += step;
                if (_sourceFrame < 0)
                {
                    _sourceFrame = 0;
                    rate = 0;
                }
                else if (_sourceFrame > maxFrame)
                {
                    _sourceFrame = maxFrame;
                    rate = 0;
                }
            }
        }

        _scrubTapeRate = rate;
        _scrubTapeEnv = env;
        _scrubTapeDirSign = dirSign;
        _scrubTapeDirXfade = dirXfade;
        _scrubTapeDirXfadeOutFrame = dirXfadeOutFrame;
        _scrubTapeDirXfadeOutRate = dirXfadeOutRate;
        _cursor = checked((int)Math.Clamp(_sourceFrame, 0, frameCount) * srcCh);
        // 折り返し直後は段差が出やすいので、xfade 中／直後のブロックは declick を強める。
        ApplyScrubTapeDeclick(
            buffer,
            offset,
            framesWanted,
            outCh,
            hadDirXfade || dirXfade > 0f ? ScrubTapeDeclickMaxStep * 0.55f : ScrubTapeDeclickMaxStep);
        MemoryScrubVoice.SoftClip(buffer, offset, framesWanted * outCh);
        Ended = false;
        return framesWanted * outCh;
    }

    /// <summary>残留クリック用。隣接サンプルの過大な段差だけスルー制限する。</summary>
    private void ApplyScrubTapeDeclick(float[] buffer, int offset, int frames, int outCh, float maxStep)
    {
        var lim = Math.Max(0.05f, maxStep);
        var n = Math.Min(outCh, _scrubTapeDeclick.Length);
        for (var i = 0; i < frames; i++)
        {
            var dest = offset + i * outCh;
            for (var ch = 0; ch < n; ch++)
            {
                var s = buffer[dest + ch];
                if (_scrubTapeDeclickPrimed)
                {
                    var prev = _scrubTapeDeclick[ch];
                    var d = s - prev;
                    if (d > lim)
                    {
                        s = prev + lim;
                        buffer[dest + ch] = s;
                    }
                    else if (d < -lim)
                    {
                        s = prev - lim;
                        buffer[dest + ch] = s;
                    }
                }

                _scrubTapeDeclick[ch] = s;
            }

            _scrubTapeDeclickPrimed = true;
        }
    }

    /// <summary>追いつき停止中：ヘッドを固定したまま 1 フレーム書いてエンベロープで落とす。</summary>
    private void EmitScrubTapeFreezeFrame(
        float[] buffer,
        int offset,
        int frameIndex,
        int outCh,
        int srcCh,
        int frameCount,
        Span<float> source,
        float env,
        int deviceRate)
    {
        FillResampledSourceWithLoopFade(source, srcCh, _sourceFrame, frameCount);
        var boost = UpdateScrubBoostNoLock(0, PeakAbs(source), deviceRate);
        var gain = ResolveFrameGain((long)Math.Floor(_sourceFrame)) * env * boost;
        EmitFrame(buffer, offset, frameIndex, outCh, source, gain, mixClicks: false);
    }

    /// <summary>向き反転クロスフェード：旧向き＋新向きを等パワーで混ぜて 1 フレーム書く。</summary>
    private void EmitScrubTapeDirXfadeFrame(
        float[] buffer,
        int offset,
        int frameIndex,
        int outCh,
        int srcCh,
        int frameCount,
        double maxFrame,
        int sourceRate,
        int deviceRate,
        Span<float> incoming,
        float incomingGain,
        float env,
        float scrubBoost,
        ref float dirXfade,
        ref double dirXfadeOutFrame,
        ref double dirXfadeOutRate,
        float dirXfadeStep,
        Span<float> outgoing)
    {
        ClampScrubTapeXfadeOutFrame(ref dirXfadeOutFrame, maxFrame);
        FillResampledSourceWithLoopFade(outgoing, srcCh, dirXfadeOutFrame, frameCount);
        var p = Math.Clamp(1f - dirXfade, 0f, 1f);
        var gOut = MathF.Cos(0.5f * MathF.PI * p);
        var gIn = MathF.Sin(0.5f * MathF.PI * p);
        var outgoingGain = ResolveFrameGain((long)Math.Floor(dirXfadeOutFrame)) * env * scrubBoost;
        for (var ch = 0; ch < incoming.Length; ch++)
        {
            incoming[ch] = outgoing[ch] * outgoingGain * gOut + incoming[ch] * incomingGain * gIn;
        }

        EmitFrame(buffer, offset, frameIndex, outCh, incoming, 1f, mixClicks: false);
        StepScrubTapeDirXfade(
            ref dirXfade,
            ref dirXfadeOutFrame,
            ref dirXfadeOutRate,
            sourceRate,
            deviceRate,
            maxFrame,
            dirXfadeStep);
    }

    /// <summary>incoming が無音のあいだ、旧向きだけをフェードアウトして書く。</summary>
    private float AdvanceScrubTapeDirXfade(
        float[] buffer,
        int offset,
        int frameIndex,
        int outCh,
        int srcCh,
        int frameCount,
        double maxFrame,
        int sourceRate,
        int deviceRate,
        float env,
        double absRate,
        ref float dirXfade,
        ref double dirXfadeOutFrame,
        ref double dirXfadeOutRate,
        float dirXfadeStep,
        Span<float> outgoing)
    {
        ClampScrubTapeXfadeOutFrame(ref dirXfadeOutFrame, maxFrame);
        FillResampledSourceWithLoopFade(outgoing, srcCh, dirXfadeOutFrame, frameCount);
        var boost = UpdateScrubBoostNoLock(absRate, PeakAbs(outgoing), deviceRate);
        var p = Math.Clamp(1f - dirXfade, 0f, 1f);
        var gOut = MathF.Cos(0.5f * MathF.PI * p);
        var gain = ResolveFrameGain((long)Math.Floor(dirXfadeOutFrame)) * env * gOut * boost;
        EmitFrame(buffer, offset, frameIndex, outCh, outgoing, gain, mixClicks: false);
        StepScrubTapeDirXfade(
            ref dirXfade,
            ref dirXfadeOutFrame,
            ref dirXfadeOutRate,
            sourceRate,
            deviceRate,
            maxFrame,
            dirXfadeStep);
        return dirXfade;
    }

    private static void ClampScrubTapeXfadeOutFrame(ref double frame, double maxFrame)
    {
        if (frame < 0)
        {
            frame = 0;
        }
        else if (frame > maxFrame)
        {
            frame = maxFrame;
        }
    }

    private static void StepScrubTapeDirXfade(
        ref float dirXfade,
        ref double dirXfadeOutFrame,
        ref double dirXfadeOutRate,
        int sourceRate,
        int deviceRate,
        double maxFrame,
        float dirXfadeStep)
    {
        dirXfadeOutFrame += (sourceRate / (double)deviceRate) * dirXfadeOutRate;
        if (dirXfadeOutFrame < 0)
        {
            dirXfadeOutFrame = 0;
            dirXfadeOutRate = 0;
        }
        else if (dirXfadeOutFrame > maxFrame)
        {
            dirXfadeOutFrame = maxFrame;
            dirXfadeOutRate = 0;
        }

        dirXfade -= dirXfadeStep;
        if (dirXfade <= 0f)
        {
            dirXfade = 0f;
        }
    }

    private void WriteSourceMeterNoLock(ReadOnlySpan<float> frame)
    {
        var n = Math.Min(Math.Max(1, frame.Length), ChannelLayout.MaxChannels);
        _meterSourceChannels = n;
        var dest = _meterWrite * ChannelLayout.MaxChannels;
        for (var ch = 0; ch < n; ch++)
        {
            var sample = frame[ch];
            var abs = Math.Abs(sample);
            if (abs > _intervalPeak[ch])
            {
                _intervalPeak[ch] = abs;
            }

            _intervalSum[ch] += sample;
            _intervalSumSq[ch] += sample * (double)sample;
            _meterPlanar[dest + ch] = sample;
        }

        for (var ch = n; ch < ChannelLayout.MaxChannels; ch++)
        {
            _meterPlanar[dest + ch] = 0;
        }

        _intervalFrames++;
        _meterL[_meterWrite] = frame[0];
        _meterR[_meterWrite] = n > 1 ? frame[1] : frame[0];
        _monitorRing[(int)(_monitorWriteCount % _monitorRing.Length)] = ChannelMix.Mid(frame);
        _monitorWriteCount++;
        AdvanceMeterWriteNoLock();
    }

    /// <summary>
    /// 処理後の interleaved 出力をメーターへ。
    /// ダイレクトルートはポート→論理スピーカーへ戻したあと、FileChannelMap で
    /// 波形レーン順へ散らす（色・ラベル・VectorScope の ForFile と揃える）。
    /// </summary>
    private void PushMeterFromOutput(float[] source, int offset, int count)
    {
        var channels = Math.Max(1, _outputChannels);
        var frames = count / channels;
        lock (_monitorGate)
        {
            var direct = _directRoute;
            var routeMap = _routeMap;
            var fileMap = _fileMap;
            var fileChannels = Math.Clamp(Math.Max(1, _channels), 1, ChannelLayout.MaxChannels);
            if (direct && routeMap.Length > 0)
            {
                var logical = Math.Min(routeMap.Length, ChannelLayout.MaxChannels);
                Span<float> speaker = stackalloc float[ChannelLayout.MaxChannels];
                var speakerFrame = speaker[..logical];
                Span<float> file = stackalloc float[ChannelLayout.MaxChannels];
                var fileFrame = file[..fileChannels];
                for (var i = 0; i < frames; i++)
                {
                    ChannelRouter.Gather(
                        source.AsSpan(offset + i * channels, channels),
                        speakerFrame,
                        routeMap);
                    if (fileMap.Length > 0)
                    {
                        ChannelRouter.Scatter(speakerFrame, fileFrame, fileMap);
                        WriteSourceMeterNoLock(fileFrame);
                    }
                    else
                    {
                        WriteSourceMeterNoLock(speakerFrame);
                    }
                }

                return;
            }

            Span<float> stereo = stackalloc float[2];
            for (var i = 0; i < frames; i++)
            {
                var src = offset + i * channels;
                stereo[0] = source[src];
                stereo[1] = channels > 1 ? source[src + 1] : stereo[0];
                WriteSourceMeterNoLock(channels > 1 ? stereo : stereo[..1]);
            }
        }
    }

    private void PushOutputLoudness(float[] source, int offset, int count)
    {
        var channels = Math.Max(1, _outputChannels);
        var frames = count / channels;
        lock (_monitorGate)
        {
            for (var i = 0; i < frames; i++)
            {
                var src = offset + i * channels;
                var left = source[src];
                var right = channels > 1 ? source[src + 1] : left;
                _loudL[_loudWrite] = left;
                _loudR[_loudWrite] = right;
                _loudWrite++;
                if (_loudWrite >= _loudL.Length)
                {
                    _loudWrite = 0;
                }

                if (_loudCount < _loudL.Length)
                {
                    _loudCount++;
                }
            }
        }
    }

    private void AdvanceMeterWriteNoLock()
    {
        _meterWrite++;
        if (_meterWrite >= LevelMeterEngine.WindowFrames)
        {
            _meterWrite = 0;
        }

        if (_meterCount < LevelMeterEngine.WindowFrames)
        {
            _meterCount++;
        }
    }

    /// <summary>前回取得以降のステレオ出力。新規がなければ 0。</summary>
    public int TakeLoudnessFrames(float[] left, float[] right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        lock (_monitorGate)
        {
            var n = Math.Min(_loudCount, Math.Min(left.Length, right.Length));
            if (n <= 0)
            {
                return 0;
            }

            var start = _loudWrite - _loudCount;
            if (start < 0)
            {
                start += _loudL.Length;
            }

            for (var i = 0; i < n; i++)
            {
                var src = (start + i) % _loudL.Length;
                left[i] = _loudL[src];
                right[i] = _loudR[src];
            }

            _loudCount -= n;
            return n;
        }
    }

    private void ResetLoudnessNoLock()
    {
        Array.Clear(_loudL);
        Array.Clear(_loudR);
        _loudWrite = 0;
        _loudCount = 0;
    }
}
