using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.Audio;

/// <summary>インターリーブ PCM の選んだチャンネルだけを触る。mask 0 は全チャンネル。</summary>
internal static class ChannelSamples
{
    public static bool IsScoped(int mask, int channels) =>
        ChannelSolo.ClampMask(mask, channels) != 0;

    public static void RestoreOthers(float[] before, float[] after, int channels, int mask)
    {
        if (!IsScoped(mask, channels) || before.Length != after.Length)
        {
            return;
        }

        for (var i = 0; i < after.Length; i++)
        {
            if (!ChannelSolo.Contains(mask, i % channels))
            {
                after[i] = before[i];
            }
        }
    }

    public static float Peak(ReadOnlySpan<float> interleaved, int channels, int mask) =>
        Peak(interleaved, channels, mask, bufferStartFrame: 0, range: null);

    public static float Peak(
        ReadOnlySpan<float> interleaved,
        int channels,
        int mask,
        long bufferStartFrame,
        WaveSelection? range)
    {
        channels = Math.Max(1, channels);
        var (start, end) = FrameSpan(interleaved.Length, channels, bufferStartFrame, range);
        var peak = 0f;
        for (var frame = start; frame < end; frame++)
        {
            var index = frame * channels;
            for (var ch = 0; ch < channels; ch++)
            {
                if (ChannelSolo.Contains(mask, ch))
                {
                    peak = Math.Max(peak, Math.Abs(interleaved[index + ch]));
                }
            }
        }

        return peak;
    }

    public static float Rms(
        ReadOnlySpan<float> interleaved,
        int channels,
        int mask,
        long bufferStartFrame,
        WaveSelection? range)
    {
        channels = Math.Max(1, channels);
        var (start, end) = FrameSpan(interleaved.Length, channels, bufferStartFrame, range);
        var sumSq = 0d;
        var count = 0L;
        for (var frame = start; frame < end; frame++)
        {
            var index = frame * channels;
            for (var ch = 0; ch < channels; ch++)
            {
                if (ChannelSolo.Contains(mask, ch))
                {
                    var sample = interleaved[index + ch];
                    sumSq += (double)sample * sample;
                    count++;
                }
            }
        }

        return count <= 0 ? 0f : (float)Math.Sqrt(sumSq / count);
    }

    public static void ApplyGain(
        float[] interleaved,
        int channels,
        int mask,
        float gain,
        IProgress<double>? progress = null) =>
        ApplyGain(interleaved, channels, mask, gain, bufferStartFrame: 0, range: null, progress);

    public static void ApplyGain(
        float[] interleaved,
        int channels,
        int mask,
        float gain,
        long bufferStartFrame,
        WaveSelection? range,
        IProgress<double>? progress = null)
    {
        if (channels < 1)
        {
            progress?.Report(1);
            return;
        }

        var (start, end) = FrameSpan(interleaved.Length, channels, bufferStartFrame, range);
        var span = Math.Max(1, end - start);
        var reportEvery = Math.Max(1, span / 100);
        var nextReport = start + reportEvery;
        progress?.Report(0);
        for (var frame = start; frame < end; frame++)
        {
            var index = frame * channels;
            var count = Math.Min(channels, interleaved.Length - index);
            for (var ch = 0; ch < count; ch++)
            {
                if (ChannelSolo.Contains(mask, ch))
                {
                    interleaved[index + ch] *= gain;
                }
            }

            if (progress is not null && (frame + 1 >= nextReport || frame + 1 >= end))
            {
                progress.Report((frame + 1 - start) / (double)span);
                nextReport = frame + 1 + reportEvery;
            }
        }
    }

    private static (int Start, int End) FrameSpan(
        int sampleCount,
        int channels,
        long bufferStartFrame,
        WaveSelection? range)
    {
        var frames = sampleCount / Math.Max(1, channels);
        if (range is not { } span || span.IsEmpty)
        {
            return (0, frames);
        }

        var start = (int)Math.Clamp(span.StartFrame - bufferStartFrame, 0, frames);
        var end = (int)Math.Clamp(span.EndFrame - bufferStartFrame, start, frames);
        return (start, end);
    }

    public static void Silence(float[] interleaved, int channels, int mask)
    {
        if (!IsScoped(mask, channels))
        {
            Array.Clear(interleaved);
            return;
        }

        for (var i = 0; i < interleaved.Length; i++)
        {
            if (ChannelSolo.Contains(mask, i % channels))
            {
                interleaved[i] = 0;
            }
        }
    }

    public static (float[] Samples, int Channels) ExtractScope(float[] interleaved, int channels, int mask)
    {
        channels = Math.Max(1, channels);
        var frames = interleaved.Length / channels;
        mask = ChannelSolo.ClampMask(mask, channels);
        if (mask == 0)
        {
            return ((float[])interleaved.Clone(), channels);
        }

        var destChannels = ChannelSolo.Count(mask);
        var dest = new float[frames * destChannels];
        for (var frame = 0; frame < frames; frame++)
        {
            var di = 0;
            var src = frame * channels;
            var dst = frame * destChannels;
            for (var ch = 0; ch < channels; ch++)
            {
                if (ChannelSolo.Contains(mask, ch))
                {
                    dest[dst + di] = interleaved[src + ch];
                    di++;
                }
            }
        }

        return (dest, destChannels);
    }

    public static void WriteFitted(
        float[] dest,
        int destChannels,
        int mask,
        float[] source,
        int sourceChannels)
    {
        destChannels = Math.Max(1, destChannels);
        sourceChannels = Math.Max(1, sourceChannels);
        mask = ChannelSolo.ClampMask(mask, destChannels);
        if (mask == 0)
        {
            return;
        }

        var destFrames = dest.Length / destChannels;
        var sourceFrames = source.Length / sourceChannels;
        var frames = Math.Min(destFrames, sourceFrames);
        var destList = List(mask, destChannels);
        for (var i = 0; i < frames; i++)
        {
            var src = i * sourceChannels;
            var dst = i * destChannels;
            for (var d = 0; d < destList.Length; d++)
            {
                var s = d < sourceChannels ? d : 0;
                dest[dst + destList[d]] = source[src + s];
            }
        }

        for (var i = frames; i < destFrames; i++)
        {
            var dst = i * destChannels;
            for (var d = 0; d < destList.Length; d++)
            {
                dest[dst + destList[d]] = 0;
            }
        }
    }

    public static int[] List(int mask, int channels)
    {
        channels = Math.Max(1, channels);
        mask = ChannelSolo.ClampMask(mask, channels);
        if (mask == 0)
        {
            var all = new int[channels];
            for (var i = 0; i < channels; i++)
            {
                all[i] = i;
            }

            return all;
        }

        var list = new int[ChannelSolo.Count(mask)];
        var n = 0;
        for (var i = 0; i < channels; i++)
        {
            if (ChannelSolo.Contains(mask, i))
            {
                list[n++] = i;
            }
        }

        return list;
    }
}
