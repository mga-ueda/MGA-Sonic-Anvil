using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class PlaybackSpeedTests
{
    [Fact]
    public void DefaultSpeed_IsUnity()
    {
        var provider = MakeProvider(300);
        Assert.Equal(1, provider.PlaybackSpeed);
        Assert.False(provider.SetPlaybackSpeed(1));
    }

    [Fact]
    public void SetPlaybackSpeed_SnapsToFastOrUnityOrRewind()
    {
        var provider = MakeProvider(300);
        Assert.True(provider.SetPlaybackSpeed(PlaybackSampleProvider.FastSpeed));
        Assert.Equal(PlaybackSampleProvider.FastSpeed, provider.PlaybackSpeed);
        Assert.False(provider.SetPlaybackSpeed(4));
        Assert.True(provider.SetPlaybackSpeed(-PlaybackSampleProvider.FastSpeed));
        Assert.Equal(-PlaybackSampleProvider.FastSpeed, provider.PlaybackSpeed);
        Assert.False(provider.SetPlaybackSpeed(-4));
        Assert.True(provider.SetPlaybackSpeed(0));
        Assert.Equal(1, provider.PlaybackSpeed);
    }

    [Fact]
    public void SetPlaybackSpeed_SnapsToHalfAndQuarter()
    {
        var provider = MakeProvider(300);
        Assert.True(provider.SetPlaybackSpeed(PlaybackSampleProvider.HalfSpeed));
        Assert.Equal(PlaybackSampleProvider.HalfSpeed, provider.PlaybackSpeed);
        Assert.False(provider.SetPlaybackSpeed(0.6));
        Assert.True(provider.SetPlaybackSpeed(PlaybackSampleProvider.QuarterSpeed));
        Assert.Equal(PlaybackSampleProvider.QuarterSpeed, provider.PlaybackSpeed);
        Assert.False(provider.SetPlaybackSpeed(0.2));
        Assert.True(provider.SetPlaybackSpeed(-PlaybackSampleProvider.HalfSpeed));
        Assert.Equal(-PlaybackSampleProvider.HalfSpeed, provider.PlaybackSpeed);
        Assert.True(provider.SetPlaybackSpeed(-PlaybackSampleProvider.QuarterSpeed));
        Assert.Equal(-PlaybackSampleProvider.QuarterSpeed, provider.PlaybackSpeed);
        Assert.True(provider.SetPlaybackSpeed(1));
        Assert.Equal(1, provider.PlaybackSpeed);
    }

    [Fact]
    public void HalfSpeed_AdvancesCursorAtHalfRateWithPitchChange()
    {
        var provider = MakeProvider(300);
        provider.SetPlaybackSpeed(PlaybackSampleProvider.HalfSpeed);

        var buffer = new float[40 * 2];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.Equal(20, provider.CursorFrame);
        // 可変速経路（|speed|≤1.5 はシャトル減衰なし）。補間でわずかに振れるので幅で見る。
        Assert.InRange(buffer[^2], 0.19f, 0.21f);
    }

    [Fact]
    public void QuarterSpeedRewind_RetreatsCursorAtQuarterRate()
    {
        var provider = MakeProvider(300);
        provider.SeekFrame(200);
        provider.SetPlaybackSpeed(-PlaybackSampleProvider.QuarterSpeed);

        var buffer = new float[20 * 2];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.Equal(195, provider.CursorFrame);
        Assert.Equal(0.2f, buffer[0], 3);
    }

    [Fact]
    public void FastSpeed_AdvancesCursorThreefold()
    {
        var provider = MakeProvider(300);
        provider.SetPlaybackSpeed(PlaybackSampleProvider.FastSpeed);

        var buffer = new float[20 * 2];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.Equal(60, provider.CursorFrame);
    }

    [Fact]
    public void FastSpeed_KeepsOriginalPitchOnFirstGrain()
    {
        var rate = 48000;
        var samples = new float[rate * 2];
        for (var i = 0; i < rate; i++)
        {
            var value = (float)Math.Sin(2 * Math.PI * 1000 * i / rate);
            samples[i * 2] = value;
            samples[i * 2 + 1] = value;
        }

        var document = new AudioDocument(samples, rate, 2, 16, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.SetDeviceSampleRate(rate);
        provider.Bind(document, 0, playRange: null, loop: false);
        provider.SetPlaybackSpeed(PlaybackSampleProvider.FastSpeed);

        var frames = 1000;
        var buffer = new float[frames * 2];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        for (var i = 0; i < frames; i++)
        {
            Assert.Equal(samples[i * 2] * PlaybackSampleProvider.ShuttleGainLinear, buffer[i * 2], 3);
        }

        Assert.Equal(frames * 3, provider.CursorFrame);
    }

    [Fact]
    public void UnitySpeed_AdvancesCursorOneToOne()
    {
        var provider = MakeProvider(300);
        var buffer = new float[20 * 2];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.Equal(20, provider.CursorFrame);
    }

    [Fact]
    public void SetPlaybackSpeed_AppliesOnNextReadWithoutRebind()
    {
        var provider = MakeProvider(300);
        var first = new float[10 * 2];
        Assert.Equal(first.Length, provider.Read(first, 0, first.Length));
        Assert.Equal(10, provider.CursorFrame);

        Assert.True(provider.SetPlaybackSpeed(PlaybackSampleProvider.FastSpeed));
        var second = new float[10 * 2];
        Assert.Equal(second.Length, provider.Read(second, 0, second.Length));
        Assert.Equal(40, provider.CursorFrame);
    }

    [Fact]
    public void RewindSpeed_RetreatsCursorThreefold()
    {
        var provider = MakeProvider(300);
        provider.SeekFrame(200);
        provider.SetPlaybackSpeed(-PlaybackSampleProvider.FastSpeed);

        var buffer = new float[20 * 2];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.Equal(140, provider.CursorFrame);
        Assert.Equal(0.2f * PlaybackSampleProvider.ShuttleGainLinear, buffer[0], 3);
        Assert.Equal(0.2f * PlaybackSampleProvider.ShuttleGainLinear, buffer[2], 3);
    }

    [Fact]
    public void RewindSpeed_PlaysSamplesBackward()
    {
        var samples = new float[80 * 2];
        for (var i = 0; i < 80; i++)
        {
            samples[i * 2] = i;
            samples[i * 2 + 1] = i;
        }

        var document = new AudioDocument(samples, 48000, 2, 16, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.SetDeviceSampleRate(48000);
        provider.Bind(document, 40, playRange: null, loop: false);
        provider.SetPlaybackSpeed(-PlaybackSampleProvider.FastSpeed);

        var buffer = new float[8 * 2];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.Equal(40f * PlaybackSampleProvider.ShuttleGainLinear, buffer[0], 3);
        Assert.Equal(39f * PlaybackSampleProvider.ShuttleGainLinear, buffer[2], 3);
        Assert.Equal(38f * PlaybackSampleProvider.ShuttleGainLinear, buffer[4], 3);
        Assert.Equal(16, provider.CursorFrame);
    }

    [Fact]
    public void RewindSpeed_KeepsOriginalPitchOnFirstGrain()
    {
        var rate = 48000;
        var samples = new float[rate * 2];
        for (var i = 0; i < rate; i++)
        {
            var value = (float)Math.Sin(2 * Math.PI * 1000 * i / rate);
            samples[i * 2] = value;
            samples[i * 2 + 1] = value;
        }

        var document = new AudioDocument(samples, rate, 2, 16, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.SetDeviceSampleRate(rate);
        var origin = 8000;
        provider.Bind(document, origin, playRange: null, loop: false);
        provider.SetPlaybackSpeed(-PlaybackSampleProvider.FastSpeed);

        var frames = 1000;
        var buffer = new float[frames * 2];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        for (var i = 0; i < frames; i++)
        {
            Assert.Equal(samples[(origin - i) * 2] * PlaybackSampleProvider.ShuttleGainLinear, buffer[i * 2], 3);
        }

        Assert.Equal(origin - frames * 3, provider.CursorFrame);
    }

    [Fact]
    public void RewindSpeed_StopsAtStartWithoutEnding()
    {
        var provider = MakeProvider(30);
        provider.SeekFrame(6);
        provider.SetPlaybackSpeed(-PlaybackSampleProvider.FastSpeed);

        var buffer = new float[20 * 2];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.Equal(0, provider.CursorFrame);
        Assert.False(provider.Ended);
    }

    [Fact]
    public void FastSpeed_StillWorksWhenDeviceRateDiffers()
    {
        var samples = new float[300 * 2];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = 0.2f;
        }

        var document = new AudioDocument(samples, 48000, 2, 16, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.SetDeviceSampleRate(96000);
        provider.Bind(document, 0, playRange: null, loop: false);
        provider.SetPlaybackSpeed(PlaybackSampleProvider.FastSpeed);

        var buffer = new float[20 * 2];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        // 出力 20 フレーム × (48k/96k) × 3 = 30 ソースフレーム。
        Assert.Equal(30, provider.CursorFrame);
    }

    [Fact]
    public void Shuttle_AttenuatesBy4dB_AndRestoresAtUnity()
    {
        Assert.Equal(-4, PlaybackSampleProvider.ShuttleGainDb);
        Assert.InRange(PlaybackSampleProvider.ShuttleGainLinear, 0.62f, 0.64f);

        var provider = MakeProvider(300);
        provider.SetPlaybackSpeed(PlaybackSampleProvider.FastSpeed);
        var fast = new float[20 * 2];
        Assert.Equal(fast.Length, provider.Read(fast, 0, fast.Length));
        Assert.Equal(0.2f * PlaybackSampleProvider.ShuttleGainLinear, fast[0], 3);

        provider.SetPlaybackSpeed(-PlaybackSampleProvider.FastSpeed);
        var rewind = new float[10 * 2];
        Assert.Equal(rewind.Length, provider.Read(rewind, 0, rewind.Length));
        Assert.Equal(0.2f * PlaybackSampleProvider.ShuttleGainLinear, rewind[0], 3);

        provider.SetPlaybackSpeed(1);
        var unity = new float[10 * 2];
        Assert.Equal(unity.Length, provider.Read(unity, 0, unity.Length));
        Assert.Equal(0.2f, unity[0], 3);
    }

    [Fact]
    public void BindLayers_FastSpeedAndRewind_MixesLayersInsteadOfSilence()
    {
        var docA = MakeDocument(400, 48000, 0.25f);
        var docB = MakeDocument(400, 48000, 0.5f);
        var mixer = new LayerMusicMixer();
        mixer.Bind([docA, docB]);
        mixer.SetFader(1, 1f);

        var provider = new PlaybackSampleProvider();
        provider.SetDeviceSampleRate(48000);
        provider.BindLayers(mixer, startFrame: 0, loop: false);

        var expected = 0.75f * PlaybackSampleProvider.ShuttleGainLinear;

        provider.SetPlaybackSpeed(PlaybackSampleProvider.FastSpeed);
        var fast = new float[20 * 2];
        Assert.Equal(fast.Length, provider.Read(fast, 0, fast.Length));
        Assert.Equal(60, provider.CursorFrame);
        Assert.Equal(expected, fast[0], 3);
        Assert.Equal(expected, fast[1], 3);

        provider.SetPlaybackSpeed(-PlaybackSampleProvider.FastSpeed);
        var rewind = new float[10 * 2];
        Assert.Equal(rewind.Length, provider.Read(rewind, 0, rewind.Length));
        Assert.Equal(30, provider.CursorFrame);
        Assert.Equal(expected, rewind[0], 3);
        Assert.Equal(expected, rewind[1], 3);
    }

    [Fact]
    public void BindLayers_FastSpeed_WhenDeviceRateDiffers_MixesLayers()
    {
        var docA = MakeDocument(400, 44100, 0.3f);
        var docB = MakeDocument(400, 44100, 0.2f);
        var mixer = new LayerMusicMixer();
        mixer.Bind([docA, docB]);
        mixer.SetFader(1, 1f);

        var provider = new PlaybackSampleProvider();
        provider.SetDeviceSampleRate(48000);
        provider.BindLayers(mixer, startFrame: 120, loop: false);

        var expected = 0.5f * PlaybackSampleProvider.ShuttleGainLinear;

        provider.SetPlaybackSpeed(PlaybackSampleProvider.FastSpeed);
        var fast = new float[16 * 2];
        Assert.Equal(fast.Length, provider.Read(fast, 0, fast.Length));
        Assert.Equal(expected, fast[0], 3);

        provider.SetPlaybackSpeed(-PlaybackSampleProvider.FastSpeed);
        var rewind = new float[16 * 2];
        Assert.Equal(rewind.Length, provider.Read(rewind, 0, rewind.Length));
        Assert.Equal(expected, rewind[0], 3);
    }

    private static AudioDocument MakeDocument(int frames, int sampleRate, float fill)
    {
        var samples = new float[frames * 2];
        Array.Fill(samples, fill);
        return new AudioDocument(samples, sampleRate, 2, 16, AudioFileKind.Wave, null);
    }

    private static PlaybackSampleProvider MakeProvider(int frames)
    {
        var samples = new float[frames * 2];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = 0.2f;
        }

        var document = new AudioDocument(samples, 48000, 2, 16, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.SetDeviceSampleRate(48000);
        provider.Bind(document, 0, playRange: null, loop: false);
        return provider;
    }
}
