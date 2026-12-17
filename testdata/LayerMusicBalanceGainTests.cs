using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class LayerMusicBalanceGainTests
{
    [Fact]
    public void TryMixGainDb_UsesSummedMixNotQuietLaneAlone()
    {
        // 各レーン単独ピークは -6 dBFS 相当だが、加算すると約 0 dBFS。
        var a = MakeDoc(frames: 48_000, fill: 0.5f);
        var b = MakeDoc(frames: 48_000, fill: 0.5f);
        var mixer = new LayerMusicMixer();
        mixer.Bind([a, b]);

        var range = new WaveSelection(0, mixer.TimelineFrames);
        Assert.True(
            LayerMusicBalanceGain.TryMixGainDb(
                mixer,
                range,
                NormalizeMode.Peak,
                targetDb: -0.1,
                out var mixGain,
                out var mixReading));

        // 単独レーンなら +約6 dB が要るが、ミックスはほぼターゲット付近なのでゲインは小さい。
        Assert.True(float.IsFinite(mixReading.PeakDb));
        Assert.True(mixReading.PeakDb > -1f, $"mix peak was {mixReading.PeakDb}");
        Assert.True(mixGain < 1.0, $"shared gain was {mixGain}");
        Assert.True(mixGain > -1.0, $"shared gain was {mixGain}");
    }

    [Fact]
    public void TryMixGainDb_AppliesLaneVol()
    {
        var a = MakeDoc(frames: 48_000, fill: 0.5f);
        var b = MakeDoc(frames: 48_000, fill: 0.5f);
        var mixer = new LayerMusicMixer();
        mixer.Bind([a, b]);
        mixer.SetBalance(0, 0f);
        mixer.SetBalance(1, 0f);

        var range = new WaveSelection(0, mixer.TimelineFrames);
        Assert.False(
            LayerMusicBalanceGain.TryMixGainDb(
                mixer,
                range,
                NormalizeMode.Peak,
                targetDb: -0.1,
                out _,
                out var silentReading));
        Assert.True(
            !float.IsFinite(silentReading.PeakDb) || silentReading.PeakDb < -60f,
            $"expected silence, peak was {silentReading.PeakDb}");
    }

    private static AudioDocument MakeDoc(int frames, float fill)
    {
        var pcm = new float[frames * 2];
        Array.Fill(pcm, fill);
        return new AudioDocument(pcm, 48_000, 2, 16, AudioFileKind.Wave, sourcePath: null);
    }
}
