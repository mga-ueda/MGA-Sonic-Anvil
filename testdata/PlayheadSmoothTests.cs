using System.Diagnostics;
using MgaSonicAnvil.Audio;
using Xunit;

namespace MgaSonicAnvil.Tests;

public class PlayheadSmoothTests
{
    [Fact]
    public void AdvanceSmoothPlayhead_MovesOnVsyncBetweenAudioBuffers()
    {
        // 音声バッファが 50ms 空いても、UI は 16ms ごとに進む（バッファ周期に縛られない）。
        const int rate = 48_000;
        const double speed = 1;
        const long playEnd = rate * 60;
        var freq = Stopwatch.Frequency;
        var audioStamp = freq;
        long smoothRaw = -1;
        long smoothShown = -1;
        var smoothSpeed = 1d;

        // 音声が raw=0 を書いた直後
        var a = AudioPlayer.AdvanceSmoothPlayhead(
            0, audioStamp, speed, rate, playEnd, audioStamp,
            ref smoothRaw, ref smoothShown, ref smoothSpeed,
            extrapolate: true);
        Assert.Equal(0, a);

        // 16ms 後（まだ次バッファなし）
        var t16 = audioStamp + (long)(0.016 * freq);
        var b = AudioPlayer.AdvanceSmoothPlayhead(
            0, audioStamp, speed, rate, playEnd, t16,
            ref smoothRaw, ref smoothShown, ref smoothSpeed,
            extrapolate: true);
        Assert.InRange(b, (long)(0.015 * rate), (long)(0.017 * rate));

        // 32ms 後も同じ audioStamp（50ms バッファ待ち）
        var t32 = audioStamp + (long)(0.032 * freq);
        var c = AudioPlayer.AdvanceSmoothPlayhead(
            0, audioStamp, speed, rate, playEnd, t32,
            ref smoothRaw, ref smoothShown, ref smoothSpeed,
            extrapolate: true);
        Assert.True(c > b);
        Assert.InRange(c, (long)(0.031 * rate), (long)(0.033 * rate));

        // 50ms で生が追いつき、新しい audioStamp
        var raw50 = (long)(0.050 * rate);
        var stamp50 = audioStamp + (long)(0.050 * freq);
        var d = AudioPlayer.AdvanceSmoothPlayhead(
            raw50, stamp50, speed, rate, playEnd, stamp50,
            ref smoothRaw, ref smoothShown, ref smoothSpeed,
            extrapolate: true);
        Assert.True(d >= c, "new audio sample must not freeze the bar");
    }

    [Fact]
    public void AdvanceSmoothPlayhead_KeepsMovingAcrossBufferUpdates()
    {
        // 外挿が先行したあと生カーソルが遅れて来ても凍らないこと。
        const int rate = 48_000;
        const double speed = 1;
        const long playEnd = rate * 60;
        var freq = Stopwatch.Frequency;
        var audioStamp = freq;
        long smoothRaw = -1;
        long smoothShown = -1;
        var smoothSpeed = 1d;

        var a = AudioPlayer.AdvanceSmoothPlayhead(
            0, audioStamp, speed, rate, playEnd, audioStamp,
            ref smoothRaw, ref smoothShown, ref smoothSpeed,
            extrapolate: true);
        Assert.Equal(0, a);

        var t12 = audioStamp + (long)(0.012 * freq);
        var b = AudioPlayer.AdvanceSmoothPlayhead(
            0, audioStamp, speed, rate, playEnd, t12,
            ref smoothRaw, ref smoothShown, ref smoothSpeed,
            extrapolate: true);
        Assert.True(b > a, "should extrapolate between audio buffers");

        // 生は 10ms 相当、stamp も 10ms 時点（遅れて届いたバッファ）
        var rawLate = 0.010 * rate;
        var stampLate = audioStamp + (long)(0.010 * freq);
        var t16 = audioStamp + (long)(0.016 * freq);
        var c = AudioPlayer.AdvanceSmoothPlayhead(
            rawLate, stampLate, speed, rate, playEnd, t16,
            ref smoothRaw, ref smoothShown, ref smoothSpeed,
            extrapolate: true);
        Assert.True(c >= b, "must not freeze when late raw arrives");

        var t32 = audioStamp + (long)(0.032 * freq);
        var d = AudioPlayer.AdvanceSmoothPlayhead(
            rawLate, stampLate, speed, rate, playEnd, t32,
            ref smoothRaw, ref smoothShown, ref smoothSpeed,
            extrapolate: true);
        Assert.True(d > c, "must keep advancing after late raw update");
    }

