using MgaSonicAnvil.Audio;

namespace MgaSonicAnvil.Config;

/// <summary>チャンネル変換のミックス行列を名前付きで覚えるプリセット。</summary>
internal sealed class ChannelConvertPreset
{
    public const string SystemIdPrefix = "sys:";

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public int SourceChannels { get; set; } = 2;

    public int DestChannels { get; set; } = 2;

    public float[] Gains { get; set; } = [];

    public bool IsSystem =>
        Id.StartsWith(SystemIdPrefix, StringComparison.OrdinalIgnoreCase);

    public ChannelConvertPreset Clone() =>
        new()
        {
            Id = Id,
            Name = Name ?? string.Empty,
            SourceChannels = SourceChannels,
            DestChannels = DestChannels,
            Gains = Gains is { Length: > 0 } ? (float[])Gains.Clone() : [],
        };

    public ChannelMixMatrix ToMatrix() =>
        new(SourceChannels, DestChannels, Gains);

    /// <summary>
    /// システムプリセットは現在のソース・ラベルで行列を組み直す（配置の Ch 順に依存しない）。
    /// ユーザープリセットは保存済みゲインをそのまま使う。
    /// </summary>
    public ChannelMixMatrix ResolveMatrix(int sourceChannels, IReadOnlyList<string>? sourceLabels)
    {
        sourceChannels = Math.Clamp(sourceChannels < 1 ? 1 : sourceChannels, 1, ChannelLayout.MaxChannels);
        if (!IsSystem)
        {
            return ToMatrix().Resize(sourceChannels, DestChannels);
        }

        var matrix = Id switch
        {
            SystemIdPrefix + "stereo-mono" => ChannelMixMatrix.StereoToMono(sourceLabels),
            SystemIdPrefix + "stereo-mono-l" => ChannelMixMatrix.StereoToMonoLeftOnly(sourceLabels),
            SystemIdPrefix + "stereo-mono-r" => ChannelMixMatrix.StereoToMonoRightOnly(sourceLabels),
            SystemIdPrefix + "mono-stereo" => ChannelMixMatrix.MonoToStereo(),
            SystemIdPrefix + "51-stereo" => ChannelMixMatrix.Surround51ToStereo(sourceLabels),
            _ => ToMatrix(),
        };
        return matrix.Resize(sourceChannels, matrix.DestChannels);
    }

    public static ChannelConvertPreset Create(
        string name,
        ChannelMixMatrix matrix,
        string? id = null) =>
        new()
        {
            Id = string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString("N") : id!,
            Name = (name ?? string.Empty).Trim(),
            SourceChannels = matrix.SourceChannels,
            DestChannels = matrix.DestChannels,
            Gains = (float[])matrix.Gains.Clone(),
        };

    public static ChannelConvertPreset[] NormalizeList(IEnumerable<ChannelConvertPreset>? presets)
    {
        if (presets is null)
        {
            return [];
        }

        var list = new List<ChannelConvertPreset>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var preset in presets)
        {
            if (preset is null || string.IsNullOrWhiteSpace(preset.Name) || preset.IsSystem)
            {
                continue;
            }

            var clone = preset.Clone();
            if (string.IsNullOrWhiteSpace(clone.Id) || !seen.Add(clone.Id))
            {
                clone.Id = Guid.NewGuid().ToString("N");
                seen.Add(clone.Id);
            }

            clone.Name = clone.Name.Trim();
            clone.SourceChannels = Math.Clamp(clone.SourceChannels < 1 ? 1 : clone.SourceChannels, 1, ChannelLayout.MaxChannels);
            clone.DestChannels = Math.Clamp(clone.DestChannels < 1 ? 1 : clone.DestChannels, 1, ChannelLayout.MaxChannels);
            var expected = clone.SourceChannels * clone.DestChannels;
            if (clone.Gains is null || clone.Gains.Length != expected)
            {
                var resized = new float[expected];
                if (clone.Gains is { Length: > 0 })
                {
                    Array.Copy(clone.Gains, resized, Math.Min(clone.Gains.Length, expected));
                }

                clone.Gains = resized;
            }

            list.Add(clone);
        }

        list.Sort((a, b) => string.Compare(
            a.Name,
            b.Name,
            StringComparison.CurrentCultureIgnoreCase));
        return [.. list];
    }

    public static ChannelConvertPreset? FindByName(IEnumerable<ChannelConvertPreset>? presets, string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || presets is null)
        {
            return null;
        }

        var trimmed = name.Trim();
        foreach (var preset in presets)
        {
            if (preset is not null
                && string.Equals(preset.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return preset;
            }
        }

        return null;
    }

    public static ChannelConvertPreset[] SystemPresets() =>
    [
        Create(
            Domain.UiStrings.LabelChannelConvertPresetStereoToMono,
            ChannelMixMatrix.StereoToMono(),
            SystemIdPrefix + "stereo-mono"),
        Create(
            Domain.UiStrings.LabelChannelConvertPresetStereoToMonoLeft,
            ChannelMixMatrix.StereoToMonoLeftOnly(),
            SystemIdPrefix + "stereo-mono-l"),
        Create(
            Domain.UiStrings.LabelChannelConvertPresetStereoToMonoRight,
            ChannelMixMatrix.StereoToMonoRightOnly(),
            SystemIdPrefix + "stereo-mono-r"),
        Create(
            Domain.UiStrings.LabelChannelConvertPresetMonoToStereo,
            ChannelMixMatrix.MonoToStereo(),
            SystemIdPrefix + "mono-stereo"),
        Create(
            Domain.UiStrings.LabelChannelConvertPreset51ToStereo,
            ChannelMixMatrix.Surround51ToStereo(),
            SystemIdPrefix + "51-stereo"),
    ];
}
