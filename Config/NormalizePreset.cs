using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.Config;

/// <summary>Peak / RMS / LKFS ターゲットを名前付きで覚えるプリセット。</summary>
internal sealed class NormalizePreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    /// <summary><see cref="NormalizeMode"/> の数値。</summary>
    public int Mode { get; set; } = (int)NormalizeMode.Peak;

    public double TargetPeakDb { get; set; } = Audio.NormalizeAnalyzer.DefaultPeakTargetDb;

    public double TargetRmsDb { get; set; } = Audio.NormalizeAnalyzer.DefaultRmsTargetDb;

    public double TargetLufs { get; set; } = Audio.LoudnessMeterEngine.DefaultTargetLufs;

    public NormalizePreset Clone() =>
        new()
        {
            Id = Id,
            Name = Name ?? string.Empty,
            Mode = Mode,
            TargetPeakDb = TargetPeakDb,
            TargetRmsDb = TargetRmsDb,
            TargetLufs = TargetLufs,
        };

    public static NormalizePreset Create(
        string name,
        NormalizeMode mode,
        double targetPeakDb,
        double targetRmsDb,
        double targetLufs) =>
        new()
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = (name ?? string.Empty).Trim(),
            Mode = (int)mode,
            TargetPeakDb = targetPeakDb,
            TargetRmsDb = targetRmsDb,
            TargetLufs = targetLufs,
        };

    public NormalizeMode ResolvedMode() =>
        Mode switch
        {
            (int)NormalizeMode.Rms => NormalizeMode.Rms,
            (int)NormalizeMode.Loudness => NormalizeMode.Loudness,
            _ => NormalizeMode.Peak,
        };

    public static NormalizePreset[] NormalizeList(IEnumerable<NormalizePreset>? presets)
    {
        if (presets is null)
        {
            return [];
        }

        var list = new List<NormalizePreset>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var preset in presets)
        {
            if (preset is null || string.IsNullOrWhiteSpace(preset.Name))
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
            clone.Mode = (int)clone.ResolvedMode();
            clone.TargetPeakDb = Audio.NormalizeAnalyzer.SnapLevelDb(clone.TargetPeakDb);
            clone.TargetRmsDb = Audio.NormalizeAnalyzer.SnapLevelDb(clone.TargetRmsDb);
            clone.TargetLufs = Audio.LoudnessMeterEngine.ClampTargetLufs(clone.TargetLufs);
            list.Add(clone);
        }

        list.Sort((a, b) => string.Compare(
            a.Name,
            b.Name,
            StringComparison.CurrentCultureIgnoreCase));
        return [.. list];
    }

    public static NormalizePreset? FindByName(IEnumerable<NormalizePreset>? presets, string? name)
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
}
