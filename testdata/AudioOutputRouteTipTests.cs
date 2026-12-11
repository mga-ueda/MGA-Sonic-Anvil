using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class AudioOutputRouteTipTests
{
    [Fact]
    public void Format_AsioUsesDriverName()
    {
        var preset = new SpeakerPreset
        {
            Id = "Stereo",
            AudioApi = "Asio",
            AudioDeviceId = "VoiceMeeter AUX",
        };

        Assert.Equal("ASIO - VoiceMeeter AUX", AudioOutputRouteTip.Format(preset, EmptyCache()));
    }

    [Fact]
    public void Format_WasapiResolvesFromCache()
    {
        var cache = new Dictionary<AudioOutputApi, IReadOnlyList<AudioOutputDeviceInfo>>
        {
            [AudioOutputApi.Wasapi] =
            [
                new(string.Empty, "Default"),
                new("{guid}", "Speakers (Realtek)"),
            ],
        };
        var preset = new SpeakerPreset
        {
            Id = "Stereo",
            AudioApi = "Wasapi",
            AudioDeviceId = "{guid}",
        };

        Assert.Equal("WASAPI - Speakers (Realtek)", AudioOutputRouteTip.Format(preset, cache));
    }

    [Fact]
    public void Format_WaveOutEmptyIdUsesFirstCachedDevice()
    {
        var cache = new Dictionary<AudioOutputApi, IReadOnlyList<AudioOutputDeviceInfo>>
        {
            [AudioOutputApi.WaveOut] =
            [
                new("-1", "Wave Mapper (Default)"),
                new("0", "Speakers"),
            ],
        };
        var preset = new SpeakerPreset
        {
            Id = "Stereo",
            AudioApi = "WaveOut",
            AudioDeviceId = string.Empty,
        };

        Assert.Equal("WaveOut - Wave Mapper (Default)", AudioOutputRouteTip.Format(preset, cache));
    }

    [Fact]
    public void ApiLabel_MatchesUiStrings()
    {
        Assert.Equal(UiStrings.LabelAudioApiAsio, AudioOutputRouteTip.ApiLabel(AudioOutputApi.Asio));
        Assert.Equal(UiStrings.LabelAudioApiWasapi, AudioOutputRouteTip.ApiLabel(AudioOutputApi.Wasapi));
        Assert.Equal(UiStrings.LabelAudioApiWaveOut, AudioOutputRouteTip.ApiLabel(AudioOutputApi.WaveOut));
    }

    private static Dictionary<AudioOutputApi, IReadOnlyList<AudioOutputDeviceInfo>> EmptyCache() =>
        new()
        {
            [AudioOutputApi.Asio] = [],
            [AudioOutputApi.Wasapi] = [],
            [AudioOutputApi.WaveOut] = [],
        };
}
