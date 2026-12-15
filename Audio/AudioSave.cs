using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.Audio;

/// <summary>上書きできる拡張子と、複数の名前を付けて保存の Wave パス。</summary>
internal static class AudioSave
{
    public static bool CanOverwrite(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (AudioCodec.DetectKind(path) is AudioFileKind.Aiff or AudioFileKind.M4a)
        {
            return false;
        }

        var ext = Path.GetExtension(path);
        return AudioCodec.SaveExtensions.Any(item =>
            item.Equals(ext, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// MP3 へ保存すると失われるタイムライン情報があるか（マーカー／リージョン／ループ）。
    /// </summary>
    public static bool Mp3SaveDropsTimelineMeta(AudioDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.SourceKind != AudioFileKind.Mp3)
        {
            return false;
        }

        return document.Markers.Count > 0
            || document.Regions.Count > 0
            || !document.SampleLoop.IsEmpty;
    }

    /// <summary>MP3 保存で捨てるタイムライン情報をドキュメントから外す（ディスクと揃える）。</summary>
    public static void DiscardMp3IncompatibleTimelineMeta(AudioDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Markers.Count > 0)
        {
            document.ReplaceMarkers([], markDirty: false);
        }

        if (document.Regions.Count > 0)
        {
            document.SetRegions(Array.Empty<WaveRegion>(), markDirty: false);
        }

        if (!document.SampleLoop.IsEmpty)
        {
            document.SetSampleLoop(WaveSelection.Empty, markDirty: false);
        }
    }

    public static string[] PlanFolderWavePaths(
        IReadOnlyList<(string? SourcePath, string DisplayName)> files,
        string folder,
        ISet<string>? reserved = null)
    {
        reserved ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = new string[files.Count];
        for (var i = 0; i < files.Count; i++)
        {
            paths[i] = AudioExport.UniqueInDirectory(
                folder,
                AudioExport.SuggestBaseName(files[i].SourcePath, files[i].DisplayName),
                ".wav",
                reserved);
        }

        return paths;
    }
}
