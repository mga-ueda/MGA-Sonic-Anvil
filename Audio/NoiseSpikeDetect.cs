using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.Audio;

/// <summary>
/// プチノイズ検出（過去近傍の中央値残差 + MAD）。
/// 絶対レベルではなく「直前の局所からどれだけ外れたか」で短いインパルスを拾う。
/// 両側窓だと極性反転の編集クリックで MAD が膨らむため、予測は過去のみにする。
/// 全長バッファは確保せずストリーム処理し、長尺でも UI／メモリを詰まらせない。
/// </summary>
internal static class NoiseSpikeDetect
{
    /// <summary>同じ候補の二重検出を避ける下限（ミリ秒）。</summary>
    public const int FloorGapMs = 5;

    /// <summary>スコアが上がったままこれが続くと、段差／アタック扱いとして捨てる（ミリ秒）。</summary>
    public const int MaxImpulseMs = 1;

    /// <summary>中央値／MAD に使う過去近傍の長さ（ミリ秒）。</summary>
    public const double PastWindowMs = 1.5;

    /// <summary>正規分布換算の MAD スケール。</summary>
    private const float MadScale = 1.4826f;

    /// <summary>無音付近で MAD が 0 にならないための下限。</summary>
    private const float MadFloor = 1e-7f;

    public static List<long> CollectFrames(
        float[] interleaved,
        int channels,
        long startFrame,
        long endFrame,
        int sampleRate,
        int soloMask,
        SilenceDetectOptions options,
        CancellationToken cancellationToken = default)
    {
        options = options.Normalized();
        channels = Math.Max(1, channels);
        sampleRate = Math.Max(1, sampleRate);
        var frameCount = interleaved.Length / channels;
        startFrame = Math.Clamp(startFrame, 0, frameCount);
        endFrame = Math.Clamp(endFrame, startFrame, frameCount);
        if (endFrame <= startFrame)
        {
            return [];
        }

        EditorEnterDiag.NoiseNote(
            "NoiseSpikeDetect.CollectFrames.enter",
            $"start={startFrame}; end={endFrame}; frames={endFrame - startFrame}; "
            + $"ch={channels}; pcmSamples={interleaved.Length}; rate={sampleRate}");

        var sigma = options.NoiseSigmaThreshold;
        var minGap = Math.Max(
            SilenceDetectOptions.TimingFrames(sampleRate, options.NoiseMinGapMs),
            SilenceDetectOptions.TimingFrames(sampleRate, FloorGapMs));
        var maxImpulse = Math.Max(1, SilenceDetectOptions.TimingFrames(sampleRate, MaxImpulseMs));
        var pastLen = Math.Max(4, (int)Math.Round(sampleRate * PastWindowMs / 1000.0));
        var impulseFloor = sigma * 0.5f;

        // 候補周辺だけ再計算するので、全長の scores / baselines は持たない。
        float[] scratch;
        float[] absScratch;
        try
        {
            scratch = new float[pastLen];
            absScratch = new float[pastLen];
        }
        catch (OutOfMemoryException ex)
        {
            EditorEnterDiag.NoiseException(
                "NoiseSpikeDetect.scratchAlloc.OOM",
                ex,
                $"pastLen={pastLen}");
            return [];
        }

        var hits = new List<long>();
        long last = long.MinValue / 4;

        // 1 サンプル遅れで局所ピーク判定（prev が峰か）。
        float before = 0f;
        float prev = 0f;
        float prevBaseline = 0f;
        float prevResidual = 0f;
        var havePrev = false;
        var haveBefore = false;

        try
        {
            for (var frame = startFrame; frame < endFrame; frame++)
            {
                if (((frame - startFrame) & 4095) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                ScoreFrame(
                    interleaved,
                    channels,
                    soloMask,
                    frame,
                    startFrame,
                    pastLen,
                    scratch,
                    absScratch,
                    out var score,
                    out var baseline,
                    out var residual);

                if (havePrev
                    && prev >= sigma
                    && (!haveBefore || prev >= before)
                    && prev > score)
                {
                    var peakFrame = frame - 1;
                    if (ImpulseSpanAround(
                            interleaved,
                            channels,
                            soloMask,
                            peakFrame,
                            startFrame,
                            endFrame,
                            pastLen,
                            maxImpulse,
                            impulseFloor,
                            scratch,
                            absScratch) <= maxImpulse
                        && ReturnsToBaseline(
                            interleaved,
                            channels,
                            soloMask,
                            peakFrame,
                            endFrame,
                            prevBaseline,
                            prevResidual,
                            maxImpulse)
                        && peakFrame - last >= minGap)
                    {
                        hits.Add(peakFrame);
                        last = peakFrame;
                    }
                }

                before = prev;
                haveBefore = havePrev;
                prev = score;
                prevBaseline = baseline;
                prevResidual = residual;
                havePrev = true;
            }

            // 末尾フレームが峰のとき。
            if (havePrev
                && prev >= sigma
                && (!haveBefore || prev >= before))
            {
                var peakFrame = endFrame - 1;
                if (ImpulseSpanAround(
                        interleaved,
                        channels,
                        soloMask,
                        peakFrame,
                        startFrame,
                        endFrame,
                        pastLen,
                        maxImpulse,
                        impulseFloor,
                        scratch,
                        absScratch) <= maxImpulse
                    && ReturnsToBaseline(
                        interleaved,
                        channels,
                        soloMask,
                        peakFrame,
                        endFrame,
                        prevBaseline,
                        prevResidual,
                        maxImpulse)
                    && peakFrame - last >= minGap)
                {
                    hits.Add(peakFrame);
                }
            }
        }
        catch (OutOfMemoryException ex)
        {
            EditorEnterDiag.NoiseException(
                "NoiseSpikeDetect.CollectFrames.OOM",
                ex,
                $"hitsSoFar={hits.Count}; start={startFrame}; end={endFrame}");
            return hits;
        }

        EditorEnterDiag.NoiseNote(
            "NoiseSpikeDetect.CollectFrames.exit",
            $"hits={hits.Count}; frames={endFrame - startFrame}");
        return hits;
    }

    private static void ScoreFrame(
        float[] interleaved,
        int channels,
        int soloMask,
        long frame,
        long rangeStart,
        int pastLen,
        float[] scratch,
        float[] absScratch,
        out float score,
        out float baseline,
        out float residual)
    {
        score = 0f;
        baseline = 0f;
        residual = 0f;
        for (var ch = 0; ch < channels; ch++)
        {
            if (!ChannelSolo.Contains(soloMask, ch))
            {
                continue;
            }

            var count = FillPastNeighborhood(
                interleaved,
                channels,
                ch,
                frame,
                rangeStart,
                pastLen,
                scratch);
            if (count < 2)
            {
                continue;
            }

            var median = Median(scratch.AsSpan(0, count));
            var center = interleaved[(int)(frame * channels + ch)];
            var channelResidual = Math.Abs(center - median);
            for (var n = 0; n < count; n++)
            {
                absScratch[n] = Math.Abs(scratch[n] - median);
            }

            var mad = Math.Max(Median(absScratch.AsSpan(0, count)) * MadScale, MadFloor);
            var channelScore = channelResidual / mad;
            if (channelScore > score)
            {
                score = channelScore;
                baseline = median;
                residual = channelResidual;
            }
        }
    }

    /// <summary>峰の左右へ、しきい値以上が何サンプル続くか（最大 maxImpulse 近傍だけ）。</summary>
    private static int ImpulseSpanAround(
        float[] interleaved,
        int channels,
        int soloMask,
        long peakFrame,
        long rangeStart,
        long rangeEnd,
        int pastLen,
        int maxImpulse,
        float floor,
        float[] scratch,
        float[] absScratch)
    {
        var left = peakFrame;
        var leftLimit = Math.Max(rangeStart, peakFrame - maxImpulse);
        while (left > leftLimit)
        {
            ScoreFrame(
                interleaved,
                channels,
                soloMask,
                left - 1,
                rangeStart,
                pastLen,
                scratch,
                absScratch,
                out var score,
                out _,
                out _);
            if (score < floor)
            {
                break;
            }

            left--;
        }

        var right = peakFrame;
        var rightLimit = Math.Min(rangeEnd - 1, peakFrame + maxImpulse);
        while (right < rightLimit)
        {
            ScoreFrame(
                interleaved,
                channels,
                soloMask,
                right + 1,
                rangeStart,
                pastLen,
                scratch,
                absScratch,
                out var score,
                out _,
                out _);
            if (score < floor)
            {
                break;
            }

            right++;
        }

        return (int)(right - left + 1);
    }

    /// <summary>[frame-pastLen, frame) を scratch へ。ファイル／解析範囲の手前は切る。</summary>
    private static int FillPastNeighborhood(
        float[] interleaved,
        int channels,
        int channel,
        long frame,
        long rangeStart,
        int pastLen,
        float[] scratch)
    {
        var from = Math.Max(rangeStart, frame - pastLen);
        var count = 0;
        for (var f = from; f < frame; f++)
        {
            scratch[count++] = interleaved[(int)(f * channels + channel)];
        }

        return count;
    }

    private static float Median(Span<float> values)
    {
        values.Sort();
        var mid = values.Length / 2;
        if ((values.Length & 1) == 1)
        {
            return values[mid];
        }

        return 0.5f * (values[mid - 1] + values[mid]);
    }

    /// <summary>ピーク直後に、直前ベースライン付近へ戻るか。戻らなければ段差／アタック。</summary>
    private static bool ReturnsToBaseline(
        float[] interleaved,
        int channels,
        int soloMask,
        long peakFrame,
        long endFrame,
        float baseline,
        float residual,
        int maxImpulse)
    {
        var tol = Math.Max(residual * 0.25f, MadFloor * 100f);
        var limit = Math.Min(endFrame, peakFrame + maxImpulse + 1);
        for (var frame = peakFrame + 1; frame < limit; frame++)
        {
            if (MaxAbsDeviation(interleaved, channels, frame, soloMask, baseline) <= tol)
            {
                return true;
            }
        }

        return false;
    }

    private static float MaxAbsDeviation(
        float[] interleaved,
        int channels,
        long frame,
        int soloMask,
        float baseline)
    {
        var index = (int)(frame * channels);
        if (index < 0 || index + channels > interleaved.Length)
        {
            return 0;
        }

        float peak = 0;
        for (var ch = 0; ch < channels; ch++)
        {
            if (!ChannelSolo.Contains(soloMask, ch))
            {
                continue;
            }

            var deviation = Math.Abs(interleaved[index + ch] - baseline);
            if (deviation > peak)
            {
                peak = deviation;
            }
        }

        return peak;
    }
}
