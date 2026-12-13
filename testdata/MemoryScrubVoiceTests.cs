using MgaSonicAnvil.Audio;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class MemoryScrubVoiceTests
{
    [Fact]
    public void EdgeTaper_LeavesCenterFullAndEndsQuiet()
    {
        var stereo = new float[32];
        for (var i = 0; i < 16; i++)
        {
            stereo[i * 2] = 1f;
            stereo[i * 2 + 1] = 1f;
        }

        MemoryScrubVoice.ApplyEdgeTaper(stereo, 16, 4);
        Assert.True(stereo[0] < 0.2f);
        Assert.True(stereo[15 * 2] < 0.2f);
        Assert.Equal(1f, stereo[8 * 2], 3);
    }

    [Fact]
    public void CaptureThenRead_EmitsDocumentAudio()
    {
        var document = MakeSine(frames: 48000, rate: 48000);
        var voice = new MemoryScrubVoice();
        voice.Bind(document);
        voice.Capture(0);
        var dest = new float[2048];
        voice.Read(dest, 0, 1024, 1f);
        Assert.Contains(dest, sample => Math.Abs(sample) > 0.05f);
    }

    [Fact]
    public void CaptureInterleaved_EmitsCopiedGrain()
    {
        var rate = 48000;
        var frames = Math.Max(64, (int)Math.Round(MemoryScrubVoice.GrainSeconds * rate));
        var interleaved = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            interleaved[i * 2] = 0.5f;
            interleaved[i * 2 + 1] = -0.5f;
        }

        var voice = new MemoryScrubVoice();
        voice.CaptureInterleaved(interleaved, channels: 2, sampleRate: rate, frameCount: frames, timelineFrame: 24000);
        Array.Clear(interleaved); // 呼び出し元バッファを潰してもグレインは残る
        var dest = new float[2048];
        voice.Read(dest, 0, 1024, 1f);
        Assert.Contains(dest, sample => Math.Abs(sample) > 0.05f);
    }

    [Fact]
    public void HoldThenRelease_FadesWhenCaptureStops()
    {
        var document = MakeSine(frames: 48000, rate: 48000);
        var voice = new MemoryScrubVoice();
        voice.Bind(document);
        voice.Capture(0);

        var hold = (int)(MemoryScrubVoice.HoldSeconds * 48000) + 8;
        var first = new float[hold * 2];
        voice.Read(first, 0, hold, 1f);
        Assert.Contains(first, sample => Math.Abs(sample) > 0.05f);

        var release = (int)(MemoryScrubVoice.ReleaseSeconds * 48000) + 64;
        var tail = new float[release * 2];
        voice.Read(tail, 0, release, 1f);
        var last = Math.Abs(tail[^2]) + Math.Abs(tail[^1]);
        Assert.True(last < 0.02f);
    }

    [Fact]
    public void TinyMove_DoesNotRetriggerCapture()
    {
        var document = MakeSine(frames: 48000, rate: 48000);
        var voice = new MemoryScrubVoice();
        voice.Bind(document);
        voice.Capture(0);
        voice.Capture(100);
        var dest = new float[2048];
        voice.Read(dest, 0, 1024, 1f);
        Assert.Contains(dest, sample => Math.Abs(sample) > 0.05f);
    }

    [Fact]
    public void SwitchingToScrub_ChasesTargetInsteadOfPlaybackCursor()
    {
        var document = MakeSine(frames: 8000, rate: 48000);
        var provider = new PlaybackSampleProvider();
        provider.Bind(document, 0, null, loop: false);
        var buffer = new float[512];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        var afterPlay = provider.CursorFrame;
        Assert.True(afterPlay > 0);

        provider.SetScrubbing(true);
        provider.CaptureScrub(document, afterPlay);
        Assert.Equal(afterPlay, provider.ScrubTargetFrame);
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.Equal(afterPlay, provider.CursorFrame);
        Assert.False(provider.Ended);
        Assert.True(provider.UsesTapeScrub);
    }

    [Fact]
    public void SetScrubbingAgain_KeepsTapeChaseAudible()
    {
        var document = MakeSine(frames: 8000, rate: 48000);
        var provider = new PlaybackSampleProvider();
        provider.Bind(document, 0, null, loop: false);
        provider.SetScrubbing(true);
        provider.CaptureScrub(document, 0);
        provider.CaptureScrub(document, 4000);
        var first = new float[512];
        Assert.Equal(first.Length, provider.Read(first, 0, first.Length));
        Assert.Contains(first, sample => Math.Abs(sample) > 0.01f);

        provider.SetScrubbing(true);
        var second = new float[512];
        Assert.Equal(second.Length, provider.Read(second, 0, second.Length));
        Assert.Contains(second, sample => Math.Abs(sample) > 0.01f);
    }

    [Fact]
    public void PlaybackProvider_TapeScrubFillsBufferWithoutEnding()
    {
        var document = MakeSine(frames: 8000, rate: 48000);
        var provider = new PlaybackSampleProvider();
        provider.Bind(document, 0, null, loop: false);
        provider.SetScrubbing(true);
        provider.CaptureScrub(document, 0);
        provider.CaptureScrub(document, 4000);
        var buffer = new float[512];
        var written = provider.Read(buffer, 0, buffer.Length);
        Assert.Equal(buffer.Length, written);
        Assert.False(provider.Ended);
        Assert.Contains(buffer, sample => Math.Abs(sample) > 0.01f);
    }

    [Fact]
    public void TapeScrub_ForwardChase_AdvancesTowardTargetWithoutJump()
    {
        var rate = 48000;
        var document = MakeSine(frames: rate * 2, rate: rate);
        var provider = new PlaybackSampleProvider();
        provider.Bind(document, 0, null, loop: false);
        provider.SetScrubbing(true);
        provider.CaptureScrub(document, 0);
        provider.CaptureScrub(document, rate); // 1 秒先。ヘッドは飛ばさず追従する。
        Assert.Equal(rate, provider.ScrubTargetFrame);
        Assert.Equal(0, provider.CursorFrame);

        var buffer = new float[rate / 2]; // 0.5 秒分（上限 4x なら最大 2 秒分進むが頭打ち追従）
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.True(provider.CursorFrame > 0);
        Assert.True(provider.CursorFrame < rate, "should not jump to target in one buffer");
        Assert.Contains(buffer, sample => Math.Abs(sample) > 0.01f);
        Assert.False(provider.Ended);
    }

    [Fact]
    public void TapeScrub_ReverseChase_MovesBackwardTowardTarget()
    {
        var rate = 48000;
        var document = MakeSine(frames: rate * 2, rate: rate);
        var provider = new PlaybackSampleProvider();
        provider.Bind(document, rate, null, loop: false);
        provider.SetScrubbing(true);
        provider.CaptureScrub(document, rate);
        provider.CaptureScrub(document, rate / 4);
        Assert.Equal(rate / 4, provider.ScrubTargetFrame);

        var before = provider.CursorFrame;
        var buffer = new float[2048]; // 短く読み、目標へ飛ばずに後退することだけ見る
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.True(provider.CursorFrame < before);
        Assert.True(provider.CursorFrame > rate / 4, "should not jump to target in one short buffer");
        Assert.Contains(buffer, sample => Math.Abs(sample) > 0.01f);
    }

    [Fact]
    public void TapeScrub_SettlesWhenCaughtUp()
    {
        var rate = 48000;
        var document = MakeSine(frames: rate * 2, rate: rate);
        var provider = new PlaybackSampleProvider();
        // 等速上限だと減速区間で指数的に近づくため、表示幅を短くしてすぐ settle させる。
        provider.SetScrubViewSpan(rate / 50);
        provider.Bind(document, 0, null, loop: false);
        provider.SetScrubbing(true);
        provider.CaptureScrub(document, 0);
        provider.CaptureScrub(document, 2400);

        var buffer = new float[rate];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.Equal(2400, provider.CursorFrame);
        Assert.True(Math.Abs(provider.ScrubTapeRate) < 0.05, $"rate={provider.ScrubTapeRate}");

        // 追いつき後は無音（リリース完了後）。
        Array.Fill(buffer, 0.5f);
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.True(Array.TrueForAll(buffer, sample => sample == 0f));
    }

    [Fact]
    public void TapeScrub_Settle_FadesHeldSampleInsteadOfHardCut()
    {
        // ちょうど追いついた瞬間に無音へ落とすとプチるので、停止位置をホールドしてフェードする。
        Assert.True(PlaybackSampleProvider.ScrubTapeSettleReleaseSeconds >= 0.02);
        Assert.True(PlaybackSampleProvider.ScrubTapeSettleReleaseSeconds <= 0.08);

        var rate = 48000;
        var document = MakeSine(frames: rate * 2, rate: rate, amplitude: 0.8f);
        var provider = new PlaybackSampleProvider();
        provider.SetScrubViewSpan(rate / 50);
        provider.Bind(document, 0, null, loop: false);
        provider.SetScrubbing(true);
        provider.CaptureScrub(document, 0);
        provider.CaptureScrub(document, 2400);

        // 到達をまたぐチャンクを取り、到達直後が「大音量→即 0」になっていないことだけ見る。
        var chunk = new float[512];
        float[]? crossing = null;
        for (var n = 0; n < 200 && crossing is null; n++)
        {
            var before = provider.CursorFrame;
            Assert.Equal(chunk.Length, provider.Read(chunk, 0, chunk.Length));
            if (before < 2400 && provider.CursorFrame >= 2400)
            {
                crossing = (float[])chunk.Clone();
            }
        }

        Assert.NotNull(crossing);
        Assert.Equal(2400, provider.CursorFrame);

        var maxStep = 0f;
        for (var i = 2; i < crossing!.Length; i += 2)
        {
            maxStep = Math.Max(maxStep, Math.Abs(crossing[i] - crossing[i - 2]));
        }

        // SoftClip＋正弦の連続変化より明らかに大きい硬断ち（≈フルスケール落ち）を禁止。
        Assert.True(maxStep < 1.25f, $"maxStep={maxStep}");

        // リリース残りを吸い出してから、無音になっていること。
        var drain = new float[Math.Max(256, (int)(rate * PlaybackSampleProvider.ScrubTapeSettleReleaseSeconds) + 64) * 2];
        Assert.Equal(drain.Length, provider.Read(drain, 0, drain.Length));
        var quiet = new float[rate / 4];
        Array.Fill(quiet, 0.5f);
        Assert.Equal(quiet.Length, provider.Read(quiet, 0, quiet.Length));
        Assert.True(Array.TrueForAll(quiet, sample => sample == 0f));
    }

    [Fact]
    public void TapeScrubIdleGate_OnlyTrueWhenCaughtUpSilentAndStopped()
    {
        // 目標へ追いつき＆無音（rate≈0・ヘッド停止）のときだけ解析／メーター Tick を止める。
        Assert.True(LibraryPlayerMode.IsTapeScrubIdle(
            scrubbing: true, playheadMoving: false, scrubTapeRate: 0,
            cursorFrame: 100, targetFrame: 100));

        // Capture 直後：rate はまだ 0 でも目標未到達なら止めない（購読の付け外し連打を防ぐ）。
        Assert.False(LibraryPlayerMode.IsTapeScrubIdle(
            scrubbing: true, playheadMoving: false, scrubTapeRate: 0,
            cursorFrame: 100, targetFrame: 500));

        // 追従中（ヘッドが動いている）は止めない。
        Assert.False(LibraryPlayerMode.IsTapeScrubIdle(
            scrubbing: true, playheadMoving: true, scrubTapeRate: 0,
            cursorFrame: 100, targetFrame: 100));

        // レートが出ているなら、表示フレームが同じ瞬間でも止めない。
        Assert.False(LibraryPlayerMode.IsTapeScrubIdle(
            scrubbing: true, playheadMoving: false, scrubTapeRate: 1.5,
            cursorFrame: 100, targetFrame: 100));

        Assert.False(LibraryPlayerMode.IsTapeScrubIdle(
            scrubbing: false, playheadMoving: false, scrubTapeRate: 0,
            cursorFrame: 100, targetFrame: 100));
    }

    [Fact]
    public void TapeScrubIdleGate_FollowsAudioRate_ChaseThenCatchUp()
    {
        var rate = 48000;
        var document = MakeSine(frames: rate * 2, rate: rate);
        var provider = new PlaybackSampleProvider();
        provider.SetScrubViewSpan(rate / 50);
        provider.Bind(document, 0, null, loop: false);
        provider.SetScrubbing(true);
        provider.CaptureScrub(document, 0);
        provider.CaptureScrub(document, 2400);

        // 追従中（まだ目標へ到達していない短い読み）はゲートを閉じない。
        var chase = new float[256];
        Assert.Equal(chase.Length, provider.Read(chase, 0, chase.Length));
        Assert.False(LibraryPlayerMode.IsTapeScrubIdle(
            scrubbing: true,
            playheadMoving: false,
            scrubTapeRate: provider.ScrubTapeRate,
            cursorFrame: provider.CursorFrame,
            targetFrame: provider.ScrubTargetFrame));

        // 追いつくまで十分読むと rate≈0・cursor==target。ゲートが開く。
        var settle = new float[rate];
        Assert.Equal(settle.Length, provider.Read(settle, 0, settle.Length));
        Assert.Equal(2400, provider.CursorFrame);
        Assert.Equal(2400, provider.ScrubTargetFrame);
        Assert.True(LibraryPlayerMode.IsTapeScrubIdle(
            scrubbing: true,
            playheadMoving: false,
            scrubTapeRate: provider.ScrubTapeRate,
            cursorFrame: provider.CursorFrame,
            targetFrame: provider.ScrubTargetFrame));
    }

    [Fact]
    public void TapeScrub_NarrowViewSpan_IsMoreResponsiveForSmallLag()
    {
        // 拡大（狭い表示幅）では同じ遅れでも減速区間が短く、速度が出やすい。
        var rate = 48000;
        var document = MakeSine(frames: rate * 2, rate: rate);
        var lag = rate / 20; // 0.05s

        var narrow = new PlaybackSampleProvider();
        narrow.SetScrubViewSpan(rate / 10); // 0.1s 表示 → 減速 0.05s
        narrow.Bind(document, 0, null, loop: false);
        narrow.SetScrubbing(true);
        narrow.CaptureScrub(document, 0);
        narrow.CaptureScrub(document, lag);
        var buffer = new float[1024]; // 短く読み、追いつく前の速さ差を見る
        Assert.Equal(buffer.Length, narrow.Read(buffer, 0, buffer.Length));

        var wide = new PlaybackSampleProvider();
        wide.SetScrubViewSpan(rate * 2); // 広い表示 → 減速は上限 0.25s
        wide.Bind(document, 0, null, loop: false);
        wide.SetScrubbing(true);
        wide.CaptureScrub(document, 0);
        wide.CaptureScrub(document, lag);
        Assert.Equal(buffer.Length, wide.Read(buffer, 0, buffer.Length));

        Assert.True(
            narrow.CursorFrame > wide.CursorFrame,
            $"narrowCursor={narrow.CursorFrame}, wideCursor={wide.CursorFrame}, narrowRate={narrow.ScrubTapeRate}, wideRate={wide.ScrubTapeRate}");
    }

    [Fact]
    public void TapeScrub_FarTarget_CapsRateAndDoesNotTeleport()
    {
        var rate = 48000;
        var document = MakeSine(frames: rate * 4, rate: rate);
        var provider = new PlaybackSampleProvider();
        provider.Bind(document, 0, null, loop: false);
        provider.SetScrubbing(true);
        provider.CaptureScrub(document, 0);
        provider.CaptureScrub(document, rate * 2); // 2 秒先

        // レート平滑があるので、しばらく読んで上限付近まで上げる。
        var buffer = new float[rate / 4];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.True(provider.CursorFrame > 0);
        Assert.True(provider.CursorFrame < rate * 2);
        Assert.True(
            Math.Abs(provider.ScrubTapeRate) <= PlaybackSampleProvider.ScrubTapeMaxRate + 0.01,
            $"rate={provider.ScrubTapeRate}");
        Assert.True(
            provider.ScrubTapeRate > PlaybackSampleProvider.ScrubTapeMaxRate * 0.5,
            $"should approach cap, rate={provider.ScrubTapeRate}");
        Assert.Contains(buffer, sample => Math.Abs(sample) > 0.01f);
    }

    [Fact]
    public void TapeScrub_DirectionReverse_KeepsFiniteAudioAndTurnsAround()
    {
        // 正方向で追従中に目標を後ろへ飛ばすと向きが反転する。
        // クロスフェードでプチを隠すので、出力は有限のまま、ヘッドも後退へ転じる。
        Assert.True(
            PlaybackSampleProvider.ScrubTapeDirCrossfadeSeconds
            >= PlaybackSampleProvider.ScrubTapeRateSmoothSeconds);
        Assert.True(PlaybackSampleProvider.ScrubTapeDirCrossfadeSeconds <= 0.15);
        Assert.True(
            PlaybackSampleProvider.ScrubTapeDirCrossfadeMinSeconds
            < PlaybackSampleProvider.ScrubTapeDirCrossfadeSeconds);
        Assert.True(PlaybackSampleProvider.ScrubTapeArriveDuckSeconds >= 0.02);
        Assert.True(PlaybackSampleProvider.ScrubTapeDeclickMaxStep > 0.1f);
        Assert.True(PlaybackSampleProvider.ScrubTapeDeclickMaxStep < 0.5f);

        var rate = 48000;
        var document = MakeSine(frames: rate * 4, rate: rate, amplitude: 0.5f);
        var provider = new PlaybackSampleProvider();
        provider.Bind(document, 0, null, loop: false);
        provider.SetScrubbing(true);
        provider.CaptureScrub(document, 0);
        provider.CaptureScrub(document, rate * 2);

        var chase = new float[rate / 5];
        Assert.Equal(chase.Length, provider.Read(chase, 0, chase.Length));
        Assert.True(provider.ScrubTapeRate > 0.2, $"rate={provider.ScrubTapeRate}");
        var peakBefore = provider.CursorFrame;
        Assert.True(peakBefore > 0);

        provider.CaptureScrub(document, 0); // ヘッドより後ろ → 逆再生へ
        Assert.Equal(0, provider.ScrubTargetFrame);
        // 向き反転のレート平滑（~80ms）＋後退が観測できるまで長めに読む。
        var reverse = new float[rate];
        Assert.Equal(reverse.Length, provider.Read(reverse, 0, reverse.Length));
        Assert.True(
            provider.CursorFrame < peakBefore,
            $"cursor={provider.CursorFrame}, peak={peakBefore}, rate={provider.ScrubTapeRate}, target={provider.ScrubTargetFrame}");
        Assert.True(provider.ScrubTapeRate < 0, $"rate={provider.ScrubTapeRate}");
        Assert.DoesNotContain(reverse, sample => float.IsNaN(sample) || float.IsInfinity(sample));
        Assert.Contains(reverse, sample => Math.Abs(sample) > 0.01f);

        // 隣接サンプルの段差がフルスケール級のクリックにならないこと。
        var maxDelta = 0f;
        for (var i = 2; i < reverse.Length; i += 2)
        {
            maxDelta = Math.Max(maxDelta, Math.Abs(reverse[i] - reverse[i - 2]));
        }

        Assert.True(maxDelta < 1.5f, $"maxDelta={maxDelta}");
    }

    [Fact]
    public void TapeScrub_DirCrossfade_ShortensForShortScrubRange()
    {
        // 下限はレート平滑より短い折衷（〜48ms）。24ms まで落とすと折返し露出でプチりやすい。
        Assert.InRange(
            PlaybackSampleProvider.ScrubTapeDirCrossfadeMinSeconds,
            0.04,
            0.05);
        Assert.True(
            PlaybackSampleProvider.ScrubTapeDirCrossfadeMinSeconds
            < PlaybackSampleProvider.ScrubTapeRateSmoothSeconds);

        // 実スクラブ範囲 100ms → xfade も 100ms（上限 120ms 未満、下限以上）。
        var shortXfade = PlaybackSampleProvider.ResolveScrubTapeDirCrossfadeSeconds(0.1);
        Assert.Equal(0.1, shortXfade, 9);
        Assert.True(shortXfade < PlaybackSampleProvider.ScrubTapeDirCrossfadeSeconds);

        // 実スクラブ範囲 200ms → 上限 120ms。
        var midXfade = PlaybackSampleProvider.ResolveScrubTapeDirCrossfadeSeconds(0.2);
        Assert.Equal(PlaybackSampleProvider.ScrubTapeDirCrossfadeSeconds, midXfade, 9);

        // 未計測（0）は縮めず上限。
        Assert.Equal(
            PlaybackSampleProvider.ScrubTapeDirCrossfadeSeconds,
            PlaybackSampleProvider.ResolveScrubTapeDirCrossfadeSeconds(0),
            9);

        // 下限未満の範囲でも下限は守る。
        var underMin = PlaybackSampleProvider.ResolveScrubTapeDirCrossfadeSeconds(0.03);
        Assert.Equal(PlaybackSampleProvider.ScrubTapeDirCrossfadeMinSeconds, underMin, 9);
        var tiny = PlaybackSampleProvider.ResolveScrubTapeDirCrossfadeSeconds(0.01);
        Assert.Equal(PlaybackSampleProvider.ScrubTapeDirCrossfadeMinSeconds, tiny, 9);
    }

    [Fact]
    public void TapeScrub_TracksActualScrubRangeSeconds()
    {
        var rate = 48000;
        var document = MakeSine(frames: rate * 2, rate: rate);
        var provider = new PlaybackSampleProvider();
        // 表示は広くても、触った範囲だけがスクラブ範囲になる。
        provider.SetScrubViewSpan(rate * 4);
        provider.Bind(document, 0, null, loop: false);
        provider.SetScrubbing(true);
        provider.CaptureScrub(document, rate / 2);
        provider.CaptureScrub(document, rate / 2 + rate / 10); // +100ms

        Assert.InRange(provider.ScrubRangeSeconds, 0.09, 0.11);
        var xfade = PlaybackSampleProvider.ResolveScrubTapeDirCrossfadeSeconds(provider.ScrubRangeSeconds);
        Assert.InRange(xfade, 0.09, 0.11);
    }

    [Fact]
    public void TapeScrub_BoostConstants_CapAtTwelveDb()
    {
        Assert.Equal(12, PlaybackSampleProvider.ScrubBoostMaxDb);
        Assert.True(PlaybackSampleProvider.ScrubBoostFullRate > PlaybackSampleProvider.ScrubBoostSlowRate);
        Assert.True(PlaybackSampleProvider.ScrubBoostTargetPeakDb < -6);
    }

    [Fact]
    public void TapeScrub_QuietSlow_BoostsLevel()
    {
        // 小振幅＋減速区間内の短い遅れ → 低速かつ小音量なのでメイクアップがかかる。
        var rate = 48000;
        var document = MakeSine(frames: rate * 2, rate: rate, amplitude: 0.02f); // ≈ -34 dBFS
        var provider = new PlaybackSampleProvider();
        provider.SetScrubViewSpan(rate); // 広い表示 → 減速が長く、小さな遅れでも低速
        provider.Bind(document, 0, null, loop: false);
        provider.SetScrubbing(true);
        provider.CaptureScrub(document, 0);
        provider.CaptureScrub(document, rate / 20); // 50 ms 先

        var buffer = new float[rate / 10];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.True(
            Math.Abs(provider.ScrubTapeRate) < PlaybackSampleProvider.ScrubBoostFullRate,
            $"rate={provider.ScrubTapeRate}");
        Assert.True(
            provider.ScrubBoostLinear > 1.5f,
            $"boost={provider.ScrubBoostLinear}");
        var maxLinear = (float)Math.Pow(10, PlaybackSampleProvider.ScrubBoostMaxDb / 20.0);
        Assert.True(
            provider.ScrubBoostLinear <= maxLinear + 0.02f,
            $"boost={provider.ScrubBoostLinear}, max={maxLinear}");
        Assert.Contains(buffer, sample => Math.Abs(sample) > 0.01f);
    }

    [Fact]
    public void TapeScrub_LoudNearFullRate_DoesNotBoost()
    {
        // 大きい音をほぼ等速で追従しているときはブーストしない。
        var rate = 48000;
        var document = MakeSine(frames: rate * 4, rate: rate, amplitude: 0.5f);
        var provider = new PlaybackSampleProvider();
        provider.Bind(document, 0, null, loop: false);
        provider.SetScrubbing(true);
        provider.CaptureScrub(document, 0);
        provider.CaptureScrub(document, rate * 2);

        var buffer = new float[rate / 2];
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.True(
            provider.ScrubTapeRate > PlaybackSampleProvider.ScrubBoostFullRate * 0.95,
            $"rate={provider.ScrubTapeRate}");
        Assert.True(
            provider.ScrubBoostLinear < 1.05f,
            $"boost={provider.ScrubBoostLinear}");
    }

    [Fact]
    public void TapeScrub_SurroundClearsResidualChannels()
    {
        var frames = 48000;
        var samples = new float[frames * 6];
        for (var i = 0; i < frames; i++)
        {
            var s = MathF.Sin(2 * MathF.PI * 440f * i / 48000f);
            for (var ch = 0; ch < 6; ch++)
            {
                samples[i * 6 + ch] = s;
            }
        }

        var document = new AudioDocument(samples, 48000, 6, 24, AudioFileKind.Wave, null);
        var provider = new PlaybackSampleProvider();
        provider.ConfigureOutput(8, null);
        provider.Bind(document, 0, null, loop: false);
        provider.SetScrubbing(true);
        provider.CaptureScrub(document, 0);
        provider.CaptureScrub(document, frames / 2);

        // 再利用バッファの 0.7 残骸が残らないこと（先にクリアしてから書く）。
        var buffer = new float[8 * 256];
        Array.Fill(buffer, 0.7f);
        Assert.Equal(buffer.Length, provider.Read(buffer, 0, buffer.Length));
        Assert.False(Array.TrueForAll(buffer, sample => sample == 0.7f));
        Assert.Contains(buffer, sample => Math.Abs(sample) > 0.01f && sample != 0.7f);
    }

    [Fact]
    public void PlaybackStoppedDuringScrub_IsIgnored()
    {
        Assert.True(AudioPlayer.ShouldIgnorePlaybackStopped(suppress: false, playing: true, scrubbing: true));
        Assert.True(AudioPlayer.ShouldIgnorePlaybackStopped(suppress: true, playing: true, scrubbing: false));
        Assert.True(AudioPlayer.ShouldIgnorePlaybackStopped(suppress: false, playing: false, scrubbing: false));
        Assert.False(AudioPlayer.ShouldIgnorePlaybackStopped(suppress: false, playing: true, scrubbing: false));
    }

    [Fact]
    public void StalePlaybackStopped_FromOldOutput_IsIgnored()
    {
        var current = new object();
        var stale = new object();
        Assert.True(AudioPlayer.ShouldIgnoreStalePlaybackStopped(stale, current));
        Assert.True(AudioPlayer.ShouldIgnoreStalePlaybackStopped(stale, null));
        Assert.False(AudioPlayer.ShouldIgnoreStalePlaybackStopped(current, current));
    }

    [Fact]
    public void PlayedWaveOutput_IsRecreatedBeforeNextTrack()
    {
        // 初期化直後で未再生のデバイスはそのまま使う（作り直さない）。
        Assert.False(AudioPlayer.ShouldRecreateOutputBeforePlay(
            isAsio: false, discardQueued: false, stopped: true, outputStarted: false));

        // 一度でも鳴らしたデバイスは、曲末で自己停止していても作り直して
        // 前の曲の先読み（曲頭へのバッファ漏れ）を捨てる。本バグの核心。
        Assert.True(AudioPlayer.ShouldRecreateOutputBeforePlay(
            isAsio: false, discardQueued: false, stopped: true, outputStarted: true));

        // Stop／Pause／Seek 済み（破棄要求）や、まだ再生中のデバイスも作り直す。
        Assert.True(AudioPlayer.ShouldRecreateOutputBeforePlay(
            isAsio: false, discardQueued: true, stopped: true, outputStarted: false));
        Assert.True(AudioPlayer.ShouldRecreateOutputBeforePlay(
            isAsio: false, discardQueued: false, stopped: false, outputStarted: false));

        // ASIO はデバイスを止めず無音ゲートで洗い流すので、決して作り直さない。
        Assert.False(AudioPlayer.ShouldRecreateOutputBeforePlay(
            isAsio: true, discardQueued: true, stopped: false, outputStarted: true));
    }

    [Fact]
    public void WaveOutWasapi_DoesNotReportProviderEndedOnSourceEof()
    {
        // ソース読了だけでは UI 終了しない。即 Stop すると短尺キューが消える。
        Assert.False(AudioPlayer.ShouldReportProviderEnded(
            playing: true,
            scrubbing: false,
            isAsio: false,
            providerEnded: true,
            asioHasReachedEnd: false,
            asioEndArmed: false));
    }

    [Fact]
    public void Asio_ReportsProviderEndedOnSourceEofOrArmedDeviceEnd()
    {
        Assert.True(AudioPlayer.ShouldReportProviderEnded(
            playing: true,
            scrubbing: false,
            isAsio: true,
            providerEnded: true,
            asioHasReachedEnd: false,
            asioEndArmed: false));

        Assert.False(AudioPlayer.ShouldReportProviderEnded(
            playing: true,
            scrubbing: false,
            isAsio: true,
            providerEnded: false,
            asioHasReachedEnd: false,
            asioEndArmed: true));

        Assert.True(AudioPlayer.ShouldReportProviderEnded(
            playing: true,
            scrubbing: false,
            isAsio: true,
            providerEnded: false,
            asioHasReachedEnd: true,
            asioEndArmed: true));

        Assert.False(AudioPlayer.ShouldReportProviderEnded(
            playing: true,
            scrubbing: false,
            isAsio: true,
            providerEnded: false,
            asioHasReachedEnd: true,
            asioEndArmed: false));

        Assert.False(AudioPlayer.ShouldReportProviderEnded(
            playing: false,
            scrubbing: false,
            isAsio: true,
            providerEnded: true,
            asioHasReachedEnd: true,
            asioEndArmed: true));
    }

    private static AudioDocument MakeSine(int frames, int rate, float amplitude = 1f)
    {
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var s = amplitude * MathF.Sin(2 * MathF.PI * 440f * i / rate);
            samples[i * 2] = s;
            samples[i * 2 + 1] = s;
        }

        return new AudioDocument(samples, rate, 2, 24, AudioFileKind.Wave, null);
    }
}
