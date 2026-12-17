using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.Audio;

/// <summary>
/// F3 レイヤーミュージックで、全レーンの Vol. 付きミックス Peak／RMS／LKFS から
/// 共通ゲインを決め、レーン間の相対レベルを保つ（MAX／MIN／S／M は見ない。Vol. は反映）。
/// </summary>
internal static class LayerMusicBalanceGain
{
    /// <summary>
    /// 全レーンの Vol. 付きミックスを測り、ターゲットへ必要な共通ゲインを返す。実質 0 dB なら false。
    /// </summary>
    public static bool TryMixGainDb(
        LayerMusicMixer mixer,
        WaveSelection range,
        NormalizeMode mode,
        double targetDb,
        out double gainDb,
        out WaveformGainReading mixReading)
    {
        gainDb = 0;
        mixReading = new WaveformGainReading(
            float.NegativeInfinity,
            float.NegativeInfinity,
            float.NegativeInfinity);

        var interleaved = mixer.MixRangeInterleaved(range);
        if (interleaved is null || interleaved.Length == 0)
        {
            return false;
        }

        var channels = Math.Max(1, mixer.Channels);
        var frames = interleaved.Length / channels;
        mixReading = NormalizeAnalyzer.Measure(
            interleaved,
            channels,
            mixer.SampleRate,
            new WaveSelection(0, frames),
            channelMask: 0);

        return NormalizeAnalyzer.TryRequiredGainDb(mixReading, mode, targetDb, out gainDb)
            && !WaveformGainAnalyzer.IsNoOp(gainDb);
    }
}
