using System.Globalization;
using System.IO;
using System.Text;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.Wwise;

/// <summary>
/// F3 レイヤーミュージックの複数レーンから、Wwise のレイヤー構造（1 Music Playlist Container＋
/// 複数 Music Track を持つ Music Segment＋State Group）の計画を組み立てる。
/// </summary>
internal static class LayerMusicPlanBuilder
{
    public const string FallbackStateGroupPrefix = "Music_";
    public const int MaxFallbackNameIncrement = 999;
    public const double MakeUpGainMinDb = -96.0;
    public const double MakeUpGainMaxDb = 96.0;

    public static LayerMusicPlan Build(
        IReadOnlyList<LayerMusicExportTrackInput> layers,
        double fadeSeconds,
        bool additiveLayers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        if (layers.Count == 0)
        {
            throw new ArgumentException("At least one layer is required.", nameof(layers));
        }

        var primary = layers[0];
        var primaryDoc = primary.Document;
        var sampleRate = Math.Max(1, primaryDoc.SampleRate);
        var containerName = ResolveName(primaryDoc, primary.DisplayName);
        var basePlan = WaveOnlyPlanBuilder.Build(primaryDoc);

        var hasStateGroup = layers.Count >= 2;
        var stateNames = hasStateGroup
            ? BuildStateNames(layers.Count)
            : [];

        var usedTrackNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var trackPlans = new LayerMusicTrackPlan[layers.Count];
        for (var i = 0; i < layers.Count; i++)
        {
            var input = layers[i];
            var rawName = ResolveName(input.Document, input.DisplayName);
            var trackName = MakeUniqueName(usedTrackNames, rawName);
            var fileStem = MakeUniqueName(usedFileNames, rawName);
            trackPlans[i] = new LayerMusicTrackPlan
            {
                TrackIndex = i,
                TrackName = trackName,
                ExportFileName = fileStem + ".wav",
                Document = input.Document,
                MakeUpGainDb = LinearBalanceToMakeUpGainDb(input.VolumeLinear),
                LayerStateName = hasStateGroup ? stateNames[i] : null,
            };
        }

        var segments = BuildSegments(basePlan, primaryDoc.FrameCount, containerName, trackPlans);
        LayerMusicStateGroupPlan? stateGroup = null;
        if (hasStateGroup)
        {
            var (resolvedName, usesFallback) = ResolveStateGroupName(containerName);
            stateGroup = new LayerMusicStateGroupPlan
            {
                Name = resolvedName,
                UsesFallbackName = usesFallback,
                StateNames = stateNames,
                DefaultTransitionSeconds = Math.Max(0.0, fadeSeconds),
                AdditiveLayers = additiveLayers,
            };
        }

        return new LayerMusicPlan
        {
            ContainerName = containerName,
            SampleRate = sampleRate,
            Tracks = trackPlans,
            Segments = segments,
            StateGroup = stateGroup,
        };
    }

    /// <summary>
    /// F3 のレーン Vol.（線形ゲイン）を Wwise Music Track の Make-Up Gain（dB）へ変換する。
    /// −∞ は -96 dB、0 dB 付近は 0.0 dB とする。
    /// </summary>
    internal static double LinearBalanceToMakeUpGainDb(float linear)
    {
        if (float.IsNaN(linear) || float.IsInfinity(linear) || linear <= 1e-6f)
        {
            return MakeUpGainMinDb;
        }

        if (Math.Abs(linear - 1f) < 1e-6f)
        {
            return 0.0;
        }

        var db = 20.0 * Math.Log10(linear);
        var rounded = Math.Round(db, 3, MidpointRounding.AwayFromZero);
        return Math.Clamp(rounded, MakeUpGainMinDb, MakeUpGainMaxDb);
    }

    /// <summary>
    /// コンテナ名から Wwise State Group 名を解決する。
    /// 非 ASCII（2 バイト文字）を含む場合、または記号正規化後に空／数字始まりになる場合は
    /// IM Importer と同じ <c>Music_1</c> フォールバックへ落とす。
    /// </summary>
    internal static (string Name, bool UsesFallbackName) ResolveStateGroupName(string containerName)
    {
        var trimmed = (containerName ?? string.Empty).Trim();
        if (trimmed.Length == 0 || ContainsNonAscii(trimmed))
        {
            return (FallbackStateGroupPrefix + "1", true);
        }

        var normalized = NormalizeAsciiIdentifier(trimmed);
        if (normalized.Length == 0 || char.IsAsciiDigit(normalized[0]))
        {
            return (FallbackStateGroupPrefix + "1", true);
        }

        return (normalized, false);
    }

    /// <summary>
    /// <paramref name="taken"/> に無いフォールバック State Group 名（<c>Music_1</c>, <c>Music_2</c>…）を割り当てる。
    /// </summary>
    internal static string AllocateUnusedFallbackStateGroupName(string desired, ISet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        var name = desired;
        for (var i = 0; i < MaxFallbackNameIncrement; i++)
        {
            if (!taken.Contains(name))
            {
                return name;
            }

            name = NextFallbackStateGroupName(name);
        }

        throw new InvalidOperationException(UiStrings.ErrGroupStateFallbackNameExhausted(desired));
    }

