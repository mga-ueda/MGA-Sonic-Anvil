using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.Audio;

/// <summary>選択範囲（または全体）の Peak / RMS / Integrated LKFS を測り、ターゲットへのゲインを出す。</summary>
internal static class NormalizeAnalyzer
{
    /// <summary>Sound Forge 既定に合わせたピーク・ターゲット。</summary>
    public const double DefaultPeakTargetDb = -0.1;

    public const double DefaultRmsTargetDb = -20;

    public const double MinLevelDb = -120;
    public const double MaxLevelDb = 0;

    public static double SnapLevelDb(double levelDb)
    {
        if (!double.IsFinite(levelDb))
        {
            return DefaultPeakTargetDb;
        }

        return Math.Clamp(
            Math.Round(levelDb, 1, MidpointRounding.AwayFromZero),
            MinLevelDb,
            MaxLevelDb);
    }

    public static double SnapLufs(double lufs) =>
        LoudnessMeterEngine.ClampTargetLufs(
            Math.Round(lufs, 1, MidpointRounding.AwayFromZero));

    public static WaveformGainReading Measure(
        float[] interleaved,
        int channels,
        int sampleRate,
        WaveSelection range,
        int channelMask = 0)
    {
        channels = Math.Max(1, channels);
        sampleRate = Math.Max(1000, sampleRate);
        var frames = interleaved.Length / channels;
        range = range.Clamp(frames);
        if (range.IsEmpty || interleaved.Length == 0)
        {
            return new WaveformGainReading(
                float.NegativeInfinity,
                float.NegativeInfinity,
                float.NegativeInfinity);
        }

        var peak = ChannelSamples.Peak(interleaved, channels, channelMask, bufferStartFrame: 0, range);
        var rms = ChannelSamples.Rms(interleaved, channels, channelMask, bufferStartFrame: 0, range);
        var (loudnessPcm, loudnessChannels) = ExtractForLoudness(
            interleaved,
            channels,
            range,
            channelMask);
        var snap = LoudnessMeterEngine.MeasureFile(loudnessPcm, loudnessChannels, sampleRate);
        return new WaveformGainReading(
            snap.IntegratedLufs,
            WaveformGainAnalyzer.LinearToDb(rms),
            WaveformGainAnalyzer.LinearToDb(peak));
    }

    /// <summary>ファイル全体の既存ラウドネスがあれば LKFS だけ先に埋めた読み取り。</summary>
    public static WaveformGainReading? TrySeedFromFileLoudness(
        FileLoudness? loudness,
        bool wholeFile)
    {
        if (!wholeFile || loudness is null)
        {
            return null;
        }

        var integrated = loudness.Value.IntegratedLufs;
        if (!float.IsFinite(integrated))
        {
            return null;
        }

        return new WaveformGainReading(
            integrated,
            float.NegativeInfinity,
            float.NegativeInfinity);
    }

    public static WaveformGainReading Predict(WaveformGainReading current, double gainDb)
    {
        if (WaveformGainAnalyzer.IsNoOp(gainDb))
        {
            return current;
        }

        var linear = (float)WaveformGainAnalyzer.LinearFromDb(gainDb);
        return new WaveformGainReading(
            LoudnessMeterEngine.ApplyLinearGainToLufs(current.IntegratedLufs, linear),
            ShiftDb(current.RmsDb, gainDb),
            ShiftDb(current.PeakDb, gainDb));
    }

    public static bool TryGainDb(
        WaveformGainReading current,
        NormalizeMode mode,
        double targetDb,
        out double gainDb) =>
        TryRequiredGainDb(current, mode, targetDb, out gainDb)
        && !WaveformGainAnalyzer.IsNoOp(gainDb);

