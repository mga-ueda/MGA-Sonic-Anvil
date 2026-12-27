using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.UI;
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
        Assert.Equal(LayoutFullscreenMode.Toggle, preset.ResolvedFullscreenMode());
        Assert.True(preset.FullscreenToggleStartsOn);
        Assert.False(preset.ShowLibraryAndFavorites);
        Assert.False(preset.ShowWaveform);
        Assert.True(preset.ShowAnalyzerArea);
        Assert.True(preset.ShowLevelMeter);
        Assert.True(WindowLayoutPreset.IsLayerMusicLayoutSlot(WindowLayoutSlot.F3));
        Assert.False(WindowLayoutPreset.IsPlayerLayoutSlot(WindowLayoutSlot.F3));

        // 1 回目 F3 は通常表示、2 回目で全画面、3 回目で通常表示に戻る。
        var first = WindowLayoutPresetLogic.ResolveFullscreenOn(
            preset,
            sameSlot: false,
            currentlyFullscreenOn: false,
            rememberedToggleFullscreenOn: null,
            userShortcut: true);
        Assert.False(first);
        var second = WindowLayoutPresetLogic.ResolveFullscreenOn(
            preset,
            sameSlot: true,
            currentlyFullscreenOn: first,
            rememberedToggleFullscreenOn: first,
            userShortcut: true);
        Assert.True(second);
        var third = WindowLayoutPresetLogic.ResolveFullscreenOn(
            preset,
            sameSlot: true,
            currentlyFullscreenOn: second,
            rememberedToggleFullscreenOn: second,
            userShortcut: true);
        Assert.False(third);
    }

    [Fact]
    public void ResolvedLayoutPreset_F3_UpgradesLegacyOffFullscreenToToggle()
    {
        var settings = new AppSettings
        {
            LayoutPresetF3 = new WindowLayoutPreset
            {
                FullscreenMode = "Off",
                FullscreenToggleStartsOn = false,
            },
        };
        var resolved = settings.ResolvedLayoutPreset(WindowLayoutSlot.F3);
        Assert.Equal(LayoutFullscreenMode.Toggle, resolved.ResolvedFullscreenMode());
        Assert.True(resolved.FullscreenToggleStartsOn);
    }

    [Fact]
    public void ResolveAnalyzerMaximizeLayoutScale_F3FullscreenStaysUnscaled()
    {
        var f3 = WindowLayoutPreset.CreateDefault(WindowLayoutSlot.F3);
        Assert.Equal(1d, MainWindow.ResolveAnalyzerMaximizeLayoutScale(
            WindowLayoutSlot.F3,
            WaveformMaximizeMode.LayerMusic,
            f3,
            layoutFullscreenOn: true));
        Assert.Equal(1d, MainWindow.ResolveAnalyzerMaximizeLayoutScale(
            WindowLayoutSlot.F3,
            WaveformMaximizeMode.LayerMusic,
            f3,
            layoutFullscreenOn: false));

        var f12 = WindowLayoutPreset.CreateDefault(WindowLayoutSlot.F12);
        Assert.Equal(DesignMetrics.AnalyzerMaximizeScale, MainWindow.ResolveAnalyzerMaximizeLayoutScale(
            WindowLayoutSlot.F12,
            WaveformMaximizeMode.Analyzers,
            f12,
            layoutFullscreenOn: true));
        Assert.Equal(1d, MainWindow.ResolveAnalyzerMaximizeLayoutScale(
            WindowLayoutSlot.F12,
            WaveformMaximizeMode.Off,
            f12,
            layoutFullscreenOn: false));
    }

    [Fact]
    public void RefreshBoundDocuments_UpdatesSampleRateAndBitDepthOnMixerAndHostDocument()
    {
        var a = MakeDoc(frames: 480, fill: 0.4f);
        var b = MakeDoc(frames: 960, fill: 0.2f);
        var mixer = new LayerMusicMixer();
        mixer.Bind([a, b]);
        Assert.Equal(48_000, mixer.SampleRate);
        Assert.Equal(16, mixer.BitsPerSample);
        Assert.Equal(480, mixer.TimelineFrames);

        var rateCmdA = MgaSonicAnvil.Editing.ProcessEdits.ConvertSampleRate(a, 96_000);
        var rateCmdB = MgaSonicAnvil.Editing.ProcessEdits.ConvertSampleRate(b, 96_000);
        Assert.NotNull(rateCmdA);
        Assert.NotNull(rateCmdB);
        rateCmdA!.Apply(a);
        rateCmdB!.Apply(b);

        var bitCmdA = MgaSonicAnvil.Editing.ProcessEdits.ConvertBitDepth(a, 24);
        var bitCmdB = MgaSonicAnvil.Editing.ProcessEdits.ConvertBitDepth(b, 24);
        Assert.NotNull(bitCmdA);
        Assert.NotNull(bitCmdB);
        bitCmdA!.Apply(a);
        bitCmdB!.Apply(b);

        mixer.RefreshBoundDocuments();

        Assert.Equal(96_000, mixer.SampleRate);
        Assert.Equal(24, mixer.BitsPerSample);
        Assert.Equal(a.FrameCount, mixer.TimelineFrames);
        var host = mixer.CreateHostDocument();
        Assert.Equal(96_000, host.SampleRate);
        Assert.Equal(24, host.BitsPerSample);
        Assert.Equal(a.FrameCount, host.FrameCount);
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
        Assert.Equal(0f, LayerMusicMixer.BalanceFromDb(-60f));
        Assert.Equal(2f, LayerMusicMixer.BalanceFromDb(6.0206f), 3);
        Assert.Equal(LayerMusicMixer.BalanceMax, LayerMusicMixer.BalanceFromDb(12f), 5);
        Assert.Equal(LayerMusicMixer.BalanceMax, LayerMusicMixer.BalanceFromDb(18f), 5);
        Assert.Equal("+12.0", LayerMusicMixer.FormatBalanceBox(LayerMusicMixer.BalanceMax));
        Assert.Equal("-59.9", LayerMusicMixer.FormatBalanceBox(LayerMusicMixer.BalanceFromDb(-59.9f)));
    }

    [Fact]
    public void Balance_AllowsBoostUpToPlus12Db()
    {
        var a = MakeDoc(frames: 8, fill: 0.25f);
        var mixer = new LayerMusicMixer();
        mixer.Bind([a]);
        mixer.SetFader(0, 1f);
        var plus12 = LayerMusicMixer.BalanceFromDb(12f);
        mixer.SetBalance(0, plus12);

        Span<float> dest = stackalloc float[2];
        mixer.MixFrame(0, dest);
        Assert.Equal(0.25f * plus12, dest[0], 4);
        Assert.Equal(plus12, mixer.VolumeForDocument(a), 5);

        // +12 dB を超える指定は上限へクランプされる。
        mixer.SetBalance(0, 10f);
        Assert.Equal(LayerMusicMixer.BalanceMax, mixer.VolumeForDocument(a), 5);
    }

    [Fact]
    public void SetPlayWindowAndSeek_EarlierRangeWhilePlaying_ContinuesLoopingWithoutEnding()
    {
        var a = MakeRampDoc(frames: 40);
        var b = MakeDoc(frames: 40, fill: 0f);
        var mixer = new LayerMusicMixer();
        mixer.Bind([a, b]);

        var provider = new PlaybackSampleProvider();
        provider.SetDeviceSampleRate(48_000);
        provider.BindLayers(mixer, startFrame: 0, loop: false);

        // 現在位置を 20 フレーム目まで進める。
        var advance = new float[20 * 2];
        Assert.Equal(advance.Length, provider.Read(advance, 0, advance.Length));
        Assert.Equal(20, provider.CursorFrame);
        Assert.False(provider.Ended);

        // シークバー（20）より手前の [4, 10) へ窓とシークを同時に切り替える。
        var earlier = new WaveSelection(4, 10);
        provider.SetPlayWindowAndSeek(earlier, loop: true, frame: earlier.StartFrame);
        Assert.False(provider.Ended);
        Assert.Equal(4, provider.CursorFrame);

        // 複数周分（16 フレーム）読んでも止まらず [4, 10) をループ再生し続ける。
        var looped = new float[16 * 2];
        Assert.Equal(looped.Length, provider.Read(looped, 0, looped.Length));
        Assert.False(provider.Ended);
        Assert.Equal(4f / 40f, looped[0], 4);
        Assert.Equal(9f / 40f, looped[5 * 2], 4);
        Assert.Equal(4f / 40f, looped[6 * 2], 4);
        Assert.InRange(provider.CursorFrame, earlier.StartFrame, earlier.EndFrame);
    }

    [Fact]
    public void SetPlayWindowAndSeek_EarlierRangeOneShot_PlaysRangeBeforeEnding()
    {
        var a = MakeRampDoc(frames: 40);
        var b = MakeDoc(frames: 40, fill: 0f);
        var mixer = new LayerMusicMixer();
        mixer.Bind([a, b]);

        var provider = new PlaybackSampleProvider();
        provider.SetDeviceSampleRate(48_000);
        provider.BindLayers(mixer, startFrame: 0, loop: false);

        var advance = new float[20 * 2];
        Assert.Equal(advance.Length, provider.Read(advance, 0, advance.Length));

        // 一通でも手前範囲へ切り替えれば即停止せず [4, 10) を再生しきってから終端する。
        var earlier = new WaveSelection(4, 10);
        provider.SetPlayWindowAndSeek(earlier, loop: false, frame: earlier.StartFrame);
        Assert.False(provider.Ended);

        var buf = new float[10 * 2];
        var read = provider.Read(buf, 0, buf.Length);
        Assert.Equal(6 * 2, read);
        Assert.Equal(4f / 40f, buf[0], 4);
        Assert.Equal(9f / 40f, buf[5 * 2], 4);
        Assert.True(provider.Ended);
    }

    [Fact]
    public void MixFrameInterpolated_LinearlyInterpolatesBetweenAdjacentFrames()
    {
        var a = MakeRampDoc(frames: 10);
        var b = MakeRampDoc(frames: 10);
        var mixer = new LayerMusicMixer();
        mixer.Bind([a, b]);
        mixer.SetFader(1, 1f);
        mixer.SetBalance(1, 0.5f);

        Span<float> dest = stackalloc float[2];
        // スロット 0 は 1.0 倍、スロット 1 は 0.5 倍なので合算 1.5 倍。
        // frame 2 = 0.2 * 1.5 = 0.30, frame 3 = 0.3 * 1.5 = 0.45 → 2.25 では 0.3375。
        mixer.MixFrameInterpolated(2.25, dest);
        Assert.Equal(0.3375f, dest[0], 4);
        Assert.Equal(0.3375f, dest[1], 4);

        // ミュートを反映しつつ、最終フレームの端数はクランプして次フレームを読まない。
        mixer.SetMute(1, true);
        mixer.MixFrameInterpolated(9.5, dest);
        Assert.Equal(0.9f, dest[0], 4);
    }

    [Fact]
    public void LayerTapeScrub_MixesMultipleLanesAndTracksForwardAndReverse()
    {
        const int frames = 48_000;
        var docs = new AudioDocument[6];
        for (var i = 0; i < docs.Length; i++)
        {
            docs[i] = MakeSineDoc(frames, frequencyHz: 220 + i * 55, amplitude: 0.1f);
        }

        var mixer = new LayerMusicMixer();
        mixer.Bind(docs);
        for (var i = 0; i < docs.Length; i++)
        {
            mixer.SetFader(i, 1f);
        }

        var provider = new PlaybackSampleProvider();
        provider.SetDeviceSampleRate(48_000);
        provider.BindLayers(mixer, startFrame: 0, loop: false);
        Assert.True(provider.UsesTapeScrub);

        provider.SetScrubViewSpan(frames);
        provider.SetScrubbing(true);
        provider.CaptureLayerScrub(10_000);
        Assert.Equal(10_000, provider.CursorFrame);

        // 前方へドラッグした目標へ向かって追従し、ミックス音が出る。
        provider.CaptureLayerScrub(22_000);
        var forwardBuf = new float[2048 * 2];
        var forwardRead = provider.Read(forwardBuf, 0, forwardBuf.Length);
        Assert.Equal(forwardBuf.Length, forwardRead);
        var forwardPeak = PeakAbs(forwardBuf);
        Assert.True(forwardPeak > 0.05f, $"前方スクラブのピークが小さい: {forwardPeak}");
        var afterForward = provider.CursorFrame;
        Assert.True(afterForward > 10_000 && afterForward <= 22_000);

        // 逆方向へ折り返して追従する。
        provider.CaptureLayerScrub(4_000);
        var reverseBuf = new float[4096 * 2];
        _ = provider.Read(reverseBuf, 0, reverseBuf.Length);
        Assert.True(PeakAbs(reverseBuf) > 0.05f);
        Assert.True(provider.CursorFrame < afterForward);

        // 全レーンミュートすると、デクリック収束後のスクラブ出力は無音になる。
        for (var i = 0; i < docs.Length; i++)
        {
            mixer.SetMute(i, true);
        }

        provider.CaptureLayerScrub(16_000);
        var mutedBuf = new float[1024 * 2];
        _ = provider.Read(mutedBuf, 0, mutedBuf.Length);
        var mutedTailPeak = PeakAbs(mutedBuf.AsSpan(64 * 2));
        Assert.True(mutedTailPeak < 1e-4f, $"全ミュート後の出力が残っている: {mutedTailPeak}");

        // スクラブ終了後もレイヤーバインドが維持される。
        provider.SetScrubbing(false);
        Assert.True(provider.HasLayerMixer);
    }

    [Fact]
    public void OfflineMixFingerprint_IgnoresFaderMuteSolo_AndTracksBalance()
    {
        var a = MakeDoc(frames: 16, fill: 0.25f);
        var b = MakeDoc(frames: 16, fill: 0.5f);
        var mixer = new LayerMusicMixer();
        mixer.Bind([a, b]);

        var baseline = mixer.OfflineMixFingerprint();
        mixer.SetFader(1, 0.7f);
        mixer.SetMute(0, true);
        mixer.SetSolo(1, true);
        Assert.Equal(baseline, mixer.OfflineMixFingerprint());

        mixer.SetBalance(1, 0.5f);
        Assert.NotEqual(baseline, mixer.OfflineMixFingerprint());
    }

    [Fact]
    public void MixRangeInterleaved_ReturnsNullWhenCancelled()
    {
        var a = MakeDoc(frames: 16, fill: 0.25f);
        var mixer = new LayerMusicMixer();
        mixer.Bind([a]);

        using var cts = new System.Threading.CancellationTokenSource();
        cts.Cancel();
        Assert.Null(mixer.MixRangeInterleaved(new WaveSelection(0, 16), cts.Token));
    }

    private static AudioDocument MakeDoc(int frames, float fill)
    {
        var interleaved = new float[frames * 2];
        Array.Fill(interleaved, fill);
        return new AudioDocument(interleaved, 48_000, 2, 16, AudioFileKind.Wave, sourcePath: null);
    }

    private static AudioDocument MakeRampDoc(int frames)
    {
        var interleaved = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var v = i / (float)frames;
            interleaved[i * 2] = v;
            interleaved[i * 2 + 1] = v;
        }

        return new AudioDocument(interleaved, 48_000, 2, 16, AudioFileKind.Wave, sourcePath: null);
    }

    [Fact]
    public void StepSolo_CyclesThroughSlotsAndClears_InBothDirections()
    {
        var a = MakeDoc(frames: 16, fill: 0.2f);
        var b = MakeDoc(frames: 16, fill: 0.4f);
        var c = MakeDoc(frames: 16, fill: 0.6f);
        var mixer = new LayerMusicMixer();
        mixer.Bind([a, b, c]);

        bool[] Solos()
        {
            var result = new bool[3];
            for (var i = 0; i < 3; i++)
            {
                Assert.True(mixer.TryGetSlot(i, out _, out _, out _, out _, out result[i]));
            }

            return result;
        }

        Assert.False(mixer.HasAnySolo);
        Assert.Equal([false, false, false], Solos());

        // 順方向: 解除 → 0 → 1 → 2 → 解除
        mixer.StepSolo(1);
        Assert.True(mixer.HasAnySolo);
        Assert.Equal([true, false, false], Solos());

        mixer.StepSolo(1);
        Assert.Equal([false, true, false], Solos());

        mixer.StepSolo(1);
        Assert.Equal([false, false, true], Solos());

        mixer.StepSolo(1);
        Assert.False(mixer.HasAnySolo);
        Assert.Equal([false, false, false], Solos());

        // 逆方向: 解除 → 2 → 1 → 0 → 解除
        mixer.StepSolo(-1);
        Assert.Equal([false, false, true], Solos());

        mixer.StepSolo(-1);
        Assert.Equal([false, true, false], Solos());

        mixer.StepSolo(-1);
        Assert.Equal([true, false, false], Solos());

        mixer.StepSolo(-1);
        Assert.Equal([false, false, false], Solos());

        // 全スロットソロ状態からは先頭（順）／末尾（逆）へ移る。
        mixer.SetSolo(0, true);
        mixer.SetSolo(1, true);
        mixer.SetSolo(2, true);
        mixer.StepSolo(1);
        Assert.Equal([true, false, false], Solos());

        mixer.ClearSolo();
        Assert.False(mixer.HasAnySolo);
        Assert.Equal([false, false, false], Solos());
    }

    private static AudioDocument MakeSineDoc(int frames, double frequencyHz, float amplitude)
    {
        var interleaved = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var v = amplitude * MathF.Sin((float)(2.0 * Math.PI * frequencyHz * i / 48_000.0));
            interleaved[i * 2] = v;
            interleaved[i * 2 + 1] = v;
        }

        return new AudioDocument(interleaved, 48_000, 2, 16, AudioFileKind.Wave, sourcePath: null);
    }

    private static float PeakAbs(ReadOnlySpan<float> buffer)
    {
        var peak = 0f;
        for (var i = 0; i < buffer.Length; i++)
        {
            var a = Math.Abs(buffer[i]);
            if (a > peak)
            {
                peak = a;
            }
        }

        return peak;
    }
}