    private static string NextFallbackStateGroupName(string current)
    {
        if (!current.StartsWith(FallbackStateGroupPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException("Fallback State Group name must be Music_N.", nameof(current));
        }

        var digits = current[FallbackStateGroupPrefix.Length..];
        if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 1)
        {
            throw new ArgumentException("Fallback State Group name must be Music_N.", nameof(current));
        }

        var next = checked(index + 1);
        var width = Math.Max(digits.Length, next.ToString(CultureInfo.InvariantCulture).Length);
        return FallbackStateGroupPrefix + next.ToString("D" + width, CultureInfo.InvariantCulture);
    }

    private static IReadOnlyList<LayerMusicSegmentPlan> BuildSegments(
        WaveOnlyPlan basePlan,
        long primaryFrameCount,
        string containerName,
        IReadOnlyList<LayerMusicTrackPlan> trackPlans)
    {
        var sourceSegments = basePlan.Segments;
        if (sourceSegments.Count == 0)
        {
            return [];
        }

        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<LayerMusicSegmentPlan>(sourceSegments.Count);
        for (var i = 0; i < sourceSegments.Count; i++)
        {
            var seg = sourceSegments[i];
            var isTailSegment = i == sourceSegments.Count - 1 && seg.EndFrame >= primaryFrameCount;
            var segTracks = new List<LayerMusicSegmentTrackPlan>(trackPlans.Count);
            var maxDurationFrames = 0L;
            foreach (var track in trackPlans)
            {
                var docFrames = Math.Max(0L, track.Document.FrameCount);
                if (docFrames <= 0)
                {
                    continue;
                }

                var start = Math.Clamp(seg.StartFrame, 0L, docFrames);
                var end = isTailSegment
                    ? docFrames
                    : Math.Clamp(seg.EndFrame, start, docFrames);
                if (end <= start)
                {
                    continue;
                }

                segTracks.Add(new LayerMusicSegmentTrackPlan
                {
                    Track = track,
                    StartFrame = start,
                    EndFrame = end,
                });
                maxDurationFrames = Math.Max(maxDurationFrames, end - start);
            }

            if (segTracks.Count == 0)
            {
                continue;
            }

            // セグメント長は最長トラックと Exit Cue に合わせる（IM Importer の BuildLayeredPlaylist と同じ）。
            var exitOffsetFrames = Math.Max(0L, seg.ExitCueFrame - seg.StartFrame);
            var segDurationFrames = Math.Max(maxDurationFrames, exitOffsetFrames);
            var segEndFrame = seg.StartFrame + segDurationFrames;
            var entryFrame = Math.Clamp(seg.EntryCueFrame, seg.StartFrame, segEndFrame);
            var exitFrame = Math.Clamp(seg.ExitCueFrame, seg.StartFrame, segEndFrame);

            var rawSegName = sourceSegments.Count == 1
                ? containerName
                : $"{containerName}_{IndexToLetters(i)}";
            var segName = MakeUniqueName(usedNames, rawSegName);

            result.Add(new LayerMusicSegmentPlan
            {
                Name = segName,
                StartFrame = seg.StartFrame,
                EndFrame = segEndFrame,
                EntryCueFrame = entryFrame,
                ExitCueFrame = exitFrame,
                LoopInfinite = seg.LoopInfinite,
                Tracks = segTracks,
            });
        }

        return result;
    }

    private static string ResolveName(AudioDocument document, string displayName)
    {
        if (!string.IsNullOrWhiteSpace(document.SourcePath))
        {
            var stem = Path.GetFileNameWithoutExtension(document.SourcePath);
            if (!string.IsNullOrWhiteSpace(stem))
            {
                return WaveOnlyPlanBuilder.SanitizeWwiseName(stem);
            }
        }

        if (!string.IsNullOrWhiteSpace(displayName))
        {
            var stem = Path.GetFileNameWithoutExtension(displayName);
            if (!string.IsNullOrWhiteSpace(stem))
            {
                return WaveOnlyPlanBuilder.SanitizeWwiseName(stem);
            }

            return WaveOnlyPlanBuilder.SanitizeWwiseName(displayName);
        }

        return WaveOnlyPlanBuilder.SanitizeWwiseName(UiStrings.UntitledDocument);
    }

    private static string MakeUniqueName(HashSet<string> used, string baseName)
    {
        var sanitized = WaveOnlyPlanBuilder.SanitizeWwiseName(baseName);
        var candidate = sanitized;
        var suffix = 2;
        while (!used.Add(candidate))
        {
            candidate = $"{sanitized}_{suffix++}";
        }

        return candidate;
    }

    private static IReadOnlyList<string> BuildStateNames(int count)
    {
        var names = new string[count];
        for (var i = 0; i < count; i++)
        {
            names[i] = IndexToLetters(i).ToUpperInvariant();
        }

        return names;
    }

    private static string IndexToLetters(int index)
    {
        var buffer = new StringBuilder();
        var n = index;
        do
        {
            buffer.Insert(0, (char)('a' + n % 26));
            n = n / 26 - 1;
        }
        while (n >= 0);

        return buffer.ToString();
    }

    private static bool ContainsNonAscii(string value)
    {
        foreach (var ch in value)
        {
            if (!char.IsAscii(ch))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeAsciiIdentifier(string value)
    {
        var buffer = new char[value.Length];
        var length = 0;
        var lastUnderscore = false;
        foreach (var ch in value)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch == '_')
            {
                buffer[length++] = ch;
                lastUnderscore = ch == '_';
                continue;
            }

            if (lastUnderscore)
            {
                continue;
            }

            buffer[length++] = '_';
            lastUnderscore = true;
        }

        while (length > 0 && buffer[length - 1] == '_')
        {
            length--;
        }

        return new string(buffer, 0, length);
    }
}
