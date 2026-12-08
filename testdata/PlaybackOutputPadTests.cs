using MgaSonicAnvil.Audio;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class PlaybackOutputPadTests
{
    [Fact]
    public void LeadIn_ThenAudio_InSameRead()
    {
        // WaveOut は短読みをバッファ末尾ゼロ埋めするので、リードインと実音を分けると
        // 頭の前に長い無音バッファが挟まる。同じ Read で繋がなければならない。
        const int rate = 48000;
        const int channels = 2;
        const int audioFrames = 100;
        var samples = new float[audioFrames * channels];
        Array.Fill(samples, 1f);
        var document = new AudioDocument(samples, rate, channels, 16, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.SetDeviceSampleRate(rate);
        provider.Bind(document, 0, null, loop: false);
        provider.BeginOutputLeadIn(20);

        var leadFrames = rate * 20 / 1000;
        var buffer = new float[(leadFrames + audioFrames + 8) * channels];
        var written = provider.Read(buffer, 0, buffer.Length);
        Assert.Equal((leadFrames + audioFrames) * channels, written);
        Assert.Equal(audioFrames, provider.CursorFrame);

        for (var i = 0; i < leadFrames * channels; i++)
        {
            Assert.Equal(0f, buffer[i]);
        }

        for (var i = leadFrames * channels; i < written; i++)
        {
            Assert.Equal(1f, buffer[i]);
        }
    }

    [Fact]
    public void Eof_ReturnsSilenceBeforeZero()
    {
        const int rate = 48000;
        const int channels = 2;
        const int audioFrames = 64;
        var samples = new float[audioFrames * channels];
        Array.Fill(samples, 0.5f);
        var document = new AudioDocument(samples, rate, channels, 16, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.SetDeviceSampleRate(rate);
        provider.Bind(document, 0, null, loop: false);

        // 要求を実尺より大きくして、同じ Read 内で Ended を立てる（余りは短読みのまま）。
        var pull = new float[(audioFrames + 8) * channels];
        Assert.Equal(audioFrames * channels, provider.Read(pull, 0, pull.Length));
        Assert.True(provider.Ended);

        var eofFrames = rate * AudioOutputFactory.OutputEofSilenceMilliseconds / 1000;
        var silence = new float[512 * channels];
        var got = 0;
        while (got < eofFrames)
        {
            var n = provider.Read(silence, 0, silence.Length);
            Assert.True(n > 0, "EOF 直後は無音パッドを返すべき");
            Assert.Equal(0, n % channels);
            Assert.All(silence.AsSpan(0, n).ToArray(), sample => Assert.Equal(0f, sample));
            got += n / channels;
        }

        Assert.Equal(0, provider.Read(silence, 0, silence.Length));
    }

    [Fact]
    public void OutputPadConstants_MatchWasapiLatencyBudget()
    {
        Assert.Equal(20, AudioOutputFactory.OutputLeadInMilliseconds);
        Assert.Equal(AudioOutputFactory.WasapiLatencyMs, AudioOutputFactory.OutputEofSilenceMilliseconds);
    }
}
