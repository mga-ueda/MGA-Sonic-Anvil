using System.Collections.Concurrent;
using NAudio.Wave;

namespace MgaSonicAnvil.Audio;

/// <summary>
/// 全体を一度走査して作る min/max のミップ階層。
/// 構築後は任意の表示窓を O(画面幅) で集計でき、ズームで生サンプルへ戻らない。
/// IM Importer / TimeCaster と同じ LOD 選択。
/// </summary>
internal sealed class PeakPyramid
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> DecodeGates =
        new(StringComparer.OrdinalIgnoreCase);

    private const int EditorBaseBuckets = 1 << 21;

    /// <summary>拡大しない表示用。短いファイルは 1 サンプル粒度のまま。</summary>
    public const int DisplayBaseBuckets = 8192;

    /// <summary>プレイヤー波形用。表示用より粗いが、1024 だとピークが立ちすぎるので中間粒度。</summary>
    public const int PlayerDisplayBaseBuckets = 4096;

    /// <summary>プレイリスト列用。S の棒本数。M/L はこの倍数。</summary>
    public const int PlaylistBarCount = 48;

    /// <summary>プレイリスト列の最大棒本数（L = S×3）。</summary>
    public const int PlaylistBarCountMax = PlaylistBarCount * 3;

    private readonly float[][] _minLevels;
    private readonly float[][] _maxLevels;

    private PeakPyramid(
        float[][] minLevels,
        float[][] maxLevels,
        int channels,
        long frameCount,
        int baseBucketFrames,
        long filledFrames)
    {
        _minLevels = minLevels;
        _maxLevels = maxLevels;
        Channels = channels;
        FrameCount = frameCount;
        BaseBucketFrames = baseBucketFrames;
        FilledFrames = Math.Clamp(filledFrames, 0, Math.Max(0, frameCount));
    }

    public int Channels { get; }

    public long FrameCount { get; }

    /// <summary>シーケンシャル構築で埋まったフレーム。完成時は FrameCount と同じ。</summary>
    public long FilledFrames { get; }

    /// <summary>プレイヤーの順次ピーク構築中。</summary>
    public bool IsBuilding => !IsEmpty && FilledFrames < FrameCount;

    /// <summary>基底レベル 1 バケットあたりのフレーム数（1 なら全サンプル保持と等価）。</summary>
    public int BaseBucketFrames { get; }

    public bool IsEmpty => FrameCount <= 0 || _minLevels.Length == 0;

    /// <summary>表示用 LOD のままなので、編集のズームには作り直す。</summary>
    public bool NeedsEditorDetail
    {
        get
        {
            if (IsEmpty || FrameCount <= 0)
            {
                return false;
            }

            var editorBucket = (int)Math.Max(1L, (FrameCount + EditorBaseBuckets - 1) / EditorBaseBuckets);
            return BaseBucketFrames > editorBucket;
        }
    }

    /// <summary>
    /// エディタのレーン分割に使えない。プレイヤーはチャンネル包絡を 1 本に畳むので、
    /// 粒度が十分でもステレオ／マルチは作り直す。
    /// </summary>
    public bool NeedsEditorRebuild(int documentChannels)
    {
        if (IsEmpty || FrameCount <= 0)
        {
            return false;
        }

        if (Channels != Math.Max(1, documentChannels))
        {
            return true;
        }

        return NeedsEditorDetail;
    }

    public static PeakPyramid Empty { get; } = new([[]], [[]], 1, 0, 1, 0);

    public static PeakPyramid Build(float[] interleaved, int channels) =>
        Build(interleaved, channels, interleaved.Length);

    public static PeakPyramid Build(float[] interleaved, int channels, int sampleCount) =>
        Build(interleaved, channels, sampleCount, EditorBaseBuckets);

    public static PeakPyramid BuildDisplay(float[] interleaved, int channels, int sampleCount) =>
        Build(interleaved, channels, sampleCount, DisplayBaseBuckets);

    /// <summary>プレイヤー用。モノラル・粗いバケット。各フレームのチャンネル包絡でピークを残す。</summary>
    public static PeakPyramid BuildPlayerDisplay(float[] interleaved, int channels, int sampleCount) =>
        BuildMonoEnvelope(interleaved, channels, sampleCount, PlayerDisplayBaseBuckets);

    /// <summary>
    /// プレイヤー用。再生用リングバッファを介さず、ファイルを直接シーケンシャル走査する。
    /// MediaFoundation のフルデコードは避けられないが、ポンプ待ちなしで Foobar に近い体感になる。
    /// </summary>
    public static PeakPyramid BuildPlayerDisplayFromPath(
        string path,
        Action<PeakPyramid>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var gate = PathDecodeGate(path);
        gate.Wait(cancellationToken);
        WaveStream? stream = null;
        try
        {
            stream = AudioCodec.OpenPlaybackStream(path);
            using var cancelReg = cancellationToken.Register(static state =>
            {
                try
                {
                    ((WaveStream?)state)?.Dispose();
                }
                catch
                {
                }
            }, stream);
            var format = stream.WaveFormat;
            var channels = Math.Max(1, format.Channels);
            var frames = AudioCodec.EstimateStreamFrameCount(stream);
            if (frames <= 0)
            {
                return new PeakPyramid([[]], [[]], 1, 0, 1, 0);
            }

            return BuildPlayerDisplayFromProvider(stream, channels, frames, onProgress, cancellationToken);
        }
        finally
        {
            try
            {
                stream?.Dispose();
            }
            catch
            {
            }

            gate.Release();
        }
    }

    /// <summary>
    /// プレイリスト列用。全曲共通の粗い棒本数へ正規化した振幅（0..1）。
    /// デコードは避けられないが、バケット数を抑え標本を間引いて速くする。
    /// </summary>
    public static float[] BuildPlaylistBarsFromPath(
        string path,
        int barCount = PlaylistBarCount,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        barCount = Math.Clamp(barCount, 1, PlaylistBarCountMax);
        var gate = PathDecodeGate(path);
        gate.Wait(cancellationToken);
        WaveStream? stream = null;
        try
        {
            stream = AudioCodec.OpenPlaybackStream(path);
            using var cancelReg = cancellationToken.Register(static state =>
            {
                try
                {
                    ((WaveStream?)state)?.Dispose();
                }
                catch
                {
                }
            }, stream);
            var format = stream.WaveFormat;
            var channels = Math.Max(1, format.Channels);
            var frames = AudioCodec.EstimateStreamFrameCount(stream);
            if (frames <= 0)
            {
                return new float[barCount];
            }

            return BuildPlaylistBarsFromProvider(stream, channels, frames, barCount, cancellationToken);
        }
        finally
        {
            try
            {
                stream?.Dispose();
            }
            catch
            {
            }

            gate.Release();
        }
    }

    /// <summary>走査中のピークは後半が 0 のままなので、プレイリスト棒に使わない。</summary>
    public static bool CanBuildPlaylistBarsFromPeaks(PeakPyramid peaks) =>
        !peaks.IsEmpty && !peaks.IsBuilding && peaks.FrameCount > 0;

    /// <summary>既存ピークからプレイリスト棒を起こす（再デコードしない）。</summary>
    public static float[] BuildPlaylistBarsFromPeaks(PeakPyramid peaks, int barCount = PlaylistBarCount)
    {
        barCount = Math.Clamp(barCount, 1, PlaylistBarCountMax);
        if (peaks.IsEmpty || peaks.FrameCount <= 0)
        {
            return new float[barCount];
        }

        var mins = new float[barCount];
        var maxs = new float[barCount];
        var written = peaks.ReadRange(
            0,
            peaks.FrameCount,
            barCount,
            channel: 0,
            mins,
            maxs);
        var bars = new float[barCount];
        var peak = 0f;
        for (var i = 0; i < written; i++)
        {
            var amp = Math.Max(Math.Abs(mins[i]), Math.Abs(maxs[i]));
            bars[i] = amp;
            if (amp > peak)
            {
                peak = amp;
            }
        }

        if (peak > 0f)
        {
            var scale = 1f / peak;
            for (var i = 0; i < written; i++)
            {
                bars[i] *= scale;
            }
        }

        return bars;
    }

    private static float[] BuildPlaylistBarsFromProvider(
        NAudio.Wave.WaveStream stream,
        int channels,
        long frames,
        int barCount,
        CancellationToken cancellationToken)
    {
        channels = Math.Max(1, channels);
        barCount = Math.Clamp(barCount, 1, PlaylistBarCountMax);
        var estimate = Math.Max(1, frames);
        var baseBucket = Math.Max(1L, (estimate + barCount - 1) / barCount);
        // 棒あたり数サンプルで足りる。間引きは荒くて良い。
        var stride = Math.Max(1, (int)(baseBucket / 8));
        var samples = new List<(long Frame, float Amp)>(barCount * 8);

        const int chunkFrames = 65536;
        var chunk = new float[chunkFrames * channels];
        var provider = AudioCodec.AsSampleProvider(stream);
        long frame = 0;
        var emptyReads = 0;
        var recoveries = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hintFrames = frame < estimate ? estimate - frame : chunkFrames;
            var wantSamples = (int)Math.Min((long)chunk.Length, hintFrames * channels);
            wantSamples -= wantSamples % channels;
            if (wantSamples < channels)
            {
                break;
            }

            var gotSamples = ReadSamples(provider, chunk, wantSamples);
            if (gotSamples <= 0)
            {
                emptyReads++;
                if (frame >= estimate || emptyReads > 8)
                {
                    if (frame < estimate
                        && recoveries < 2
                        && TryRecoverSampleProvider(stream, frame, ref provider))
                    {
                        recoveries++;
                        emptyReads = 0;
                        continue;
                    }

                    break;
                }

                continue;
            }

            emptyReads = 0;
            var gotFrames = gotSamples / channels;
            if (gotFrames <= 0)
            {
                break;
            }

            for (var i = 0; i < gotFrames; i += stride)
            {
                var src = i * channels;
                float amp;
                if (channels == 1)
                {
                    amp = Math.Abs(chunk[src]);
                }
                else if (channels == 2)
                {
                    amp = Math.Max(Math.Abs(chunk[src]), Math.Abs(chunk[src + 1]));
                }
                else
                {
                    ChannelMix.Envelope(chunk.AsSpan(src, channels), out var min, out var max);
                    amp = Math.Max(Math.Abs(min), Math.Abs(max));
                }

                if (amp > 0f)
                {
                    samples.Add((frame + i, amp));
                }
            }

            frame += gotFrames;
        }

        return RebinPlaylistAmps(samples, frame, barCount);
    }

    /// <summary>
    /// 推定尺ではなく実デコード長で棒へ載せる。短いと末尾に寄り、長いと後半が空になる。
    /// </summary>
    internal static float[] RebinPlaylistAmps(
        IReadOnlyList<(long Frame, float Amp)> samples,
        long actualFrames,
        int barCount)
    {
        barCount = Math.Clamp(barCount, 1, PlaylistBarCountMax);
        var bars = new float[barCount];
        var span = Math.Max(1, actualFrames);
        for (var i = 0; i < samples.Count; i++)
        {
            var (sampleFrame, amp) = samples[i];
            if (amp <= 0f)
            {
                continue;
            }

            var bucket = (int)Math.Min(barCount - 1, sampleFrame * barCount / span);
            if (amp > bars[bucket])
            {
                bars[bucket] = amp;
            }
        }

        var peak = 0f;
        for (var i = 0; i < bars.Length; i++)
        {
            if (bars[i] > peak)
            {
                peak = bars[i];
            }
        }

        if (peak > 0f)
        {
            var scale = 1f / peak;
            for (var i = 0; i < bars.Length; i++)
            {
                bars[i] *= scale;
            }
        }

        return bars;
    }

    private static PeakPyramid BuildPlayerDisplayFromProvider(
        NAudio.Wave.WaveStream stream,
        int channels,
        long frames,
        Action<PeakPyramid>? onProgress,
        CancellationToken cancellationToken)
    {
        channels = Math.Max(1, channels);
        var maxBaseBuckets = PlayerDisplayBaseBuckets;
        var baseBucket = (int)Math.Max(1L, (frames + maxBaseBuckets - 1) / maxBaseBuckets);
        var baseCount = Math.Max(1, (int)((frames + baseBucket - 1) / baseBucket));
        var mins = new float[baseCount];
        var maxs = new float[baseCount];
        Array.Fill(mins, float.MaxValue);
        Array.Fill(maxs, float.MinValue);

        // 大きなチャンクで MF デコードの呼び出し回数を減らす。
        const int chunkFrames = 65536;
        var chunk = new float[chunkFrames * channels];
        var provider = AudioCodec.AsSampleProvider(stream);
        long frame = 0;
        var emptyReads = 0;
        var recoveries = 0;
        var lastProgressMs = Environment.TickCount64;
        var timelineFrames = Math.Max(1, frames);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hintFrames = frame < timelineFrames ? timelineFrames - frame : chunkFrames;
            var wantSamples = (int)Math.Min((long)chunk.Length, hintFrames * channels);
            wantSamples -= wantSamples % channels;
            if (wantSamples < channels)
            {
                break;
            }

            var gotSamples = ReadSamples(provider, chunk, wantSamples);
            if (gotSamples <= 0)
            {
                emptyReads++;
                if (frame >= timelineFrames || emptyReads > 8)
                {
                    if (frame < timelineFrames
                        && recoveries < 2
                        && TryRecoverSampleProvider(stream, frame, ref provider))
                    {
                        recoveries++;
                        emptyReads = 0;
                        continue;
                    }

                    break;
                }

                continue;
            }

            emptyReads = 0;
            var gotFrames = gotSamples / channels;
            if (gotFrames <= 0)
            {
                break;
            }

            EnsureMonoBuckets(ref mins, ref maxs, frame + gotFrames, baseBucket);
            AccumulateMonoEnvelope(chunk, channels, gotFrames, frame, baseBucket, mins, maxs);
            frame += gotFrames;
            if (frame > timelineFrames)
            {
                timelineFrames = frame;
            }

            if (onProgress is not null)
            {
                var now = Environment.TickCount64;
                if (now - lastProgressMs >= 40 || frame >= timelineFrames)
                {
                    lastProgressMs = now;
                    onProgress(SnapshotPlayerPeaks(mins, maxs, timelineFrames, frame, baseBucket));
                }
            }
        }

        TrimMonoBuckets(ref mins, ref maxs, frame, baseBucket);
        FinalizeUnsetBuckets(mins, maxs);
        // 推定より早く EOF なら、埋まった長さを正とする（タイムラインと波形の尺を揃える）。
        var actual = Math.Max(1, frame);
        return FromBasePeaks(mins, maxs, channels: 1, actual, baseBucket, actual);
    }

    private static int ReadSamples(NAudio.Wave.ISampleProvider provider, float[] chunk, int wantSamples)
    {
        try
        {
            return provider.Read(chunk, 0, wantSamples);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException
                                       or InvalidOperationException
                                       or InvalidDataException)
        {
            // Media Foundation は Length を超えると 0xC00D36B2 で落ちる。
            return 0;
        }
    }

    private static bool TryRecoverSampleProvider(
        NAudio.Wave.WaveStream stream,
        long frame,
        ref NAudio.Wave.ISampleProvider provider)
    {
        // MF は Position 代入が SetCurrentPosition になり、ファイルによっては 0xC00D36B2。
        if (stream is not BlockAlignedWaveStream)
        {
            return false;
        }

        try
        {
            var block = Math.Max(1, stream.WaveFormat.BlockAlign);
            var pos = frame * (long)block;
            if (pos < 0 || (stream.Length > 0 && pos >= stream.Length))
            {
                return false;
            }

            stream.Position = pos;
            provider = AudioCodec.AsSampleProvider(stream);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void EnsureMonoBuckets(ref float[] mins, ref float[] maxs, long frameCount, int baseBucket)
    {
        var needed = Math.Max(1, (int)((Math.Max(1, frameCount) + baseBucket - 1) / baseBucket));
        if (needed <= mins.Length)
        {
            return;
        }

        var next = Math.Max(needed, mins.Length * 2);
        var newMin = new float[next];
        var newMax = new float[next];
        Array.Fill(newMin, float.MaxValue);
        Array.Fill(newMax, float.MinValue);
        Array.Copy(mins, newMin, mins.Length);
        Array.Copy(maxs, newMax, maxs.Length);
        mins = newMin;
        maxs = newMax;
    }

    private static void TrimMonoBuckets(ref float[] mins, ref float[] maxs, long frameCount, int baseBucket)
    {
        var used = Math.Max(1, (int)((Math.Max(1, frameCount) + baseBucket - 1) / baseBucket));
        if (used >= mins.Length)
        {
            return;
        }

        Array.Resize(ref mins, used);
        Array.Resize(ref maxs, used);
    }

    private static void AccumulateMonoEnvelope(
        float[] chunk,
        int channels,
        int gotFrames,
        long startFrame,
        int baseBucket,
        float[] mins,
        float[] maxs)
    {
        for (var i = 0; i < gotFrames; i++)
        {
            var src = i * channels;
            float min;
            float max;
            if (channels == 1)
            {
                min = max = chunk[src];
            }
            else if (channels == 2)
            {
                var l = chunk[src];
                var r = chunk[src + 1];
                min = Math.Min(l, r);
                max = Math.Max(l, r);
            }
            else
            {
                ChannelMix.Envelope(chunk.AsSpan(src, channels), out min, out max);
            }

            var bucket = (int)((startFrame + i) / baseBucket);
            if ((uint)bucket >= (uint)mins.Length)
            {
                continue;
            }
            if (min < mins[bucket])
            {
                mins[bucket] = min;
            }

            if (max > maxs[bucket])
            {
                maxs[bucket] = max;
            }
        }
    }

    private static void FinalizeUnsetBuckets(float[] mins, float[] maxs)
    {
        for (var i = 0; i < mins.Length; i++)
        {
            if (mins[i] > maxs[i])
            {
                mins[i] = 0;
                maxs[i] = 0;
            }
        }
    }

    private static PeakPyramid SnapshotPlayerPeaks(
        float[] mins,
        float[] maxs,
        long frames,
        long filledFrames,
        int baseBucket)
    {
        var snapMin = (float[])mins.Clone();
        var snapMax = (float[])maxs.Clone();
        FinalizeUnsetBuckets(snapMin, snapMax);
        return FromBasePeaks(snapMin, snapMax, channels: 1, frames, baseBucket, filledFrames);
    }

    private static PeakPyramid BuildMonoEnvelope(
        float[] interleaved,
        int channels,
        int sampleCount,
        int maxBaseBuckets)
    {
        channels = Math.Max(1, channels);
        sampleCount = Math.Clamp(sampleCount, 0, interleaved.Length);
        if (sampleCount < channels)
        {
            return new PeakPyramid([[]], [[]], 1, 0, 1, 0);
        }

        var frames = sampleCount / channels;
        maxBaseBuckets = Math.Max(1, maxBaseBuckets);
        var baseBucket = (int)Math.Max(1L, (frames + maxBaseBuckets - 1) / maxBaseBuckets);
        var baseCount = (int)((frames + baseBucket - 1) / baseBucket);
        var mins = new float[baseCount];
        var maxs = new float[baseCount];
        Array.Fill(mins, float.MaxValue);
        Array.Fill(maxs, float.MinValue);

        for (var frame = 0; frame < frames; frame++)
        {
            var src = frame * channels;
            ChannelMix.Envelope(interleaved.AsSpan(src, channels), out var min, out var max);
            var bucket = frame / baseBucket;
            if (min < mins[bucket])
            {
                mins[bucket] = min;
            }

            if (max > maxs[bucket])
            {
                maxs[bucket] = max;
            }
        }

        for (var i = 0; i < mins.Length; i++)
        {
            if (mins[i] > maxs[i])
            {
                mins[i] = 0;
                maxs[i] = 0;
            }
        }

        return FromBasePeaks(mins, maxs, channels: 1, frames, baseBucket, frames);
    }

    public static PeakPyramid Build(float[] interleaved, int channels, int sampleCount, int maxBaseBuckets)
    {
        channels = Math.Max(1, channels);
        sampleCount = Math.Clamp(sampleCount, 0, interleaved.Length);
        if (sampleCount < channels)
        {
            return new PeakPyramid([[]], [[]], channels, 0, 1, 0);
        }

        var frames = sampleCount / channels;
        maxBaseBuckets = Math.Max(1, maxBaseBuckets);
        var baseBucket = (int)Math.Max(1L, (frames + maxBaseBuckets - 1) / maxBaseBuckets);
        var baseCount = (int)((frames + baseBucket - 1) / baseBucket);
        var mins = new float[baseCount * channels];
        var maxs = new float[baseCount * channels];
        Array.Fill(mins, float.MaxValue);
        Array.Fill(maxs, float.MinValue);

        for (var frame = 0; frame < frames; frame++)
        {
            var bucket = frame / baseBucket;
            var src = frame * channels;
            var dst = bucket * channels;
            for (var ch = 0; ch < channels; ch++)
            {
                var sample = interleaved[src + ch];
                var index = dst + ch;
                if (sample < mins[index])
                {
                    mins[index] = sample;
                }

                if (sample > maxs[index])
                {
                    maxs[index] = sample;
                }
            }
        }

        for (var i = 0; i < mins.Length; i++)
        {
            if (mins[i] > maxs[i])
            {
                mins[i] = 0;
                maxs[i] = 0;
            }
        }

        return FromBasePeaks(mins, maxs, channels, frames, baseBucket, frames);
    }

    /// <summary>
    /// ピーク上で frame 付近が無音か。未走査・空なら判定できないので false。
    /// </summary>
    public bool TryIsSilent(long frame, float thresholdLinear, int holdFrames, out bool silent)
    {
        silent = false;
        if (IsEmpty || BaseBucketFrames <= 0 || _minLevels.Length == 0)
        {
            return false;
        }

        var filled = Math.Min(FilledFrames, FrameCount);
        if (frame < 0 || frame >= filled)
        {
            return false;
        }

        holdFrames = Math.Max(0, holdFrames);
        var from = Math.Max(0, frame - holdFrames);
        var to = frame + holdFrames + 1;
        if (to > filled)
        {
            if (IsBuilding)
            {
                return false;
            }

            to = filled;
        }

        silent = FindNextAudibleFrame(from, to, thresholdLinear) >= to;
        return true;
    }

    /// <summary>
    /// [startFrame, endFrame) のうち、しきい値以上のピークがある最初のフレーム（バケット先頭）。
    /// ピークが無いか未走査なら startFrame。残りが無音なら走査末尾。
    /// </summary>
    public long FindNextAudibleFrame(long startFrame, long endFrame, float thresholdLinear)
    {
        if (IsEmpty || BaseBucketFrames <= 0 || _minLevels.Length == 0)
        {
            return startFrame;
        }

        var filled = Math.Min(FilledFrames, FrameCount);
        if (filled <= 0)
        {
            return startFrame;
        }

        startFrame = Math.Clamp(startFrame, 0, filled);
        endFrame = Math.Clamp(endFrame, startFrame, filled);
        if (startFrame >= endFrame)
        {
            return endFrame;
        }

        var channels = Math.Max(1, Channels);
        var mins = _minLevels[0];
        var maxs = _maxLevels[0];
        var bucketCount = mins.Length / channels;
        if (bucketCount <= 0)
        {
            return startFrame;
        }

        var floor = Math.Max(0f, thresholdLinear);
        var first = (int)Math.Min(bucketCount - 1, startFrame / BaseBucketFrames);
        var last = (int)Math.Min(bucketCount - 1, (endFrame - 1) / BaseBucketFrames);
        for (var b = first; b <= last; b++)
        {
            if (BucketAbsPeak(mins, maxs, channels, b) >= floor)
            {
                var at = (long)b * BaseBucketFrames;
                return at < startFrame ? startFrame : Math.Min(at, endFrame);
            }
        }

        return endFrame;
    }

    private static float BucketAbsPeak(float[] mins, float[] maxs, int channels, int bucket)
    {
        var peak = 0f;
        var index = bucket * channels;
        for (var ch = 0; ch < channels; ch++)
        {
            var at = index + ch;
            peak = Math.Max(peak, Math.Abs(mins[at]));
            peak = Math.Max(peak, Math.Abs(maxs[at]));
        }

        return peak;
    }

    /// <summary>
    /// [startFrame, endFrame) を peakCount バケットへ集計する。
    /// 戻り値は実際に書いたバケット数。mins/maxs は呼び出し側バッファ。
    /// </summary>
    public int ReadRange(long startFrame, long endFrame, int peakCount, int channel, float[] mins, float[] maxs)
    {
        if ((uint)channel >= (uint)Channels || mins.Length < peakCount || maxs.Length < peakCount)
        {
            return 0;
        }

        return ReadRangeCore(startFrame, endFrame, peakCount, mins, maxs, packed: false, channel);
    }

    /// <summary>
    /// 全チャンネルを 1 走査で集計する。mins/maxs は [column * Channels + ch]。
    /// <paramref name="lodBias"/> は選んだミップをさらに何段粗くするか（エディタの見た目用）。
    /// </summary>
    public int ReadRangePacked(
        long startFrame,
        long endFrame,
        int peakCount,
        float[] mins,
        float[] maxs,
        int lodBias = 0)
    {
        var needed = peakCount * Math.Max(1, Channels);
        if (mins.Length < needed || maxs.Length < needed)
        {
            return 0;
        }

        return ReadRangeCore(
            startFrame,
            endFrame,
            peakCount,
            mins,
            maxs,
            packed: true,
            channel: 0,
            lodBias);
    }

    private int ReadRangeCore(
        long startFrame,
        long endFrame,
        int peakCount,
        float[] mins,
        float[] maxs,
        bool packed,
        int channel,
        int lodBias = 0)
    {
        if (IsEmpty || peakCount <= 0)
        {
            return 0;
        }

        startFrame = Math.Clamp(startFrame, 0, FrameCount);
        endFrame = Math.Clamp(endFrame, startFrame, FrameCount);
        var rangeFrames = endFrame - startFrame;
        if (rangeFrames <= 0)
        {
            return 0;
        }

        var channels = Channels;
        // フレーム数が画素数より少なくても全カラムを埋める。
        // 低サンプルレートでは FrameCount < 幅 になりやすく、Min すると波形だけ左に縮む。
        var buckets = peakCount;
        var framesPerBucket = rangeFrames / (double)buckets;
        var level = 0;
        while (level + 1 < _minLevels.Length
            && ((long)BaseBucketFrames << (level + 1)) <= framesPerBucket)
        {
            level++;
        }

        if (lodBias > 0)
        {
            level = Math.Min(_minLevels.Length - 1, level + lodBias);
        }

        var levelBucketFrames = (long)BaseBucketFrames << level;
        var levelMins = _minLevels[level];
        var levelMaxs = _maxLevels[level];
        var levelBuckets = levelMins.Length / channels;
        if (levelBuckets <= 0)
        {
            return 0;
        }

        for (var i = 0; i < buckets; i++)
        {
            var f0 = startFrame + i * rangeFrames / buckets;
            var f1 = startFrame + (i + 1) * rangeFrames / buckets;
            if (f1 <= f0)
            {
                f1 = f0 + 1;
            }

            var b0 = (int)Math.Clamp(f0 / levelBucketFrames, 0, levelBuckets - 1);
            var b1 = (int)Math.Clamp((f1 - 1) / levelBucketFrames, b0, levelBuckets - 1);
            if (packed)
            {
                var dest = i * channels;
                if (b0 == b1)
                {
                    var src = b0 * channels;
                    for (var ch = 0; ch < channels; ch++)
                    {
                        mins[dest + ch] = levelMins[src + ch];
                        maxs[dest + ch] = levelMaxs[src + ch];
                    }

                    continue;
                }

                for (var ch = 0; ch < channels; ch++)
                {
                    mins[dest + ch] = float.MaxValue;
                    maxs[dest + ch] = float.MinValue;
                }

                for (var b = b0; b <= b1; b++)
                {
                    var src = b * channels;
                    for (var ch = 0; ch < channels; ch++)
                    {
                        var min = levelMins[src + ch];
                        var max = levelMaxs[src + ch];
                        if (min < mins[dest + ch])
                        {
                            mins[dest + ch] = min;
                        }

                        if (max > maxs[dest + ch])
                        {
                            maxs[dest + ch] = max;
                        }
                    }
                }

                for (var ch = 0; ch < channels; ch++)
                {
                    if (mins[dest + ch] > maxs[dest + ch])
                    {
                        mins[dest + ch] = 0;
                        maxs[dest + ch] = 0;
                    }
                }
            }
            else
            {
                var min = float.MaxValue;
                var max = float.MinValue;
                for (var b = b0; b <= b1; b++)
                {
                    var index = b * channels + channel;
                    if (levelMins[index] < min)
                    {
                        min = levelMins[index];
                    }

                    if (levelMaxs[index] > max)
                    {
                        max = levelMaxs[index];
                    }
                }

                if (min > max)
                {
                    min = 0;
                    max = 0;
                }

                mins[i] = min;
                maxs[i] = max;
            }
        }

        return buckets;
    }

    private static PeakPyramid FromBasePeaks(
        float[] mins,
        float[] maxs,
        int channels,
        long frameCount,
        int baseBucket,
        long filledFrames)
    {
        var minLevels = new List<float[]> { mins };
        var maxLevels = new List<float[]> { maxs };
        while (minLevels[^1].Length / channels > 2048)
        {
            var prevMin = minLevels[^1];
            var prevMax = maxLevels[^1];
            var prevBuckets = prevMin.Length / channels;
            var nextBuckets = (prevBuckets + 1) / 2;
            var nextMin = new float[nextBuckets * channels];
            var nextMax = new float[nextBuckets * channels];
            for (var i = 0; i < nextBuckets; i++)
            {
                var a = i * 2;
                var b = Math.Min(a + 1, prevBuckets - 1);
                for (var ch = 0; ch < channels; ch++)
                {
                    var dst = i * channels + ch;
                    nextMin[dst] = Math.Min(prevMin[a * channels + ch], prevMin[b * channels + ch]);
                    nextMax[dst] = Math.Max(prevMax[a * channels + ch], prevMax[b * channels + ch]);
                }
            }

            minLevels.Add(nextMin);
            maxLevels.Add(nextMax);
        }

        return new PeakPyramid([.. minLevels], [.. maxLevels], channels, frameCount, baseBucket, filledFrames);
    }

    /// <summary>同一パスのデコードを直列化する（波形／ラウドネス計測など）。</summary>
    internal static SemaphoreSlim DecodeGateFor(string path) => PathDecodeGate(path);

    private static SemaphoreSlim PathDecodeGate(string path) =>
        DecodeGates.GetOrAdd(path, static _ => new SemaphoreSlim(1, 1));

    /// <summary>テスト用。走査途中のモノラル包絡を再現する。</summary>
    internal static PeakPyramid CreateMonoForTests(
        float[] mins,
        float[] maxs,
        long frameCount,
        int baseBucket,
        long filledFrames) =>
        FromBasePeaks(mins, maxs, channels: 1, frameCount, Math.Max(1, baseBucket), filledFrames);
}