    [Fact]
    public void AdvanceSmoothPlayhead_DiscontinuitySnapsImmediately()
    {
        const int rate = 48_000;
        long smoothRaw = 0;
        long smoothShown = 0;
        var smoothSpeed = 1d;
        var stamp = Stopwatch.Frequency;
        var jump = rate; // 1 秒先へシーク

        var shown = AudioPlayer.AdvanceSmoothPlayhead(
            jump, stamp + FreqMs(5), 1, rate, rate * 10, stamp + FreqMs(5),
            ref smoothRaw, ref smoothShown, ref smoothSpeed,
            extrapolate: true);
        Assert.Equal(jump, shown);
    }

    [Fact]
    public void AdvanceSmoothPlayhead_TapeScrubSoftRateChangeKeepsMoving()
    {
        const int rate = 48_000;
        const long playEnd = rate * 60;
        var freq = Stopwatch.Frequency;
        var audioStamp = freq;
        long smoothRaw = -1;
        long smoothShown = -1;
        var smoothSpeed = 1d;

        AudioPlayer.AdvanceSmoothPlayhead(
            0, audioStamp, 1, rate, playEnd, audioStamp,
            ref smoothRaw, ref smoothShown, ref smoothSpeed,
            extrapolate: true);

        var t10 = audioStamp + (long)(0.010 * freq);
        var mid = AudioPlayer.AdvanceSmoothPlayhead(
            0.008 * rate, audioStamp, 1, rate, playEnd, t10,
            ref smoothRaw, ref smoothShown, ref smoothSpeed,
            extrapolate: true);
        Assert.True(mid > 0);

        var t20 = audioStamp + (long)(0.020 * freq);
        var after = AudioPlayer.AdvanceSmoothPlayhead(
            0.008 * rate, audioStamp, 0.7, rate, playEnd, t20,
            ref smoothRaw, ref smoothShown, ref smoothSpeed,
            extrapolate: true);
        Assert.True(after >= mid, "soft rate change must not freeze or reverse");
        Assert.Equal(0.7, smoothSpeed);
    }

    [Fact]
    public void AdvanceSmoothPlayhead_WithoutExtrapolateSnapsToRaw()
    {
        const int rate = 48_000;
        long smoothRaw = 100;
        long smoothShown = 100;
        var smoothSpeed = 1d;
        var stamp = Stopwatch.Frequency;

        var shown = AudioPlayer.AdvanceSmoothPlayhead(
            500, stamp, 1, rate, rate * 10, stamp + FreqMs(20),
            ref smoothRaw, ref smoothShown, ref smoothSpeed,
            extrapolate: false);
        Assert.Equal(500, shown);
    }

    [Fact]
    public void AdvanceSmoothPlayhead_CapsExtrapolationAtEightyMs()
    {
        const int rate = 48_000;
        var stamp = Stopwatch.Frequency;
        long smoothRaw = -1;
        long smoothShown = -1;
        var smoothSpeed = 1d;

        // 200ms 経過しても 80ms 分まで
        var shown = AudioPlayer.AdvanceSmoothPlayhead(
            0, stamp, 1, rate, rate * 60, stamp + FreqMs(200),
            ref smoothRaw, ref smoothShown, ref smoothSpeed,
            extrapolate: true);
        Assert.Equal((long)(0.08 * rate), shown);
    }

    private static long FreqMs(int ms) =>
        (long)(ms / 1000d * Stopwatch.Frequency);
}
