using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class LayerMusicMixerTests
{
    [Fact]
    public void Bind_UsesShortestTimeline_AndSlot1StartsAtMax()
    {
        var a = MakeDoc(frames: 100, fill: 0.5f);
        var b = MakeDoc(frames: 40, fill: 0.25f);
        var mixer = new LayerMusicMixer();
        mixer.Bind([a, b]);

        Assert.Equal(40, mixer.TimelineFrames);
        Assert.True(mixer.TryGetSlot(0, out _, out var f0, out var b0, out var m0, out var s0));
        Assert.True(mixer.TryGetSlot(1, out _, out var f1, out var b1, out var m1, out var s1));
        Assert.False(mixer.TryGetSlot(2, out _, out _, out _, out _, out _));
        Assert.Equal(1f, f0, 5);
        Assert.Equal(0f, f1, 5);
        Assert.Equal(LayerMusicMixer.BalanceUnity, b0, 5);
        Assert.Equal(LayerMusicMixer.BalanceUnity, b1, 5);
        Assert.False(m0);
        Assert.False(m1);
        Assert.False(s0);
        Assert.False(s1);
    }

    [Fact]
    public void Bind_AcceptsEightSlots()
    {
        var docs = new AudioDocument[LayerMusicMixer.MaxSlots];
        for (var i = 0; i < docs.Length; i++)
        {
            docs[i] = MakeDoc(frames: 16, fill: 0.1f);
        }

        var mixer = new LayerMusicMixer();
        mixer.Bind(docs);
        Assert.Equal(LayerMusicMixer.MaxSlots, 8);
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            Assert.True(mixer.TryGetSlot(i, out _, out var fader, out var balance, out _, out _));
            Assert.Equal(i == 0 ? 1f : 0f, fader, 5);
            Assert.Equal(LayerMusicMixer.BalanceUnity, balance, 5);
        }
    }

    [Fact]
    public void MixRangeInterleaved_IgnoresMinMuteSolo_ButAppliesVol()
    {
        var a = MakeDoc(frames: 8, fill: 0.25f);
        var b = MakeDoc(frames: 8, fill: 0.5f);
        var mixer = new LayerMusicMixer();
        mixer.Bind([a, b]);
        // Bind 後スロット1は MIN。ミュートしてもミックスには含める。Vol. は反映。
        mixer.SetMute(0, true);
        mixer.SetSolo(1, true);
        mixer.SetBalance(1, 0.5f);

        var mixed = mixer.MixRangeInterleaved(new WaveSelection(0, 8));
        Assert.NotNull(mixed);
        Assert.Equal(16, mixed!.Length);
        // 0.25 + 0.5*0.5 = 0.5
        Assert.Equal(0.5f, mixed[0], 3);
        Assert.Equal(0.5f, mixed[1], 3);
        Assert.Equal(0.5f, mixer.VolumeForDocument(b), 5);
    }

    [Fact]
    public void MixFrame_RespectsMuteSoloAndPracticalGain()
    {
        var a = MakeDoc(frames: 8, fill: 1f);
        var b = MakeDoc(frames: 8, fill: 1f);
        var mixer = new LayerMusicMixer();
        mixer.Bind([a, b]);
        mixer.SetFader(1, 1f);

        Span<float> dest = stackalloc float[2];
        mixer.MixFrame(0, dest);
        // ヘッドルーム等減衰なし。両レーン 1.0 を足すとクリップし得る。
        Assert.Equal(2f, dest[0], 3);

        mixer.SetMute(0, true);
        mixer.MixFrame(0, dest);
        Assert.Equal(1f, dest[0], 3);

        mixer.SetMute(0, false);
        mixer.SetSolo(1, true);
        mixer.MixFrame(0, dest);
        Assert.Equal(1f, dest[0], 3);
    }

    [Fact]
    public void Balance_ScalesSlotIndependentlyOfFade()
    {
        var a = MakeDoc(frames: 8, fill: 1f);
        var mixer = new LayerMusicMixer();
        mixer.Bind([a]);
        mixer.SetFader(0, 1f);
        mixer.SetBalance(0, 0.5f);

        Span<float> dest = stackalloc float[2];
        mixer.MixFrame(0, dest);
        Assert.Equal(0.5f, dest[0], 3);

        mixer.SetBalance(0, LayerMusicMixer.BalanceUnity);
        mixer.MixFrame(0, dest);
        Assert.Equal(1f, dest[0], 3);
    }

    [Fact]
    public void PracticalGain_MatchesReferenceCurve()
    {
        Assert.Equal(0f, LayerMusicMixer.PracticalGain(0f));
        Assert.Equal(1f, LayerMusicMixer.PracticalGain(1f), 5);
        Assert.True(LayerMusicMixer.PracticalGain(0.5f) is > 0.3f and < 0.4f);
    }

    [Fact]
    public void CreateDefault_F3_ShowsAnalyzersAndHidesLibrary()
    {
        var preset = WindowLayoutPreset.CreateDefault(WindowLayoutSlot.F3);
        Assert.False(preset.ShowLibraryAndFavorites);
        Assert.False(preset.ShowWaveform);
        Assert.True(preset.ShowAnalyzerArea);
        Assert.True(preset.ShowLevelMeter);
        Assert.True(WindowLayoutPreset.IsLayerMusicLayoutSlot(WindowLayoutSlot.F3));
        Assert.False(WindowLayoutPreset.IsPlayerLayoutSlot(WindowLayoutSlot.F3));
    }

    [Fact]
    public void FormatMasterVolDisplay_IncludesDb()
    {
        Assert.Contains("0.0", LayerMusicMixer.FormatMasterVolDisplay(1f));
        Assert.Contains("−∞", LayerMusicMixer.FormatMasterVolDisplay(0f));
    }

    [Fact]
    public void FormatFadeToastDisplay_KeepsFixedWidth()
    {
        var full = LayerMusicMixer.FormatFadeToastDisplay(1f);
        var mid = LayerMusicMixer.FormatFadeToastDisplay(0.5f);
        var silent = LayerMusicMixer.FormatFadeToastDisplay(0f);
        Assert.Equal(full.Length, mid.Length);
        Assert.Equal(full.Length, silent.Length);
        Assert.Contains("100%", full);
        Assert.Contains("-∞", silent);
        Assert.Contains("dB", mid);
    }

    [Fact]
    public void FormatBalanceBox_AndBalanceFromDb_RoundTripUnity()
    {
        Assert.Equal("0.0", LayerMusicMixer.FormatBalanceBox(LayerMusicMixer.BalanceUnity));
        Assert.Equal("−∞", LayerMusicMixer.FormatBalanceBox(0f));
        Assert.Equal(LayerMusicMixer.BalanceUnity, LayerMusicMixer.BalanceFromDb(0f), 5);
        Assert.Equal(0f, LayerMusicMixer.BalanceFromDb(float.NegativeInfinity));
        Assert.Equal(LayerMusicMixer.BalanceMax, LayerMusicMixer.BalanceFromDb(6.0206f), 3);
    }

    private static AudioDocument MakeDoc(int frames, float fill)
    {
        var interleaved = new float[frames * 2];
        Array.Fill(interleaved, fill);
        return new AudioDocument(interleaved, 48_000, 2, 16, AudioFileKind.Wave, sourcePath: null);
    }
}
