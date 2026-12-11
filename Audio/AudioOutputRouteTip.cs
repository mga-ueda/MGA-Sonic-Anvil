using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.Audio;

/// <summary>ステータスバー等向け。「ASIO - VoiceMeeter AUX」形式の出力経路表示。</summary>
internal static class AudioOutputRouteTip
{
    public static string Format(
        SpeakerPreset preset,
        IDictionary<AudioOutputApi, IReadOnlyList<AudioOutputDeviceInfo>>? deviceCache = null) =>
        Format(preset.ToAudioOutputSettings(), deviceCache);

    public static string Format(
        AudioOutputSettings settings,
        IDictionary<AudioOutputApi, IReadOnlyList<AudioOutputDeviceInfo>>? deviceCache = null)
    {
        var api = ApiLabel(settings.Api);
        var device = ResolveDeviceName(settings.Api, settings.DeviceId, deviceCache);
        return string.IsNullOrWhiteSpace(device) ? api : api + " - " + device;
    }

    public static string ApiLabel(AudioOutputApi api) => api switch
    {
        AudioOutputApi.Wasapi => UiStrings.LabelAudioApiWasapi,
        AudioOutputApi.Asio => UiStrings.LabelAudioApiAsio,
        _ => UiStrings.LabelAudioApiWaveOut,
    };

    public static string ResolveDeviceName(
        AudioOutputApi api,
        string? deviceId,
        IDictionary<AudioOutputApi, IReadOnlyList<AudioOutputDeviceInfo>>? deviceCache = null)
    {
        var devices = Devices(api, deviceCache);
        var id = deviceId ?? string.Empty;
        foreach (var device in devices)
        {
            if (string.Equals(device.Id, id, StringComparison.OrdinalIgnoreCase))
            {
                return device.DisplayName;
            }
        }

        // WaveOut の空 Id は Wave Mapper（列挙先頭の "-1"）。
        if (string.IsNullOrWhiteSpace(id) && devices.Count > 0)
        {
            return devices[0].DisplayName;
        }

        // ASIO は Id がドライバ名そのもの。列挙に無くてもそのまま出す。
        if (!string.IsNullOrWhiteSpace(id))
        {
            return id.Trim();
        }

        return string.Empty;
    }

    private static IReadOnlyList<AudioOutputDeviceInfo> Devices(
        AudioOutputApi api,
        IDictionary<AudioOutputApi, IReadOnlyList<AudioOutputDeviceInfo>>? deviceCache)
    {
        if (deviceCache is not null && deviceCache.TryGetValue(api, out var cached))
        {
            return cached;
        }

        IReadOnlyList<AudioOutputDeviceInfo> list;
        try
        {
            list = AudioOutputFactory.EnumerateDevices(api);
        }
        catch
        {
            list = [];
        }

        deviceCache?.Add(api, list);
        return list;
    }
}
