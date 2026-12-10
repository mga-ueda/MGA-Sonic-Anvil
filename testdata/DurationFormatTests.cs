using MgaSonicAnvil.Domain;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class DurationFormatTests
{
    [Theory]
    [InlineData("00:00.000", 0)]
    [InlineData("00:01.250", 1.25)]
    [InlineData("01:03.000", 63)]
    [InlineData("1:03.5", 63.5)]
    [InlineData("12.345", 12.345)]
    [InlineData("1:02:03.004", 3723.004)]
    public void TryParseDuration_AcceptsCommonForms(string text, double expected)
    {
        Assert.True(UiStrings.TryParseDuration(text, out var seconds));
        Assert.Equal(expected, seconds, 3);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("00:60.000")]
    [InlineData("-1.0")]
    public void TryParseDuration_RejectsInvalid(string text)
    {
        Assert.False(UiStrings.TryParseDuration(text, out _));
    }

    [Fact]
    public void FormatDuration_ThenParse_RoundTrips()
    {
        Assert.True(UiStrings.TryParseDuration(UiStrings.FormatDuration(125.5), out var seconds));
        Assert.Equal(125.5, seconds, 3);
    }

    [Fact]
    public void FormatDurationWithFrames_KeepsMinutesSeconds_UsesFramesAfterDecimal()
    {
        Assert.Equal("00:00.00", UiStrings.FormatDurationWithFrames(0, 30));
        Assert.Equal("00:01.00", UiStrings.FormatDurationWithFrames(1.0, 30));
        Assert.Equal("00:01.15", UiStrings.FormatDurationWithFrames(1.5, 30));
        Assert.Equal("00:01.29", UiStrings.FormatDurationWithFrames(1.999, 30));
        Assert.Equal("01:03.00", UiStrings.FormatDurationWithFrames(63, 30));
        Assert.Equal("00:01.12", UiStrings.FormatTimecodeWithFrames(48000 + 48000 / 2, 48000, 24));
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("48000", 48000)]
    [InlineData("1,000", 1000)]
    [InlineData("1_024", 1024)]
    public void TryParseSampleCount_AcceptsIntegers(string text, long expected)
    {
        Assert.True(UiStrings.TryParseSampleCount(text, out var samples));
        Assert.Equal(expected, samples);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("1,5")]
    [InlineData("-3")]
    public void TryParseSampleCount_RejectsInvalid(string text)
    {
        Assert.False(UiStrings.TryParseSampleCount(text, out _));
    }

    [Fact]
    public void TryParseStatusTime_PrefersSamplesThenDuration()
    {
        Assert.True(UiStrings.TryParseStatusTime("48000", 48000, preferSamples: true, out var samples));
        Assert.Equal(48000, samples);
        Assert.True(UiStrings.TryParseStatusTime("00:01.000", 48000, preferSamples: true, out var fromTime));
        Assert.Equal(48000, fromTime);
        Assert.True(UiStrings.TryParseStatusTime("48000", 48000, preferSamples: false, out var secondsAsTime));
        Assert.Equal(48000L * 48000, secondsAsTime);
    }

    [Fact]
    public void FormatStatusTime_SwitchesSamplesAndDuration()
    {
        Assert.Equal("48000", UiStrings.FormatStatusTime(48000, 48000, asSamples: true));
        Assert.Equal("00:01.000", UiStrings.FormatStatusTime(48000, 48000, asSamples: false));
    }

    [Fact]
    public void FormatSampleRate_UsesKiloHertz()
    {
        Assert.Equal("48kHz", UiStrings.FormatSampleRate(48000));
        Assert.Equal("44.1kHz", UiStrings.FormatSampleRate(44100));
        Assert.Equal("24bit", UiStrings.FormatBitDepth(24));
        Assert.Equal("32bit", UiStrings.FormatBitDepth(32));
        Assert.Equal("2ch", UiStrings.FormatChannels(2));
        Assert.Equal("192 kbps", UiStrings.FormatBitRate(192));
        Assert.Equal(string.Empty, UiStrings.FormatBitRate(0));
        Assert.Equal("8 Mbps", UiStrings.FormatVideoBitRate(8000));
        Assert.Equal("1.5 Mbps", UiStrings.FormatVideoBitRate(1500));
        Assert.Equal(string.Empty, UiStrings.FormatVideoBitRate(0));
        Assert.Equal("1920x1080", UiStrings.FormatVideoSize(1920, 1080));
        Assert.Equal(string.Empty, UiStrings.FormatVideoSize(0, 1080));
        Assert.Equal("30 fps", UiStrings.FormatFrameRate(30));
        Assert.Equal("29.97 fps", UiStrings.FormatFrameRate(29.97));
        Assert.Equal(string.Empty, UiStrings.FormatFrameRate(0));
    }

    [Fact]
    public void FormatPluginLatency_ShowsMilliseconds()
    {
        Assert.Equal("Latency 12.5ms", UiStrings.FormatPluginLatency(600, 48000));
        Assert.Equal("Latency 0.0ms", UiStrings.FormatPluginLatency(0, 48000));
        Assert.Equal("Latency 1.0ms", UiStrings.FormatPluginLatency(44, 44100));
    }

    [Fact]
    public void FormatFileBytes_ShowsMegaMebiAndBytes()
    {
        Assert.Equal("1.00 MB (0.95 MiB / 1,000,000 B)", UiStrings.FormatFileBytes(1_000_000));
        Assert.Equal("1.05 MB (1.00 MiB / 1,048,576 B)", UiStrings.FormatFileBytes(1024 * 1024));
    }

    [Fact]
    public void LabelVideoProxyUsage_UsesCompactSize()
    {
        Assert.Contains(UiStrings.FormatFileBytesCompact(0), UiStrings.LabelVideoProxyUsage(0));
        Assert.Contains(UiStrings.FormatFileBytesCompact(1_500_000), UiStrings.LabelVideoProxyUsage(1_500_000));
    }

    [Fact]
    public void FormatFileDate_CompactLocalStamp()
    {
        Assert.Equal(string.Empty, UiStrings.FormatFileDate(null));
        Assert.Equal(string.Empty, UiStrings.FormatFileDate(DateTime.MinValue));
        Assert.Equal(
            "2026/09/20 23:12",
            UiStrings.FormatFileDate(new DateTime(2026, 9, 20, 23, 12, 45)));
    }
}