    /// <summary>
    /// 計測できるならターゲットへ必要なゲインを返す（実質 0 dB でも true）。
    /// F3 のバランス維持でミックス計測から共通ゲインを決めるときに使う。
    /// </summary>
    public static bool TryRequiredGainDb(
        WaveformGainReading current,
        NormalizeMode mode,
        double targetDb,
        out double gainDb)
    {
        gainDb = 0;
        if (mode == NormalizeMode.Peak)
        {
            if (!float.IsFinite(current.PeakDb))
            {
                return false;
            }

            var peak = WaveformGainAnalyzer.LinearFromDb(current.PeakDb);
            if (!(peak > 1e-8))
            {
                return false;
            }

            var target = Math.Pow(10d, SnapLevelDb(targetDb) / 20d);
            var linear = target / peak;
            gainDb = Math.Abs(linear - 1d) < 1e-6
                ? 0
                : 20d * Math.Log10(linear);
            return double.IsFinite(gainDb);
        }

        var currentDb = mode == NormalizeMode.Rms ? current.RmsDb : current.IntegratedLufs;
        if (!float.IsFinite(currentDb))
        {
            return false;
        }

        var snappedTarget = mode == NormalizeMode.Loudness
            ? SnapLufs(targetDb)
            : SnapLevelDb(targetDb);
        gainDb = WaveformGainAnalyzer.SnapGainDb(snappedTarget - currentDb);
        return true;
    }

    /// <summary>Peak は Sound Forge 互換で線形比（ゲイン dB の 0.1 丸めはしない）。</summary>
    public static bool TryPeakLinearGain(double peakLinear, double targetPeakDb, out double gainDb)
    {
        gainDb = 0;
        if (!(peakLinear > 1e-8))
        {
            return false;
        }

        var target = Math.Pow(10d, SnapLevelDb(targetPeakDb) / 20d);
        var linear = target / peakLinear;
        if (Math.Abs(linear - 1d) < 1e-6)
        {
            return false;
        }

        gainDb = 20d * Math.Log10(linear);
        return double.IsFinite(gainDb) && !WaveformGainAnalyzer.IsNoOp(gainDb);
    }

    public static double ActiveTarget(
        NormalizeMode mode,
        double peakDb,
        double rmsDb,
        double lufs) =>
        mode switch
        {
            NormalizeMode.Rms => SnapLevelDb(rmsDb),
            NormalizeMode.Loudness => SnapLufs(lufs),
            _ => SnapLevelDb(peakDb),
        };

    private static float ShiftDb(float currentDb, double gainDb)
    {
        if (!float.IsFinite(currentDb))
        {
            return currentDb;
        }

        return (float)(currentDb + gainDb);
    }

    private static float[] ExtractRange(float[] interleaved, int channels, WaveSelection range)
    {
        var frames = interleaved.Length / Math.Max(1, channels);
        if (range.StartFrame == 0 && range.Length >= frames)
        {
            return interleaved;
        }

        var length = (int)Math.Min(int.MaxValue, range.Length);
        var copy = new float[length * channels];
        Array.Copy(
            interleaved,
            (int)range.StartFrame * channels,
            copy,
            0,
            copy.Length);
        return copy;
    }

    /// <summary>
    /// ソロ／マスク時は対象チャンネルだけを詰めて測る（Peak／RMS と同じ対象）。
    /// 全チャンネル選択時はスライスをそのまま返す。
    /// </summary>
    private static (float[] Pcm, int Channels) ExtractForLoudness(
        float[] interleaved,
        int channels,
        WaveSelection range,
        int channelMask)
    {
        channels = Math.Max(1, channels);
        var slice = ExtractRange(interleaved, channels, range);
        var selected = new List<int>(channels);
        for (var ch = 0; ch < channels; ch++)
        {
            if (ChannelSolo.Contains(channelMask, ch))
            {
                selected.Add(ch);
            }
        }

        if (selected.Count == 0 || selected.Count == channels)
        {
            return (slice, channels);
        }

        var frames = slice.Length / channels;
        var packedChannels = selected.Count;
        var packed = new float[frames * packedChannels];
        for (var frame = 0; frame < frames; frame++)
        {
            var src = frame * channels;
            var dst = frame * packedChannels;
            for (var i = 0; i < packedChannels; i++)
            {
                packed[dst + i] = slice[src + selected[i]];
            }
        }

        return (packed, packedChannels);
    }
}
