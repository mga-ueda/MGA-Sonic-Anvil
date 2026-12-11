using MgaSonicAnvil.Audio;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class LevelMeterEngineTests
{
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0.5, -6.020599913279624)]
    [InlineData(0, -160)]
    public void ToDb_MatchesTwentyLog10Floor(double linear, double expected)
    {
        Assert.Equal(expected, LevelMeterEngine.ToDb(linear), 9);
    }

    [Fact]
    public void DbToNorm_IsEvenAboveKneeThenCompresses()
    {
        Assert.Equal(0, LevelMeterEngine.DbToNorm(-60), 9);
        Assert.Equal(LevelMeterEngine.KneeNorm, LevelMeterEngine.DbToNorm(-20), 9);
        Assert.Equal(1, LevelMeterEngine.DbToNorm(0), 9);

        var topStep = LevelMeterEngine.DbToNorm(0) - LevelMeterEngine.DbToNorm(-5);
        Assert.Equal(topStep, LevelMeterEngine.DbToNorm(-5) - LevelMeterEngine.DbToNorm(-10), 9);
        Assert.Equal(topStep, LevelMeterEngine.DbToNorm(-15) - LevelMeterEngine.DbToNorm(-20), 9);

        var justBelow = LevelMeterEngine.DbToNorm(-20) - LevelMeterEngine.DbToNorm(-25);
        var midQuiet = LevelMeterEngine.DbToNorm(-35) - LevelMeterEngine.DbToNorm(-40);
        var deep = LevelMeterEngine.DbToNorm(-50) - LevelMeterEngine.DbToNorm(-55);
        Assert.True(justBelow < topStep);
        Assert.True(midQuiet < justBelow);
        Assert.True(deep < midQuiet);
    }

    [Fact]
    public void FormatReadout_FloorsAtMinus60()
    {
        Assert.Equal("-60.0", LevelMeterEngine.FormatReadout(-80));
        Assert.Equal("-60.0", LevelMeterEngine.FormatReadout(-60));
        Assert.Equal("-50.0", LevelMeterEngine.FormatReadout(-50));
        Assert.Equal("0.0", LevelMeterEngine.FormatReadout(0));
        Assert.Equal("-6.0", LevelMeterEngine.FormatReadout(-6.02));
        Assert.Equal("+0.1", LevelMeterEngine.FormatReadout(0.12));
        Assert.Equal("+1.2", LevelMeterEngine.FormatReadout(1.16));
        Assert.Equal("+0.0", LevelMeterEngine.FormatReadout(0.04));
    }

    [Fact]
    public void Update_DcWindow_RmsIsAcCoupledSilence()
    {
        var left = new float[LevelMeterEngine.WindowFrames];
        var right = new float[LevelMeterEngine.WindowFrames];
        Array.Fill(left, 0.5f);
        Array.Fill(right, 0.25f);

        var engine = new LevelMeterEngine();
        var snap = engine.Update(left, right, nowSeconds: 1);

        Assert.Equal(LevelMeterEngine.ToDb(0.5), snap.Left.InstPeakDb, 6);
        Assert.Equal(LevelMeterEngine.ToDb(0.25), snap.Right.InstPeakDb, 6);
        Assert.True(snap.Left.InstRmsDb < -80);
        Assert.True(snap.Right.InstRmsDb < -80);
    }

    [Fact]
    public void Update_SineWindow_RmsMatchesPeak()
    {
        var left = new float[LevelMeterEngine.WindowFrames];
        var right = new float[LevelMeterEngine.WindowFrames];
        for (var i = 0; i < left.Length; i++)
        {
            var s = 0.1f * MathF.Sin(2f * MathF.PI * 1000f * i / 48000f);
            left[i] = s;
            right[i] = s;
        }

        var engine = new LevelMeterEngine();
        var snap = engine.Update(left, right, nowSeconds: 1);
        Assert.InRange(snap.Left.InstPeakDb, -20.05, -19.9);
        Assert.InRange(Math.Abs(snap.Left.InstRmsDb - snap.Left.InstPeakDb), 0, 0.2);
    }

    [Fact]
    public void Update_DoesNotLightClipAtExactlyFullScale()
    {
        var left = new float[LevelMeterEngine.WindowFrames];
        left[0] = LevelMeterEngine.ClipLinear;
        var right = new float[LevelMeterEngine.WindowFrames];

        var engine = new LevelMeterEngine();
        var snap = engine.Update(left, right, nowSeconds: 0.5);

        Assert.False(LevelMeterEngine.IsClipPeak(LevelMeterEngine.ClipLinear));
        Assert.False(snap.ClipLeft);
        Assert.False(snap.ClipRight);
        Assert.Equal(0, snap.Left.InstPeakDb, 6);
        Assert.Equal("0.0", LevelMeterEngine.FormatReadout(snap.Left.PeakHeldDb));
    }

    [Fact]
    public void Update_LightsClipWhenPeakExceedsFullScale()
    {
        var left = new float[LevelMeterEngine.WindowFrames];
        left[0] = 1.1220185f;
        var right = new float[LevelMeterEngine.WindowFrames];

        var engine = new LevelMeterEngine();
        var snap = engine.Update(left, right, nowSeconds: 0.5);

        Assert.True(snap.ClipLeft);
        Assert.False(snap.ClipRight);
        Assert.True(snap.Left.InstPeakDb > 0);
        Assert.StartsWith("+", LevelMeterEngine.FormatReadout(snap.Left.PeakHeldDb));
    }

    [Fact]
    public void Update_DoesNotRetriggerClipWithoutNewSamples()
    {
        var engine = new LevelMeterEngine();
        var snap = engine.Update([1.2f, 0f], [0.1f, 0f], nowSeconds: 1, hasSamples: true);
        Assert.True(snap.ClipLeft);

        snap = engine.Update([1.2f, 0f], [0.1f, 0f], nowSeconds: 1 + LevelMeterEngine.ClipHoldSec + 0.1, hasSamples: false);
        Assert.False(snap.ClipLeft);
    }

    [Fact]
    public void Update_ClipHoldExpiresAfterTwoSecondsOfQuiet()
    {
        var engine = new LevelMeterEngine();
        var snap = engine.Update([1.2f, 0f], [0.1f, 0f], nowSeconds: 1, hasSamples: true);
        Assert.True(snap.ClipLeft);

        snap = engine.Update([0.1f, 0f], [0.05f, 0f], nowSeconds: 2.9, hasSamples: true);
        Assert.True(snap.ClipLeft);

        snap = engine.Update([0.1f, 0f], [0.05f, 0f], nowSeconds: 3.1, hasSamples: true);
        Assert.False(snap.ClipLeft);
    }

    [Fact]
    public void PlaybackProvider_CopyMeterWindow_MirrorsStereoTap()
    {
        var samples = new float[LevelMeterEngine.WindowFrames * 2];
        for (var i = 0; i < LevelMeterEngine.WindowFrames; i++)
        {
            samples[i * 2] = 0.4f;
            samples[i * 2 + 1] = -0.2f;
        }

        var document = new AudioDocument(samples, 48000, 2, 24, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.Bind(document, 0, null, loop: false);
        var buffer = new float[samples.Length];
        Assert.Equal(samples.Length, provider.Read(buffer, 0, buffer.Length));

        var left = new float[LevelMeterEngine.WindowFrames];
        var right = new float[LevelMeterEngine.WindowFrames];
        provider.CopyMeterWindow(left, right);
        Assert.All(left, sample => Assert.Equal(0.4f, sample, 5));
        Assert.All(right, sample => Assert.Equal(-0.2f, sample, 5));
    }

    [Fact]
    public void PlaybackProvider_TakeMeterInterval_AggregatesThenResets()
    {
        var samples = new float[] { 0.5f, -0.25f, 0.25f, 0.5f };
        var document = new AudioDocument(samples, 48000, 2, 24, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.Bind(document, 0, null, loop: false);
        var buffer = new float[samples.Length];
        Assert.Equal(samples.Length, provider.Read(buffer, 0, buffer.Length));

        Assert.True(provider.TakeMeterInterval(out var peakL, out var rmsL, out var peakR, out var rmsR));
        Assert.Equal(0.5f, peakL, 5);
        Assert.Equal(0.5f, peakR, 5);
        Assert.Equal(LevelMeterEngine.SineReferencedAcRms(0.5 + 0.25, 0.25 + 0.0625, 2), rmsL, 5);
        Assert.Equal(LevelMeterEngine.SineReferencedAcRms(-0.25 + 0.5, 0.0625 + 0.25, 2), rmsR, 5);
        Assert.False(provider.TakeMeterInterval(out _, out _, out _, out _));
    }

    [Fact]
    public void PlaybackProvider_MetersFollowVstInsertGain()
    {
        var frames = 4;
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            samples[i * 2] = 0.5f;
            samples[i * 2 + 1] = 0.25f;
        }

        var document = new AudioDocument(samples, 48000, 2, 24, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.ConfigureOutput(2, null);
        provider.Bind(document, 0, null, loop: false);

        var factory = new MeterGainFactory(2f);
        using var engine = new VstInsertEngine(factory);
        var owner = new object();
        var chain = new VstInsertChain();
        chain.Slots[0].PluginPath = @"C:\Gain.vst3";
        chain.Slots[0].DisplayName = "Gain";
        chain.Slots[0].ClassId = "gain";
        engine.Apply(owner, chain, playerBypass: false);
        provider.SetVstInsertEngine(engine);

        var buffer = new float[samples.Length];
        Assert.Equal(samples.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.Equal(1f, buffer[0], 5);
        Assert.Equal(0.5f, buffer[1], 5);

        Assert.True(provider.TakeMeterInterval(out var peakL, out _, out var peakR, out _));
        Assert.Equal(1f, peakL, 5);
        Assert.Equal(0.5f, peakR, 5);

        var dest = new float[frames];
        Assert.Equal(frames, provider.CopyRecentOutputSamples(dest));
        Assert.All(dest, sample => Assert.Equal(0.75f, sample, 5));
    }

    [Fact]
    public void PlaybackProvider_CopyRecentOutputSamples_IsMonoMixTail()
    {
        var frames = 8;
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            samples[i * 2] = 0.4f;
            samples[i * 2 + 1] = -0.2f;
        }

        var document = new AudioDocument(samples, 48000, 2, 24, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.Bind(document, 0, null, loop: false);
        var buffer = new float[samples.Length];
        Assert.Equal(samples.Length, provider.Read(buffer, 0, buffer.Length));

        var dest = new float[16];
        Assert.Equal(frames, provider.CopyRecentOutputSamples(dest));
        for (var i = 0; i < dest.Length - frames; i++)
        {
            Assert.Equal(0f, dest[i]);
        }

        for (var i = dest.Length - frames; i < dest.Length; i++)
        {
            Assert.Equal(0.1f, dest[i], 5);
        }
    }

    [Fact]
    public void PlaybackProvider_MonitorMono_SumsLeftAndRightOnOutput()
    {
        var frames = 4;
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            samples[i * 2] = 0.5f;
            samples[i * 2 + 1] = -0.1f;
        }

        var document = new AudioDocument(samples, 48000, 2, 24, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.ConfigureOutput(2, null);
        provider.Bind(document, 0, null, loop: false);
        provider.SetMonitorMono(true);
        var buffer = new float[samples.Length];
        Assert.Equal(samples.Length, provider.Read(buffer, 0, buffer.Length));
        for (var i = 0; i < frames; i++)
        {
            Assert.Equal(0.2f, buffer[i * 2], 5);
            Assert.Equal(0.2f, buffer[i * 2 + 1], 5);
        }
    }

    [Fact]
    public void PlaybackProvider_MonitorMono_IgnoredWhenSourceHasMoreThanTwoChannels()
    {
        var samples = new float[6];
        samples[0] = 0.5f;
        samples[1] = -0.1f;
        var document = new AudioDocument(samples, 48000, 6, 24, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        // 出力／スピーカーがステレオでも、ソースが多chなら MONO 不可。
        provider.ConfigureOutput(
            deviceChannels: 2,
            map: null,
            fileChannelMap: [0, 1],
            speakerChannels: 2,
            speakerLabels: ["L", "R"]);
        provider.Bind(document, 0, null, loop: false);
        provider.SetMonitorMono(true);
        Assert.False(provider.MonitorMono);
        Assert.False(PlaybackSampleProvider.CanMonitorMono(6));
        Assert.True(PlaybackSampleProvider.CanMonitorMono(2));
        Assert.True(PlaybackSampleProvider.CanMonitorMono(1));
    }

    [Fact]
    public void PlaybackProvider_MonitorMono_ClearedWhenReboundToMultiChannel()
    {
        var stereo = new float[] { 0.5f, -0.1f };
        var stereoDoc = new AudioDocument(stereo, 48000, 2, 24, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.ConfigureOutput(2, null);
        provider.Bind(stereoDoc, 0, null, loop: false);
        provider.SetMonitorMono(true);
        Assert.True(provider.MonitorMono);

        var surround = new float[6];
        var surroundDoc = new AudioDocument(surround, 48000, 6, 24, AudioFileKind.Wave, null);
        provider.Bind(surroundDoc, 0, null, loop: false);
        Assert.False(provider.MonitorMono);
    }

    [Fact]
    public void PlaybackProvider_MonitorDim_AttenuatesOutputByDefaultDb()
    {
        var frames = 4;
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            samples[i * 2] = 0.5f;
            samples[i * 2 + 1] = 0.5f;
        }

        var document = new AudioDocument(samples, 48000, 2, 24, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.ConfigureOutput(2, null);
        provider.Bind(document, 0, null, loop: false);
        Assert.Equal(PlaybackSampleProvider.DefaultMonitorDimDb, provider.MonitorDimDbAmount);
        provider.SetMonitorDim(true);
        var buffer = new float[samples.Length];
        Assert.Equal(samples.Length, provider.Read(buffer, 0, buffer.Length));
        var expected = 0.5f * PlaybackSampleProvider.DefaultMonitorDimLinear;
        for (var i = 0; i < frames; i++)
        {
            Assert.Equal(expected, buffer[i * 2], 5);
            Assert.Equal(expected, buffer[i * 2 + 1], 5);
        }
    }

    [Fact]
    public void PlaybackProvider_MonitorDim_UsesConfiguredDb()
    {
        var frames = 4;
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            samples[i * 2] = 0.5f;
            samples[i * 2 + 1] = 0.5f;
        }

        var document = new AudioDocument(samples, 48000, 2, 24, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.ConfigureOutput(2, null);
        provider.Bind(document, 0, null, loop: false);
        provider.SetMonitorDimDb(-20);
        provider.SetMonitorDim(true);
        var buffer = new float[samples.Length];
        Assert.Equal(samples.Length, provider.Read(buffer, 0, buffer.Length));
        var expected = 0.5f * (float)Math.Pow(10, -20 / 20.0);
        for (var i = 0; i < frames; i++)
        {
            Assert.Equal(expected, buffer[i * 2], 5);
            Assert.Equal(expected, buffer[i * 2 + 1], 5);
        }
    }

    [Fact]
    public void PlaybackProvider_MonitorLowCut_DefaultsToOneHundredTwentyHzShelf()
    {
        var provider = new PlaybackSampleProvider();
        Assert.Equal(PlaybackSampleProvider.DefaultMonitorLowCutHz, provider.MonitorLowCutCutoffHz);
        Assert.Equal(120, PlaybackSampleProvider.DefaultMonitorLowCutHz);
        Assert.Equal(-20, PlaybackSampleProvider.FixedMonitorLowCutGainDb);
        Assert.Equal(20, PlaybackSampleProvider.MinMonitorLowCutHz);
        Assert.Equal(500, PlaybackSampleProvider.MaxMonitorLowCutHz);
        Assert.Equal(-10, PlaybackSampleProvider.DefaultMonitorDimDb);
    }

    [Fact]
    public void PlaybackProvider_MonitorLowCut_ShelvesNearDcToMinusTwentyDb()
    {
        // シェルフなので DC は消えず、約 −20 dB（0.5 → 0.05）へ落ち着く。
        var frames = 48000;
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            samples[i * 2] = 0.5f;
            samples[i * 2 + 1] = 0.5f;
        }

        var document = new AudioDocument(samples, 48000, 2, 24, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.ConfigureOutput(2, null);
        provider.Bind(document, 0, null, loop: false);
        provider.SetMonitorLowCut(true);
        var buffer = new float[samples.Length];
        Assert.Equal(samples.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.InRange(buffer[^2], 0.04f, 0.06f);
        Assert.InRange(buffer[^1], 0.04f, 0.06f);
    }

    [Fact]
    public void PlaybackProvider_MonitorLowCut_LowShelfMinusTwentyDb()
    {
        // 低域は約 −20 dB に頭打ち、通過帯（1 kHz）はほぼ 0 dB。
        const int sampleRate = 48000;
        const int frames = sampleRate * 2;
        var lowDb = MeasureMonitorLowCutToneDb(sampleRate, frames, toneHz: 30);
        var passbandDb = MeasureMonitorLowCutToneDb(sampleRate, frames, toneHz: 1000);
        Assert.InRange(passbandDb, -1.5, 1.0);
        Assert.InRange(lowDb, -22.0, -18.0);
        Assert.True(double.IsFinite(lowDb) && double.IsFinite(passbandDb));
    }

    private static double MeasureMonitorLowCutToneDb(int sampleRate, int frames, double toneHz)
    {
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var s = (float)(0.5 * Math.Sin(2.0 * Math.PI * toneHz * i / sampleRate));
            samples[i * 2] = s;
            samples[i * 2 + 1] = s;
        }

        var document = new AudioDocument(samples, sampleRate, 2, 24, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.ConfigureOutput(2, null);
        provider.Bind(document, 0, null, loop: false);
        provider.SetMonitorLowCut(true);
        var buffer = new float[samples.Length];
        Assert.Equal(samples.Length, provider.Read(buffer, 0, buffer.Length));

        // 先頭の過渡を捨て、末尾 0.5 秒の RMS。
        var start = Math.Max(0, frames - sampleRate / 2);
        double sumSq = 0;
        var n = 0;
        for (var i = start; i < frames; i++)
        {
            var v = buffer[i * 2];
            sumSq += v * v;
            n++;
        }

        var rms = Math.Sqrt(sumSq / Math.Max(1, n));
        var inputRms = 0.5 / Math.Sqrt(2.0);
        return 20.0 * Math.Log10(Math.Max(1e-12, rms / inputRms));
    }

    [Fact]
    public void Update_RmsHoldLineRisesSlowerThanHeldValue()
    {
        var engine = new LevelMeterEngine();
        var first = engine.Update([0.5f, 0.5f], [0.4f, 0.4f], nowSeconds: 1, hasSamples: true);
        var held = first.Left.RmsHeldDb;
        Assert.Equal(LevelMeterEngine.ToDb(0.4), held, 4);
        Assert.True(first.Left.RmsHoldLineDb < held - 20);

        var now = 1 + (1d / 60d);
        LevelMeterSnapshot snap = first;
        for (var i = 0; i < 12; i++)
        {
            snap = engine.Update([0.5f, 0.5f], [0.4f, 0.4f], now, hasSamples: true);
            now += 1d / 60d;
        }

        Assert.True(snap.Left.RmsHoldLineDb < held - 5);
        Assert.True(snap.Left.RmsHoldLineDb > LevelMeterEngine.DbMin + 1);
    }

    [Fact]
    public void Update_RmsHoldLineFallsSlowerThanHeldValue()
    {
        var engine = new LevelMeterEngine();
        var now = 1d;
        LevelMeterSnapshot snap = engine.Snapshot;
        for (var i = 0; i < 70; i++)
        {
            snap = engine.Update([0.5f, 0.5f], [0.4f, 0.4f], now, hasSamples: true);
            now += 0.12;
        }

        var held = snap.Left.RmsHeldDb;
        Assert.Equal(LevelMeterEngine.ToDb(0.4), held, 4);
        Assert.True(snap.Left.RmsHoldLineDb > held - 1);
        Assert.True(snap.Left.RmsHoldLineDb <= held);

        now += 1.05;
        for (var i = 0; i < 24; i++)
        {
            snap = engine.Update([0.02f, 0.02f], [0.01f, 0.01f], now, hasSamples: true);
            now += 1d / 60d;
        }

        Assert.True(snap.Left.ShowRmsHold);
        Assert.True(snap.Left.RmsHoldLineDb > snap.Left.RmsHeldDb + 0.4);
        Assert.True(snap.Left.RmsHoldLineDb < held);
        Assert.True(snap.Left.RmsHoldPct > snap.Left.RmsPct + 1);
    }

    [Fact]
    public void Update_SurroundHidesRmsAndKeepsAllPeaks()
    {
        var peaks = new float[] { 0.5f, 0.25f, 1.1220185f, 0.1f, 0.2f, 0.3f };
        var rms = new float[] { 0.2f, 0.1f, 0.4f, 0.05f, 0.1f, 0.15f };
        var engine = new LevelMeterEngine();
        var snap = engine.Update(peaks, rms, nowSeconds: 1, hasSamples: true);

        Assert.False(snap.ShowRms);
        Assert.Equal(6, snap.Channels.Length);
        Assert.Equal(LevelMeterEngine.ToDb(1.1220185f), snap.Channels[2].InstPeakDb, 5);
        Assert.True(snap.Clips[2]);
        Assert.False(snap.Clips[0]);
        Assert.Equal(snap.Channels[2].PeakHeldDb, snap.LoudestPeakHeldDb, 6);
        Assert.Equal(
            snap.Channels.Max(channel => channel.RmsHeldDb),
            snap.LoudestRmsHeldDb,
            6);
    }

    [Fact]
    public void PlaybackProvider_DirectRoute_MetersAllSourceChannels()
    {
        var frames = 8;
        var samples = new float[frames * 6];
        for (var i = 0; i < frames; i++)
        {
            samples[i * 6 + 2] = 0.8f;
        }

        var document = new AudioDocument(samples, 48000, 6, 16, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.ConfigureOutput(8, null);
        provider.Bind(document, 0, null, loop: false);
        var buffer = new float[frames * 8];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));

        var dest = new float[frames];
        Assert.Equal(frames, provider.CopyRecentOutputSamples(dest));
        var expected = ChannelMix.Mid([0f, 0f, 0.8f, 0f, 0f, 0f]);
        Assert.All(dest, sample => Assert.Equal(expected, sample, 5));

        var peaks = new float[ChannelLayout.MaxChannels];
        var rms = new float[ChannelLayout.MaxChannels];
        Assert.True(provider.TakeMeterInterval(peaks, rms, out var channels));
        Assert.Equal(6, channels);
        Assert.Equal(0f, peaks[0], 5);
        Assert.Equal(0f, peaks[1], 5);
        Assert.Equal(0.8f, peaks[2], 5);

        var planar = new float[LevelMeterEngine.WindowFrames * ChannelLayout.MaxChannels];
        provider.CopyMeterPlanar(planar);
        var last = (LevelMeterEngine.WindowFrames - 1) * ChannelLayout.MaxChannels;
        Assert.Equal(0f, planar[last], 5);
        Assert.Equal(0.8f, planar[last + 2], 5);
    }

    [Fact]
    public void PlaybackProvider_SpectrumTap_IncludesLastSurroundChannel()
    {
        var frames = 8;
        var samples = new float[frames * 6];
        for (var i = 0; i < frames; i++)
        {
            samples[i * 6 + 5] = 0.7f;
        }

        var document = new AudioDocument(samples, 48000, 6, 16, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.ConfigureOutput(8, null);
        provider.Bind(document, 0, null, loop: false);
        var buffer = new float[frames * 8];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));

        var dest = new float[frames];
        Assert.Equal(frames, provider.CopyRecentOutputSamples(dest));
        var expected = ChannelMix.Mid([0f, 0f, 0f, 0f, 0f, 0.7f]);
        Assert.All(dest, sample => Assert.Equal(expected, sample, 5));
        Assert.True(Math.Abs(expected) > 0.1f);
    }

    private sealed class MeterGainFactory(float gain) : IVstSlotProcessorFactory
    {
        public IVstSlotProcessor? TryCreate(VstInsertSlot slot, double sampleRate, int maxBlockSize, int channels) =>
            new MeterGainProcessor(slot.PluginPath!, gain);
    }

    private sealed class MeterGainProcessor : IVstSlotProcessor
    {
        private readonly float _gain;

        public MeterGainProcessor(string path, float gain)
        {
            PluginPath = path;
            _gain = gain;
        }

        public string PluginPath { get; }

        public string? ClassId => "gain";

        public string DisplayName => PluginPath;

        public bool Faulted => false;

        public void Reconfigure(double sampleRate, int maxBlockSize, int channels)
        {
        }

        public void ApplyState(byte[]? stateBlob)
        {
        }

        public byte[]? CaptureState() => null;

        public bool Process(float[] buffer, int offset, int sampleCount, int channels)
        {
            for (var i = 0; i < sampleCount; i++)
            {
                buffer[offset + i] *= _gain;
            }

            return true;
        }

        public void ResetProcessing()
        {
        }

        public Vst3EditorSession? TryOpenEditor() => null;

        public void ResetEditor()
        {
        }

        public void Dispose()
        {
        }
    }
}
