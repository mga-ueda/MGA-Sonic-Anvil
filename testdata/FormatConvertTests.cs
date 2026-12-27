using System.IO;
using System.Text;
using System.Text.Json;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Editing;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class FormatConvertTests
{
    [Fact]
    public void Resample_ScalesLengthAndKeepsDuration()
    {
        var source = MakeSine(frames: 480, sampleRate: 48000);
        var dest = FormatConvert.Resample(source, channels: 2, sourceRate: 48000, destRate: 44100);
        Assert.Equal(2 * (int)Math.Round(480 * 44100 / 48000d), dest.Length);
    }

    [Fact]
    public void Resample_ReportsProgressFromZeroToOne()
    {
        var reports = new List<double>();
        var source = MakeSine(frames: 480, sampleRate: 48000);
        FormatConvert.Resample(
            source,
            channels: 2,
            sourceRate: 48000,
            destRate: 44100,
            new CollectProgress(reports));
        Assert.Contains(0d, reports);
        Assert.Contains(1d, reports);
        Assert.True(reports[0] <= reports[^1]);
    }

    [Fact]
    public void Resample_DownsampleRemovesContentAboveNewNyquist()
    {
        var source = MakeSine(frames: 48000, sampleRate: 48000, frequency: 6000);
        var dest = FormatConvert.Resample(source, channels: 2, sourceRate: 48000, destRate: 8000);
        Assert.True(Rms(dest) < Rms(source) * 0.08);
    }

    [Fact]
    public void Resample_KeepsContentBelowNewNyquist()
    {
        var source = MakeSine(frames: 48000, sampleRate: 48000, frequency: 1000);
        var dest = FormatConvert.Resample(source, channels: 2, sourceRate: 48000, destRate: 8000);
        Assert.True(Rms(dest) > Rms(source) * 0.7);
    }

    [Fact]
    public void Resample_PassbandStaysWithinOneDecibel()
    {
        var source = MakeSine(frames: 48000, sampleRate: 96000, frequency: 1000);
        var dest = FormatConvert.Resample(source, channels: 2, sourceRate: 96000, destRate: 44100);
        var ratio = MidRms(dest) / MidRms(source);
        Assert.InRange(ratio, 0.89, 1.12);
    }

    [Fact]
    public void Resample_StopbandAttenuatesByAtLeastEightyDb()
    {
        var source = MakeSine(frames: 48000, sampleRate: 96000, frequency: 30000);
        var dest = FormatConvert.Resample(source, channels: 2, sourceRate: 96000, destRate: 44100);
        var ratio = MidRms(dest) / MidRms(source);
        Assert.True(ratio < 1e-4, $"阻止域の残留比 {ratio:E3} が -80 dB を超えている");
    }

    [Fact]
    public void MapPreviewPlayheadToHost_SameRate_AddsAnchorDelta()
    {
        // ビット深度試聴など、レート据え置きで切り出し先頭がずれている場合。
        var host = FormatConvert.MapPreviewPlayheadToHost(
            previewCursorFrame: 150,
            previewAnchorFrame: 50,
            previewSampleRate: 48000,
            hostAnchorFrame: 10_000,
            hostSampleRate: 48000,
            hostFrameCount: 100_000);
        Assert.Equal(10_100, host);
    }

    [Fact]
    public void MapPreviewPlayheadToHost_RateConvert_KeepsWallClock()
    {
        // 48 kHz 本体・8 kHz プレビュー。0.5 秒進むと本体は 24000 フレーム。
        var host = FormatConvert.MapPreviewPlayheadToHost(
            previewCursorFrame: 100 + 4000,
            previewAnchorFrame: 100,
            previewSampleRate: 8000,
            hostAnchorFrame: 48_000,
            hostSampleRate: 48000,
            hostFrameCount: 480_000);
        Assert.Equal(48_000 + 24_000, host);
    }

    [Fact]
    public void MapPreviewPlayheadToHost_ClampsToHostLength()
    {
        var host = FormatConvert.MapPreviewPlayheadToHost(
            previewCursorFrame: 50_000,
            previewAnchorFrame: 0,
            previewSampleRate: 48000,
            hostAnchorFrame: 90_000,
            hostSampleRate: 48000,
            hostFrameCount: 100_000);
        Assert.Equal(100_000, host);
    }

    [Fact]
    public void ConvertSampleRate_RemapsMarkersAndMarksDirty()
    {
        var document = MakeDocument(frames: 480, sampleRate: 48000);
        document.TryAddMarker(240);
        document.SetSampleLoop(new WaveSelection(120, 360), markDirty: false);
        document.SetRegion(new WaveSelection(80, 200), markDirty: false);
        document.MarkSaved("a.wav", AudioFileKind.Wave);

        var command = ProcessEdits.ConvertSampleRate(document, 24000);
        Assert.NotNull(command);
        var history = new EditHistory();
        history.Do(document, command);

        Assert.Equal(24000, document.SampleRate);
        Assert.Equal(240, document.FrameCount);
        Assert.Equal(120, document.Markers[0].Frame);
        Assert.Equal(new WaveSelection(60, 180), document.SampleLoop);
        Assert.Equal(new WaveSelection(40, 100), document.Region);
        Assert.True(document.IsDirty);
        Assert.True(document.SampleRateEdited);
        Assert.True(document.FormatEdited);
        Assert.False(document.BitDepthEdited);
        Assert.False(document.ChannelsEdited);
        Assert.Equal(
            AudioDocument.EstimateFileBytes(document.CommittedFileBytes, 480, 2, 16, 240, 2, 16),
            document.EstimatedFileBytes);

        Assert.True(history.Undo(document));
        Assert.Equal(48000, document.SampleRate);
        Assert.False(document.SampleRateEdited);
        Assert.Equal(480, document.FrameCount);
        Assert.Equal(240, document.Markers[0].Frame);
    }

    [Fact]
    public void SaveWave_KeepsConvertedEightKhzInFmtChunk()
    {
        var document = MakeDocument(frames: 480, sampleRate: 48000);
        new EditHistory().Do(document, ProcessEdits.ConvertSampleRate(document, 8000)!);
        Assert.Equal(8000, document.SampleRate);

        var path = Path.Combine(Path.GetTempPath(), $"sonic-anvil-8k-{Guid.NewGuid():N}.wav");
        try
        {
            AudioCodec.SaveWave(document, path);
            var fmt = ReadFmt(path);
            Assert.Equal(16, fmt.ChunkSize);
            Assert.Equal(1, fmt.FormatTag);
            Assert.Equal(2, fmt.Channels);
            Assert.Equal(8000, fmt.SampleRate);
            Assert.Equal(16, fmt.BitsPerSample);
            Assert.Equal(4, fmt.BlockAlign);
            Assert.Equal(32000, fmt.ByteRate);

            var loaded = AudioCodec.Load(path);
            Assert.Equal(8000, loaded.SampleRate);
            Assert.Equal(document.FrameCount, loaded.FrameCount);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void ConvertSampleRate_TwentyFourBitToEightKhzShrinksFrames()
    {
        var document = MakeDocument(frames: 4800, sampleRate: 48000, bits: 24);
        new EditHistory().Do(document, ProcessEdits.ConvertSampleRate(document, 8000)!);
        Assert.Equal(8000, document.SampleRate);
        Assert.Equal(24, document.BitsPerSample);
        Assert.Equal(800, document.FrameCount);

        var path = Path.Combine(Path.GetTempPath(), $"sonic-anvil-8k24-{Guid.NewGuid():N}.wav");
        try
        {
            AudioCodec.SaveWave(document, path);
            var fmt = ReadFmt(path);
            Assert.Equal(40, fmt.ChunkSize);
            Assert.Equal(0xFFFE, fmt.FormatTag);
            Assert.Equal(8000, fmt.SampleRate);
            Assert.Equal(24, fmt.BitsPerSample);
            Assert.Equal(6, fmt.BlockAlign);
            Assert.Equal(48000, fmt.ByteRate);

            var loaded = AudioCodec.Load(path);
            Assert.Equal(8000, loaded.SampleRate);
            Assert.Equal(24, loaded.BitsPerSample);
            Assert.Equal(800, loaded.FrameCount);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void SaveWave_DeletesStaleSoundForgePeakCache()
    {
        var document = MakeDocument(frames: 80, sampleRate: 8000);
        var path = Path.Combine(Path.GetTempPath(), $"sonic-anvil-8k-sfk-{Guid.NewGuid():N}.wav");
        var sfk = Path.ChangeExtension(path, ".sfk");
        try
        {
            File.WriteAllText(sfk, "stale");
            AudioCodec.SaveWave(document, path);
            Assert.False(File.Exists(sfk));
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            if (File.Exists(sfk))
            {
                File.Delete(sfk);
            }
        }
    }

    [Fact]
    public void SaveWave_EightKhzLoopWritesNanosecondPeriod()
    {
        var document = MakeDocument(frames: 80, sampleRate: 8000);
        document.SetSampleLoop(new WaveSelection(8, 40), markDirty: false);
        var path = Path.Combine(Path.GetTempPath(), $"sonic-anvil-8k-loop-{Guid.NewGuid():N}.wav");
        try
        {
            AudioCodec.SaveWave(document, path);
            var fmt = ReadFmt(path);
            Assert.Equal(16, fmt.ChunkSize);
            Assert.Equal(8000, fmt.SampleRate);
            Assert.Equal(125000u, ReadSmplPeriod(path));

            var loaded = AudioCodec.Load(path);
            Assert.Equal(8000, loaded.SampleRate);
            Assert.Equal(new WaveSelection(8, 40), loaded.SampleLoop);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void ConvertSampleRate_SecondConvertUsesOriginalRate()
    {
        var source = MakeSine(frames: 4800, sampleRate: 48000, frequency: 400);
        var document = new AudioDocument((float[])source.Clone(), 48000, 2, 16, AudioFileKind.Wave, null);
        var history = new EditHistory();
        history.Do(document, ProcessEdits.ConvertSampleRate(document, 24000)!);
        history.Do(document, ProcessEdits.ConvertSampleRate(document, 12000)!);

        var direct = FormatConvert.Resample(source, 2, 48000, 12000);
        Assert.Equal(direct.Length, document.Interleaved.Length);
        var err = 0d;
        for (var i = 0; i < direct.Length; i++)
        {
            var d = document.Interleaved[i] - direct[i];
            err += d * d;
        }

        Assert.True(Math.Sqrt(err / direct.Length) < 1e-6);
    }

    [Fact]
    public void ConvertSampleRate_AfterUndoneEditStillUsesOriginal()
    {
        // S 8000 → フェード（内容編集）→ Undo → S 48000。
        // Undo でドキュメントは変換直後に戻るので、S はオリジナル 48k から再変換されること。
        var source = MakeSine(frames: 4800, sampleRate: 48000, frequency: 400);
        var document = new AudioDocument((float[])source.Clone(), 48000, 2, 16, AudioFileKind.Wave, null);
        var history = new EditHistory();
        history.Do(document, ProcessEdits.ConvertSampleRate(document, 8000)!);
        history.Do(document, ProcessEdits.FadeIn(document, new WaveSelection(0, 100)));
        history.Undo(document);
        history.Do(document, ProcessEdits.ConvertSampleRate(document, 48000)!);

        Assert.Equal(48000, document.SampleRate);
        Assert.Equal(source.Length, document.Interleaved.Length);
        Assert.Equal(source, document.Interleaved);
    }

    [Fact]
    public void ConvertBitDepth_SecondLoweringUsesOriginalPrecision()
    {
        var document = MakeDocument(frames: 8, sampleRate: 48000, bits: 24);
        document.Interleaved[0] = 0.1234567f;
        document.CaptureFormatOrigin();
        var history = new EditHistory();
        history.Do(document, ProcessEdits.ConvertBitDepth(document, 16)!);
        history.Do(document, ProcessEdits.ConvertBitDepth(document, 8)!);
        Assert.Equal(FormatConvert.Quantize([0.1234567f], 8)[0], document.Interleaved[0]);
    }

    [Fact]
    public void ConvertSampleRate_SameRateIsNoOp()
    {
        var document = MakeDocument(frames: 100, sampleRate: 48000);
        Assert.Null(ProcessEdits.ConvertSampleRate(document, 48000));
    }

    [Fact]
    public void ConvertSampleRate_HeaderOnly_KeepsPcmAndMarkers()
    {
        var document = MakeDocument(frames: 960, sampleRate: 96000);
        var original = (float[])document.Interleaved.Clone();
        document.TryAddMarker(480);
        document.SetSampleLoop(new WaveSelection(240, 720), markDirty: false);
        document.SetRegion(new WaveSelection(160, 400), markDirty: false);
        document.MarkSaved("header-only.wav", AudioFileKind.Wave);

        var command = ProcessEdits.ConvertSampleRate(document, 48000, headerOnly: true);
        Assert.NotNull(command);
        var history = new EditHistory();
        history.Do(document, command);

        Assert.Equal(48000, document.SampleRate);
        Assert.Equal(960, document.FrameCount);
        Assert.Equal(original, document.Interleaved);
        Assert.Equal(480, document.Markers[0].Frame);
        Assert.Equal(new WaveSelection(240, 720), document.SampleLoop);
        Assert.Equal(new WaveSelection(160, 400), document.Region);
        Assert.Equal(48000, document.FormatOriginSampleRate);
        Assert.True(document.SampleRateEdited);
        Assert.Equal(document.CommittedFileBytes, document.EstimatedFileBytes);

        Assert.True(history.Undo(document));
        Assert.Equal(96000, document.SampleRate);
        Assert.Equal(original, document.Interleaved);
        Assert.False(document.SampleRateEdited);
    }

    [Fact]
    public void ConvertSampleRate_HeaderOnly_ReplayUsesFlag()
    {
        var document = MakeDocument(frames: 480, sampleRate: 96000);
        var original = (float[])document.Interleaved.Clone();
        var command = ProcessEdits.ConvertSampleRate(document, 48000, headerOnly: true);
        Assert.NotNull(command);
        Assert.True(command.Persist!.Flag);

        document = MakeDocument(frames: 480, sampleRate: 96000);
        var again = HistoryRecipes.TryCreate(document, command.Persist);
        Assert.NotNull(again);
        new EditHistory().Do(document, again);
        Assert.Equal(48000, document.SampleRate);
        Assert.Equal(original, document.Interleaved);
        Assert.Equal(480, document.FrameCount);
    }

    [Fact]
    public void Resample_SupportsOneNinetyTwoKhzDownAndUp()
    {
        var source = MakeSine(frames: 19200, sampleRate: 192000, frequency: 1000);
        var down = FormatConvert.Resample(source, channels: 2, sourceRate: 192000, destRate: 48000);
        Assert.Equal(2 * (int)Math.Round(19200 * 48000 / 192000d), down.Length);
        Assert.True(Rms(down) > Rms(source) * 0.5);

        var up = FormatConvert.Resample(down, channels: 2, sourceRate: 48000, destRate: 192000);
        Assert.Equal(2 * (int)Math.Round((down.Length / 2) * 192000 / 48000d), up.Length);
    }

    [Fact]
    public void SampleRates_IncludeOneNinetyTwoKhz()
    {
        Assert.Contains(4000, FormatConvert.SampleRates);
        Assert.Contains(12000, FormatConvert.SampleRates);
        Assert.Contains(24000, FormatConvert.SampleRates);
        Assert.Contains(192000, FormatConvert.SampleRates);
        Assert.Contains(96000, FormatConvert.SampleRates);
        Assert.True(FormatConvert.IsValidSampleRate(192000));
    }

    [Fact]
    public void SampleRateConvertWindow_PresetSampleRates_AreDescending()
    {
        var rates = SampleRateConvertWindow.BuildPresetSampleRates();
        Assert.Equal(FormatConvert.SampleRates.Length, rates.Count);
        Assert.Equal(192000, rates[0]);
        Assert.Equal(4000, rates[^1]);
        for (var i = 1; i < rates.Count; i++)
        {
            Assert.True(rates[i - 1] > rates[i]);
        }
    }

    [Fact]
    public void SampleRateFromSemitoneOffset_MapsOctavesAndRoundTrips()
    {
        Assert.Equal(96000, FormatConvert.SampleRateFromSemitoneOffset(48000, 12));
        Assert.Equal(24000, FormatConvert.SampleRateFromSemitoneOffset(48000, -12));
        Assert.Equal(48000, FormatConvert.SampleRateFromSemitoneOffset(48000, 0));
        Assert.True(FormatConvert.TrySemitoneOffsetFromSampleRates(48000, 96000, out var up));
        Assert.Equal(12, up);
        Assert.True(FormatConvert.TrySemitoneOffsetFromSampleRates(48000, 24000, out var down));
        Assert.Equal(-12, down);
        Assert.False(FormatConvert.TrySemitoneOffsetFromSampleRates(48000, 44100, out _));
    }

    [Fact]
    public void SampleRateHeaderOnly_RoundTripsInSettingsJson()
    {
        Assert.False(new AppSettings().SampleRateHeaderOnly);
        var settings = new AppSettings { SampleRateHeaderOnly = true };
        var json = JsonSerializer.Serialize(settings, AppSettingsJsonContext.Default.AppSettings);
        var back = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
        Assert.True(back!.SampleRateHeaderOnly);
    }

    [Fact]
    public void ConvertBitDepth_QuantizesWhenLowering()
    {
        var document = MakeDocument(frames: 8, sampleRate: 48000, bits: 24);
        document.Interleaved[0] = 0.1234567f;
        var command = ProcessEdits.ConvertBitDepth(document, 16);
        Assert.NotNull(command);
        new EditHistory().Do(document, command);
        Assert.Equal(16, document.BitsPerSample);
        Assert.Equal(FormatConvert.Quantize([0.1234567f], 16)[0], document.Interleaved[0]);
        Assert.True(document.IsDirty);
        Assert.True(document.BitDepthEdited);
        Assert.False(document.SampleRateEdited);
        document.MarkSaved("b.wav", AudioFileKind.Wave);
        Assert.False(document.BitDepthEdited);
    }

    [Fact]
    public void ConvertBitDepth_SupportsEightBit()
    {
        var document = MakeDocument(frames: 8, sampleRate: 48000, bits: 16);
        document.Interleaved[0] = 0.37f;
        var command = ProcessEdits.ConvertBitDepth(document, 8);
        Assert.NotNull(command);
        new EditHistory().Do(document, command);
        Assert.Equal(8, document.BitsPerSample);
        Assert.Equal(FormatConvert.Quantize([0.37f], 8)[0], document.Interleaved[0]);
    }

    [Fact]
    public void SaveWave_WritesEightBitUnsignedPcm()
    {
        var document = MakeDocument(frames: 32, sampleRate: 8000, bits: 8);
        document.Interleaved[0] = 1f;
        document.Interleaved[1] = -1f;
        var path = Path.Combine(Path.GetTempPath(), $"sonic-anvil-8bit-{Guid.NewGuid():N}.wav");
        try
        {
            AudioCodec.SaveWave(document, path);
            var fmt = ReadFmt(path);
            Assert.Equal(16, fmt.ChunkSize);
            Assert.Equal(1, fmt.FormatTag);
            Assert.Equal(8, fmt.BitsPerSample);
            Assert.Equal(2, fmt.BlockAlign);
            Assert.Equal(16000, fmt.ByteRate);

            var loaded = AudioCodec.Load(path);
            Assert.Equal(8, loaded.BitsPerSample);
            Assert.Equal(8000, loaded.SampleRate);
            Assert.Equal(32, loaded.FrameCount);
            Assert.True(loaded.Interleaved[0] > 0.9f);
            Assert.True(loaded.Interleaved[1] < -0.9f);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void BitDepths_StayFourEightSixteenTwentyFour()
    {
        Assert.Equal([4, 8, 16, 24], FormatConvert.BitDepths);
        Assert.False(FormatConvert.IsValidBitDepth(32));
        Assert.Null(ProcessEdits.ConvertBitDepth(MakeDocument(frames: 8, sampleRate: 48000, bits: 16), 32));
    }

    [Fact]
    public void SaveWave_WritesIeeeFloatWhenThirtyTwoBit()
    {
        var document = MakeDocument(frames: 8, sampleRate: 48000, bits: 32);
        document.Interleaved[0] = 0.125f;
        document.Interleaved[1] = -0.5f;
        var path = Path.Combine(Path.GetTempPath(), $"sonic-anvil-32f-{Guid.NewGuid():N}.wav");
        try
        {
            AudioCodec.SaveWave(document, path);
            var fmt = ReadFmt(path);
            Assert.Equal(16, fmt.ChunkSize);
            Assert.Equal(3, fmt.FormatTag);
            Assert.Equal(32, fmt.BitsPerSample);
            Assert.Equal(8, fmt.BlockAlign);
            Assert.Equal(48000 * 8, fmt.ByteRate);

            var loaded = AudioCodec.Load(path);
            Assert.Equal(32, loaded.BitsPerSample);
            Assert.Equal(8, loaded.FrameCount);
            Assert.Equal(0.125f, loaded.Interleaved[0]);
            Assert.Equal(-0.5f, loaded.Interleaved[1]);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void SaveWave_IntegerThirtyTwoLoadsAndSavesAsIeeeFloat()
    {
        var source = Path.Combine(Path.GetTempPath(), $"sonic-anvil-32i-{Guid.NewGuid():N}.wav");
        var dest = Path.Combine(Path.GetTempPath(), $"sonic-anvil-32i-out-{Guid.NewGuid():N}.wav");
        try
        {
            WriteIntegerThirtyTwoPcm(source, [0.5f, -0.25f]);
            var loaded = AudioCodec.Load(source);
            Assert.Equal(32, loaded.BitsPerSample);
            Assert.Equal(0.5f, loaded.Interleaved[0], 5);
            Assert.Equal(-0.25f, loaded.Interleaved[1], 5);

            AudioCodec.SaveWave(loaded, dest);
            var fmt = ReadFmt(dest);
            Assert.Equal(3, fmt.FormatTag);
            Assert.Equal(32, fmt.BitsPerSample);

            var roundTrip = AudioCodec.Load(dest);
            Assert.Equal(32, roundTrip.BitsPerSample);
            Assert.Equal(loaded.Interleaved[0], roundTrip.Interleaved[0]);
            Assert.Equal(loaded.Interleaved[1], roundTrip.Interleaved[1]);
        }
        finally
        {
            if (File.Exists(source))
            {
                File.Delete(source);
            }

            if (File.Exists(dest))
            {
                File.Delete(dest);
            }
        }
    }

    [Fact]
    public void SaveWave_ThirtyTwoBitKeepsChannelMaskWithExtensible()
    {
        var document = new AudioDocument(new float[48], 48000, 6, 32, AudioFileKind.Wave, null);
        document.SetChannelMask(0x3F);
        var path = Path.Combine(Path.GetTempPath(), $"sonic-anvil-32mask-{Guid.NewGuid():N}.wav");
        try
        {
            AudioCodec.SaveWave(document, path);
            var fmt = ReadFmt(path);
            Assert.Equal(40, fmt.ChunkSize);
            Assert.Equal(0xFFFE, fmt.FormatTag);
            Assert.Equal(32, fmt.BitsPerSample);
            Assert.Equal(0x3F, DevicePortNames.ReadWaveFileChannelMask(path));

            var loaded = AudioCodec.Load(path);
            Assert.Equal(32, loaded.BitsPerSample);
            Assert.Equal(0x3F, loaded.ChannelMask);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void SaveWave_FourBitWritesSixteenBit()
    {
        var document = MakeDocument(frames: 8, sampleRate: 48000, bits: 4);
        var path = Path.Combine(Path.GetTempPath(), $"sonic-anvil-4bit-{Guid.NewGuid():N}.wav");
        try
        {
            AudioCodec.SaveWave(document, path);
            var fmt = ReadFmt(path);
            Assert.Equal(16, fmt.ChunkSize);
            Assert.Equal(1, fmt.FormatTag);
            Assert.Equal(16, fmt.BitsPerSample);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void ConvertBitDepth_SupportsFourBit()
    {
        var document = MakeDocument(frames: 8, sampleRate: 48000, bits: 16);
        document.Interleaved[0] = 0.37f;
        var command = ProcessEdits.ConvertBitDepth(document, 4);
        Assert.NotNull(command);
        new EditHistory().Do(document, command);
        Assert.Equal(4, document.BitsPerSample);
        Assert.Equal(FormatConvert.Quantize([0.37f], 4)[0], document.Interleaved[0]);
        var levels = 7d;
        var nearest = Math.Round(0.37 * levels) / levels;
        Assert.True(Math.Abs(document.Interleaved[0] - nearest) <= (1d / levels) + 1e-6);
        var steps = Math.Round(document.Interleaved[0] * levels);
        Assert.Equal(document.Interleaved[0], (float)(steps / levels));
    }

    [Fact]
    public void Quantize_UsesPowr1NyquistDitherPerChannel()
    {
        var silence = new float[4096];
        var once = FormatConvert.Quantize(silence, 16, channels: 2);
        var twice = FormatConvert.Quantize(silence, 16, channels: 2);
        Assert.Equal(once, twice);

        var left = new float[2048];
        var right = new float[2048];
        for (var frame = 0; frame < left.Length; frame++)
        {
            left[frame] = once[frame * 2];
            right[frame] = once[frame * 2 + 1];
        }

        Assert.NotEqual(left, right);
        Assert.Contains(left, sample => sample != 0f);
        Assert.True(MeanAdjacentProduct(left) < 0d, "ディザがナイキストに寄っていない");

        var levels = 32767d;
        foreach (var sample in once)
        {
            var steps = Math.Round(sample * levels);
            Assert.Equal(sample, (float)(steps / levels));
            Assert.InRange(Math.Abs(sample), 0d, 4d / levels);
        }
    }

    [Fact]
    public void Playback_ReconstructsWithoutAliasImagesOnDeviceClock()
    {
        Assert.True(FormatConvert.ShouldResampleForDevice(8000, 48000));
        Assert.False(FormatConvert.ShouldResampleForDevice(48000, 48000));

        // 8 kHz の 1 kHz サイン。ホールドすると階段状になり折り返しイメージ（偽の高域）が鳴る。
        var frames = 400;
        var samples = new float[frames];
        for (var i = 0; i < frames; i++)
        {
            samples[i] = (float)Math.Sin(2 * Math.PI * i / 8);
        }

        var document = new AudioDocument(samples, 8000, 1, 16, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.SetDeviceSampleRate(48000);
        provider.Bind(document, 0, null, loop: false);

        var buffer = new float[1920];
        Assert.Equal(1920, provider.Read(buffer, 0, buffer.Length));
        var left = Enumerable.Range(0, 960).Select(i => buffer[i * 2]).ToArray();
        Assert.True(left.Max(Math.Abs) > 0.5f, "信号が出ていない");
        for (var i = 9; i < left.Length; i++)
        {
            var jump = Math.Abs(left[i] - left[i - 1]);
            // 48 kHz 上の 1 kHz サインなら隣接差は ~0.13。ホールドの階段は ~0.7 跳ぶ。
            Assert.True(jump < 0.25f, $"frame {i}: 隣接差 {jump} が大きい（階段＝折り返しイメージ）");
        }
    }

    [Fact]
    public void Playback_ConvertedMonoPlaysOnBothChannels()
    {
        var document = MakeDocument(frames: 4, sampleRate: 48000);
        document.Interleaved[0] = 0.8f;
        document.Interleaved[1] = -0.2f;
        new EditHistory().Do(document, ProcessEdits.ConvertChannels(document, 1)!);

        var provider = new PlaybackSampleProvider();
        provider.Bind(document, 0, null, loop: false);
        Assert.Equal(2, provider.WaveFormat.Channels);

        var buffer = new float[8];
        Assert.Equal(8, provider.Read(buffer, 0, buffer.Length));
        var expected = 0.5f * (0.8f + -0.2f);
        Assert.Equal(expected, buffer[0], 5);
        Assert.Equal(expected, buffer[1], 5);
    }

    [Fact]
    public void Playback_ConvertedMono_WithMonitorMono_StillMirrorsSameSample()
    {
        var document = MakeDocument(frames: 2, sampleRate: 48000);
        document.Interleaved[0] = 0.8f;
        document.Interleaved[1] = -0.2f;
        new EditHistory().Do(document, ProcessEdits.ConvertChannels(document, 1)!);

        var provider = new PlaybackSampleProvider();
        provider.ConfigureOutput(2, null);
        provider.Bind(document, 0, null, loop: false);
        provider.SetMonitorMono(true);
        var buffer = new float[4];
        Assert.Equal(4, provider.Read(buffer, 0, buffer.Length));
        var expected = 0.5f * (0.8f + -0.2f);
        Assert.Equal(expected, buffer[0], 5);
        Assert.Equal(expected, buffer[1], 5);
    }

    [Fact]
    public void Playback_Converted51ToMono_IncludesCenter_ThenMonitorMonoOk()
    {
        var samples = new float[6];
        samples[2] = 0.8f; // Center
        var document = new AudioDocument(samples, 48000, 6, 24, AudioFileKind.Wave, null);
        new EditHistory().Do(
            document,
            ProcessEdits.ConvertChannels(document, ChannelMixMatrix.BuildDefaultDownmix(6, 1))!);
        Assert.Equal(1, document.Channels);
        Assert.True(Math.Abs(document.Interleaved[0]) > 0.1f);

        var provider = new PlaybackSampleProvider();
        provider.ConfigureOutput(8, null);
        provider.Bind(document, 0, null, loop: false);
        provider.SetMonitorMono(true);
        var buffer = new float[8];
        Assert.Equal(8, provider.Read(buffer, 0, buffer.Length));
        Assert.Equal(document.Interleaved[0], buffer[0], 5);
        Assert.Equal(document.Interleaved[0], buffer[1], 5);
    }

    [Fact]
    public void ConvertChannels_StereoToMono()
    {
        var document = MakeDocument(frames: 4, sampleRate: 48000);
        document.Interleaved[0] = 1f;
        document.Interleaved[1] = -1f;
        var command = ProcessEdits.ConvertChannels(document, 1);
        Assert.NotNull(command);
        new EditHistory().Do(document, command);
        Assert.Equal(1, document.Channels);
        Assert.Equal(4, document.FrameCount);
        Assert.Equal(0f, document.Interleaved[0], 5);
        Assert.True(document.ChannelsEdited);
        Assert.False(document.SampleRateEdited);
        Assert.False(document.BitDepthEdited);
    }

    [Fact]
    public void ConvertChannels_SurroundThenStereoThenMono_UsesCurrentChannelsNotOriginSurround()
    {
        // C だけ 1、他は 0 の 5.1。ステレオ化したあとモノへ落とすと、現行ステレオを起点にすべき。
        var frames = 2;
        var surround = new float[frames * 6];
        surround[2] = 1f; // frame0 C
        surround[8] = 1f; // frame1 C
        var document = new AudioDocument(surround, 48000, 6, 16, AudioFileKind.Wave, null);
        Assert.Equal(6, document.FormatOriginChannels);

        var toStereo = ChannelMixMatrix.BuildAutoFill(6, 2, ["L", "R", "C", "LFE", "Ls", "Rs"]);
        new EditHistory().Do(document, ProcessEdits.ConvertChannels(document, toStereo)!);
        Assert.Equal(2, document.Channels);
        Assert.Equal(2, document.FormatOriginChannels);
        Assert.True(document.Interleaved[0] > 0.3f, "C がステレオに乗っていること");

        var stereoLeft = document.Interleaved[0];
        var stereoRight = document.Interleaved[1];
        var expectedMono = 0.5f * (stereoLeft + stereoRight);

        new EditHistory().Do(document, ProcessEdits.ConvertChannels(document, 1)!);
        Assert.Equal(1, document.Channels);
        Assert.Equal(1, document.FormatOriginChannels);
        Assert.Equal(expectedMono, document.Interleaved[0], 5);
        // origin サラウンドの L/R（無音）だけを見ると 0 になる。それが起きていないこと。
        Assert.True(Math.Abs(document.Interleaved[0]) > 0.2f);
    }

    [Fact]
    public void ConvertChannels_MatrixSwapKeepsChannelCount()
    {
        var document = MakeDocument(frames: 2, sampleRate: 48000);
        document.Interleaved[0] = 0.25f;
        document.Interleaved[1] = -0.50f;
        document.Interleaved[2] = 0.75f;
        document.Interleaved[3] = -0.10f;
        var matrix = new ChannelMixMatrix(2, 2);
        matrix[0, 1] = 1f;
        matrix[1, 0] = 1f;
        var command = ProcessEdits.ConvertChannels(document, matrix);
        Assert.NotNull(command);
        Assert.NotNull(command!.Persist);
        Assert.Equal(2, command.Persist!.ClipChannels);
        Assert.Equal(4, command.Persist.ClipSamples.Length);
        new EditHistory().Do(document, command);
        Assert.Equal(2, document.Channels);
        Assert.Equal(-0.50f, document.Interleaved[0], 5);
        Assert.Equal(0.25f, document.Interleaved[1], 5);
    }

    [Fact]
    public void ConvertChannels_LegacyRecipeWithoutMatrixStillWorks()
    {
        var document = MakeDocument(frames: 2, sampleRate: 48000);
        var replayed = HistoryRecipes.TryCreate(
            document,
            new HistoryRecipe
            {
                Kind = HistoryRecipes.ConvertChannels,
                SourceRate = document.SampleRate,
                Value = 1,
            });
        Assert.NotNull(replayed);
        new EditHistory().Do(document, replayed!);
        Assert.Equal(1, document.Channels);
    }

    [Fact]
    public void ConvertFormat_ClearsSelection()
    {
        var document = MakeDocument(frames: 480, sampleRate: 48000);
        document.Selection = new WaveSelection(10, 80);
        new EditHistory().Do(document, ProcessEdits.ConvertSampleRate(document, 24000)!);
        Assert.True(document.Selection.IsEmpty);

        document.Selection = new WaveSelection(0, 40);
        new EditHistory().Do(document, ProcessEdits.ConvertBitDepth(document, 24)!);
        Assert.True(document.Selection.IsEmpty);

        document.Selection = new WaveSelection(0, 20);
        new EditHistory().Do(document, ProcessEdits.ConvertChannels(document, 1)!);
        Assert.True(document.Selection.IsEmpty);
    }

    [Fact]
    public void EstimateFileBytesFor_ScalesWithHighlightedRate()
    {
        var document = MakeDocument(frames: 48000, sampleRate: 48000);
        var half = document.EstimateFileBytesFor(24000, document.BitsPerSample, document.Channels);
        Assert.Equal(document.CommittedFileBytes / 2, half);
        Assert.Equal(document.CommittedFileBytes, document.EstimateFileBytesFor(48000, 16, 2));
    }

    [Fact]
    public void EstimateFileBytes_KeepsHeaderAndScalesPayload()
    {
        var committedPcm = AudioDocument.EstimatePcmPayloadBytes(48000, 2, 16);
        var destPcm = AudioDocument.EstimatePcmPayloadBytes(24000, 1, 24);
        var header = 128;
        Assert.Equal(
            destPcm + header,
            AudioDocument.EstimateFileBytes(committedPcm + header, 48000, 2, 16, 24000, 1, 24));
    }

    [Fact]
    public void EstimateFileBytes_KeepsCompressedSizeWhenUnchanged()
    {
        var pcm = AudioDocument.EstimatePcmPayloadBytes(48000, 2, 16);
        var compressed = Math.Max(1, pcm / 10);
        Assert.Equal(
            compressed,
            AudioDocument.EstimateFileBytes(compressed, 48000, 2, 16, 48000, 2, 16));
    }

    [Fact]
    public void EstimateFileBytes_ScalesCompressedSizeWithPayload()
    {
        var pcm = AudioDocument.EstimatePcmPayloadBytes(48000, 2, 16);
        var compressed = Math.Max(1, pcm / 10);
        Assert.Equal(
            compressed / 2,
            AudioDocument.EstimateFileBytes(compressed, 48000, 2, 16, 24000, 2, 16));
    }

    [Fact]
    public void Mp3Load_DoesNotMarkFileSizeEdited()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mga-mp3-size-{Guid.NewGuid():N}.bin");
        try
        {
            File.WriteAllBytes(path, new byte[1234]);
            var document = new AudioDocument(new float[48000 * 2], 48000, 2, 16, AudioFileKind.Mp3, path);
            Assert.Equal(1234, document.CommittedFileBytes);
            Assert.Equal(1234, document.EstimatedFileBytes);
            Assert.Equal(1234, document.EstimateFileBytesFor(48000, 16, 2));
            Assert.False(document.FileSizeEdited);
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch
            {
            }
        }
    }

    [Fact]
    public void CustomRate_Bounds()
    {
        Assert.True(FormatConvert.IsValidSampleRate(44100));
        Assert.True(FormatConvert.IsValidSampleRate(12345));
        Assert.False(FormatConvert.IsValidSampleRate(999));
        Assert.False(FormatConvert.IsValidSampleRate(400000));
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 10)]
    [InlineData(false, true, 100)]
    [InlineData(true, true, 1000)]
    public void SampleRateNudgeStep_UsesModifiers(bool shift, bool control, int expected)
    {
        Assert.Equal(expected, FormatConvert.SampleRateNudgeStep(shift, control));
    }

    [Fact]
    public void ApplySampleRateNudge_ClampsToValidRange()
    {
        Assert.Equal(48001, FormatConvert.ApplySampleRateNudge(48000, 1, 1));
        Assert.Equal(47990, FormatConvert.ApplySampleRateNudge(48000, -1, 10));
        Assert.Equal(FormatConvert.MinSampleRate, FormatConvert.ApplySampleRateNudge(1005, -1, 10));
        Assert.Equal(FormatConvert.MaxSampleRate, FormatConvert.ApplySampleRateNudge(383500, 1, 1000));
    }

    private static (int ChunkSize, ushort FormatTag, ushort Channels, int SampleRate, int ByteRate, ushort BlockAlign, ushort BitsPerSample) ReadFmt(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: false);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(reader.ReadBytes(4)));
        _ = reader.ReadUInt32();
        Assert.Equal("WAVE", Encoding.ASCII.GetString(reader.ReadBytes(4)));
        while (stream.Position + 8 <= stream.Length)
        {
            var id = Encoding.ASCII.GetString(reader.ReadBytes(4));
            var size = reader.ReadInt32();
            if (id == "fmt ")
            {
                var formatTag = reader.ReadUInt16();
                var channels = reader.ReadUInt16();
                var sampleRate = reader.ReadInt32();
                var byteRate = reader.ReadInt32();
                var blockAlign = reader.ReadUInt16();
                var bits = reader.ReadUInt16();
                return (size, formatTag, channels, sampleRate, byteRate, blockAlign, bits);
            }

            stream.Position += size + (size & 1);
        }

        throw new InvalidDataException("fmt chunk missing");
    }

    private static uint ReadSmplPeriod(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: false);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(reader.ReadBytes(4)));
        _ = reader.ReadUInt32();
        Assert.Equal("WAVE", Encoding.ASCII.GetString(reader.ReadBytes(4)));
        while (stream.Position + 8 <= stream.Length)
        {
            var id = Encoding.ASCII.GetString(reader.ReadBytes(4));
            var size = reader.ReadInt32();
            if (id == "smpl" && size >= 12)
            {
                _ = reader.ReadUInt32();
                _ = reader.ReadUInt32();
                return reader.ReadUInt32();
            }

            stream.Position += size + (size & 1);
        }

        throw new InvalidDataException("smpl chunk missing");
    }

    private static double MeanAdjacentProduct(float[] samples)
    {
        double sum = 0;
        for (var i = 1; i < samples.Length; i++)
        {
            sum += samples[i] * samples[i - 1];
        }

        return sum / (samples.Length - 1);
    }

    private static AudioDocument MakeDocument(int frames, int sampleRate, int bits = 16)
    {
        return new AudioDocument(new float[frames * 2], sampleRate, 2, bits, AudioFileKind.Wave, null);
    }

    private static void WriteIntegerThirtyTwoPcm(string path, float[] samples)
    {
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: false);
        var channels = 2;
        var sampleRate = 8000;
        var blockAlign = channels * 4;
        var dataBytes = samples.Length * 4;
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataBytes);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((ushort)1);
        writer.Write((ushort)channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * blockAlign);
        writer.Write((ushort)blockAlign);
        writer.Write((ushort)32);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataBytes);
        foreach (var sample in samples)
        {
            writer.Write((int)Math.Round(sample * 2147483647d));
        }
    }

    private static float[] MakeSine(int frames, int sampleRate, double frequency = 440)
    {
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var value = (float)Math.Sin(2 * Math.PI * frequency * i / sampleRate);
            samples[i * 2] = value;
            samples[i * 2 + 1] = value;
        }

        return samples;
    }

    private static double Rms(float[] samples)
    {
        var sum = 0d;
        foreach (var value in samples)
        {
            sum += value * (double)value;
        }

        return Math.Sqrt(sum / Math.Max(1, samples.Length));
    }

    private static double MidRms(float[] samples)
    {
        var start = samples.Length / 4;
        var end = samples.Length - start;
        var sum = 0d;
        var count = Math.Max(1, end - start);
        for (var i = start; i < end; i++)
        {
            var value = samples[i];
            sum += value * (double)value;
        }

        return Math.Sqrt(sum / count);
    }

    private sealed class CollectProgress(List<double> values) : IProgress<double>
    {
        public void Report(double value) => values.Add(value);
    }
}
