using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Xml;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.Wwise;

internal readonly record struct LayerMusicImportResult(
    string ContainerPath,
    string? StateGroupPath);

/// <summary>
/// F3 レイヤーミュージックのレイヤー構造（1 Music Playlist Container＋複数 Music Track＋
/// State Group）を WAAPI と WWU 直接編集で Wwise へ作成する。
/// <para>
/// 各レーンの WAV は分割せずそのまま Originals 配下へ書き出し（ゲインは焼き込まない）、
/// F3 の各レーン Vol. は Music Track の Make-Up Gain へ非破壊設定する。
/// 2 レーン以上のときは <c>\States\Default Work Unit</c> に State Group（A/B/C…）を作成し、
/// Default Transition Time に F3 の Fade 秒数、各 Music Track に State Volume（排他 or Additive）を設定する。
/// </para>
/// </summary>
internal static class LayerMusicWaapiImporter
{
    public const string DefaultStateGroupParentPath = @"\States\Default Work Unit";
    public const double GroupStateMuteVolumeDb = -108.0;
    public const int MusicSyncTypeImmediate = 0;

    private const int CueTypeEntry = 0;
    private const int CueTypeExit = 1;

    private static readonly string[] ReturnFields = ["id", "name", "type", "path"];
    private static readonly string[] ReturnFieldsIdNameType = ["id", "name", "type"];
    private static readonly string[] StatePropertiesVolume = ["Volume"];

    internal readonly record struct MusicClipPlayAtFix(string ClipId, double PlayAtMs);

    internal readonly record struct StateGroupTransitionPatch(
        string WwuPath,
        string StateGroupName);

    internal readonly record struct MusicTrackStateVolumePatch(
        string WwuPath,
        string TrackId,
        string TrackName,
        string StateGroupName,
        string StateGroupId,
        IReadOnlyDictionary<string, string> StateIdsByName,
        IReadOnlyList<string> OrderedStateNames,
        string LayerStateName,
        bool AdditiveLayers,
        double MuteVolumeDb,
        int MusicSyncType);

    public static async Task<LayerMusicImportResult> ImportAsync(
        WaapiSettings settings,
        LayerMusicPlan plan,
        string parentPath,
        string outputDirectory,
        bool playPostExit,
        int prefetchLengthMs,
        int lookAheadTimeMs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.Segments.Count == 0 || plan.Tracks.Count == 0)
        {
            throw new InvalidOperationException(UiStrings.PreflightNoParts);
        }

        Directory.CreateDirectory(outputDirectory);

        // エクスポート WAV は分割せず、各レーン 1 ファイルずつそのまま書く（ゲイン焼き込みなし）。
        var wavPathByTrackIndex = new Dictionary<int, string>(plan.Tracks.Count);
        foreach (var track in plan.Tracks)
        {
            var wavPath = Path.Combine(outputDirectory, track.ExportFileName);
            AudioCodec.SaveWaveRange(track.Document, 0, track.Document.FrameCount, wavPath);
            wavPathByTrackIndex[track.TrackIndex] = wavPath;
        }

        var timeout = TimeSpan.FromMilliseconds(Math.Max(settings.TimeoutMs, 30000));
        using var client = new WaapiHttpClient(settings.Url, timeout);
        var parent = parentPath.TrimEnd('\\');
        var containerPath = $"{parent}\\{plan.ContainerName}";

        await client.CallAsync(
                WaapiUris.CoreObjectSet,
                BuildPlaylistSetArgs(
                    plan,
                    parent,
                    wavPathByTrackIndex,
                    prefetchLengthMs,
                    lookAheadTimeMs),
                new Dictionary<string, object> { ["return"] = ReturnFields },
                cancellationToken)
            .ConfigureAwait(false);

        foreach (var segment in plan.Segments)
        {
            await ReplaceSegmentCuesAsync(
                    client,
                    $"{containerPath}\\{segment.Name}",
                    segment.EntryCueMs(plan.SampleRate),
                    segment.ExitCueMs(plan.SampleRate),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        string? stateGroupPath = null;
        var stateGroupTransitionPatches = new List<StateGroupTransitionPatch>();
        var trackStateVolumePatches = new List<MusicTrackStateVolumePatch>();
        if (plan.StateGroup is { } groupState)
        {
            stateGroupPath = await ApplyGroupStateGroupAsync(
                    client,
                    plan,
                    groupState,
                    containerPath,
                    stateGroupTransitionPatches,
                    trackStateVolumePatches,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var playAtFixes = await ApplyClipTrimsAsync(
                client,
                plan,
                containerPath,
                wavPathByTrackIndex,
                cancellationToken)
            .ConfigureAwait(false);

        // PlaySourcePostExit は Wwise 既定値や前回値が True のまま残ることがあるため、
        // Play -E のオン／オフに関わらず常に WWU パッチで明示的に揃える。
        await ApplyWorkUnitPatchesAsync(
                client,
                containerPath,
                plan.ContainerName,
                playAtFixes,
                playPostExit,
                stateGroupTransitionPatches,
                trackStateVolumePatches,
                cancellationToken)
            .ConfigureAwait(false);

        if (plan.StateGroup is { StateNames.Count: > 0 } finalStateGroup)
        {
            await TrySetInitialPreviewStateAsync(
                    client,
                    finalStateGroup.Name,
                    finalStateGroup.StateNames[0],
                    cancellationToken)
                .ConfigureAwait(false);
        }

        await WaapiSelection.TrySelectAsync(settings, containerPath, cancellationToken).ConfigureAwait(false);
        return new LayerMusicImportResult(containerPath, stateGroupPath);
    }

    internal static Dictionary<string, object?> BuildPlaylistSetArgs(
        LayerMusicPlan plan,
        string parentPath,
        IReadOnlyDictionary<int, string> wavPathByTrackIndex,
        int prefetchLengthMs,
        int lookAheadTimeMs)
    {
        var segments = plan.Segments;
        var segmentDefs = new List<object>(segments.Count);
        var itemDefs = new List<object>(segments.Count);
        var playlistPath = $"{parentPath}\\{plan.ContainerName}";
        prefetchLengthMs = WwiseTrackTiming.ClampPrefetchLengthMs(prefetchLengthMs);
        lookAheadTimeMs = WwiseTrackTiming.ClampLookAheadTimeMs(lookAheadTimeMs);

        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            segmentDefs.Add(BuildSegmentDef(
                segment,
                wavPathByTrackIndex,
                plan.SampleRate,
                isFirst: i == 0,
                prefetchLengthMs,
                lookAheadTimeMs));
            itemDefs.Add(new Dictionary<string, object?>
            {
                ["type"] = "MusicPlaylistItem",
                ["name"] = string.Empty,
                ["@PlaylistItemType"] = 1,
                ["@LoopCount"] = segment.LoopInfinite ? 0 : 1,
                ["@Segment"] = $"{playlistPath}\\{segment.Name}",
            });
        }

        return new Dictionary<string, object?>
        {
            ["objects"] = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["object"] = parentPath,
                    ["children"] = new object[]
                    {
                        new Dictionary<string, object?>
                        {
                            ["type"] = "MusicPlaylistContainer",
                            ["name"] = plan.ContainerName,
                            ["children"] = segmentDefs,
                            ["@PlaylistRoot"] = new Dictionary<string, object?>
                            {
                                ["type"] = "MusicPlaylistItem",
                                ["name"] = string.Empty,
                                ["@PlaylistItemType"] = 0,
                                ["@PlayMode"] = 0,
                                ["@LoopCount"] = 1,
                                ["children"] = itemDefs,
                            },
                        },
                    },
                },
            },
            ["onNameConflict"] = "merge",
            ["listMode"] = "replaceAll",
        };
    }

    private static Dictionary<string, object?> BuildSegmentDef(
        LayerMusicSegmentPlan segment,
        IReadOnlyDictionary<int, string> wavPathByTrackIndex,
        int sampleRate,
        bool isFirst,
        int prefetchLengthMs,
        int lookAheadTimeMs)
    {
        var trackDefs = new List<object>(segment.Tracks.Count);
        foreach (var segTrack in segment.Tracks)
        {
            var trackPlan = segTrack.Track;
            var wavPath = wavPathByTrackIndex[trackPlan.TrackIndex];
            var track = new Dictionary<string, object?>
            {
                ["type"] = "MusicTrack",
                ["name"] = trackPlan.TrackName,
                // 再 EXPORT（merge）時に前回値が残らないよう 0 dB でも明示設定する。
                ["@MakeUpGain"] = trackPlan.MakeUpGainDb,
                ["import"] = new Dictionary<string, object?>
                {
                    ["files"] = new object[]
                    {
                        new Dictionary<string, object?> { ["audioFile"] = wavPath },
                    },
                },
            };
            WwiseTrackTiming.WriteTrackProperties(track, isFirst, prefetchLengthMs, lookAheadTimeMs);
            trackDefs.Add(track);
        }

        return new Dictionary<string, object?>
        {
            ["type"] = "MusicSegment",
            ["name"] = segment.Name,
            ["@OverrideClockSettings"] = true,
            ["@Tempo"] = 120,
            ["@TimeSignatureUpper"] = 4,
            ["@TimeSignatureLower"] = 4,
            ["@EndPosition"] = segment.DurationMs(sampleRate),
            ["children"] = trackDefs,
        };
    }

    internal static Dictionary<string, object?> BuildStateGroupSetArgs(
        LayerMusicStateGroupPlan stateGroup,
        string stateGroupParentPath = DefaultStateGroupParentPath)
    {
        var stateChildren = stateGroup.StateNames
            .Select(name => (object)new Dictionary<string, object?>
            {
                ["type"] = "State",
                ["name"] = name,
            })
            .ToList();

        return new Dictionary<string, object?>
        {
            ["objects"] = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["object"] = stateGroupParentPath.TrimEnd('\\'),
                    ["children"] = new object[]
                    {
                        new Dictionary<string, object?>
                        {
                            ["type"] = "StateGroup",
                            ["name"] = stateGroup.Name,
                            ["@DefaultTransitionTime"] = stateGroup.DefaultTransitionSeconds,
                            ["children"] = stateChildren,
                        },
                    },
                },
            },
            ["onNameConflict"] = "merge",
            ["listMode"] = "replaceAll",
        };
    }

    private static Task ReplaceSegmentCuesAsync(
        WaapiHttpClient client,
        string segmentPath,
        double entryCueMs,
        double exitCueMs,
        CancellationToken cancellationToken) =>
        client.CallAsync(
            WaapiUris.CoreObjectSet,
            new Dictionary<string, object?>
            {
                ["objects"] = new object[]
                {
                    new Dictionary<string, object?>
                    {
                        ["object"] = segmentPath,
                        ["@Cues"] = new object[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "MusicCue",
                                ["name"] = string.Empty,
                                ["@CueType"] = CueTypeEntry,
                                ["@TimeMs"] = entryCueMs,
                            },
                            new Dictionary<string, object?>
                            {
                                ["type"] = "MusicCue",
                                ["name"] = string.Empty,
                                ["@CueType"] = CueTypeExit,
                                ["@TimeMs"] = exitCueMs,
                            },
                        },
                    },
                },
                ["onNameConflict"] = "merge",
                ["listMode"] = "replaceAll",
            },
            cancellationToken: cancellationToken);

    private static async Task<string> ApplyGroupStateGroupAsync(
        WaapiHttpClient client,
        LayerMusicPlan plan,
        LayerMusicStateGroupPlan groupState,
        string containerPath,
        List<StateGroupTransitionPatch> transitionPatches,
        List<MusicTrackStateVolumePatch> volumePatches,
        CancellationToken cancellationToken)
    {
        if (groupState.UsesFallbackName)
        {
            var taken = await QueryStateGroupNamesInParentAsync(
                    client,
                    DefaultStateGroupParentPath,
                    cancellationToken)
                .ConfigureAwait(false);
            groupState.Name = LayerMusicPlanBuilder.AllocateUnusedFallbackStateGroupName(
                groupState.Name,
                taken);
        }

        var stateGroupPath = $"{DefaultStateGroupParentPath}\\{groupState.Name}";
        await client.CallAsync(
                WaapiUris.CoreObjectSet,
                BuildStateGroupSetArgs(groupState, DefaultStateGroupParentPath),
                new Dictionary<string, object> { ["return"] = ReturnFields },
                cancellationToken)
            .ConfigureAwait(false);

        var stateIds = await QueryStateChildrenAsync(
                client,
                stateGroupPath,
                groupState.StateNames,
                cancellationToken)
            .ConfigureAwait(false);
        var escapedStateGroup = EscapeWaqlString(stateGroupPath);
        var stateGroupId = await QuerySingleReturnStringAsync(
                client,
                $"$ \"{escapedStateGroup}\"",
                "id",
                cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrEmpty(stateGroupId))
        {
            throw new InvalidOperationException(
                UiStrings.ErrGroupStateMissing(stateGroupPath, "(id)"));
        }

        var statesWwuPath = await QuerySingleReturnStringAsync(
                client,
                $"$ \"{escapedStateGroup}\"",
                "filePath",
                cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrEmpty(statesWwuPath) || !File.Exists(statesWwuPath))
        {
            throw new InvalidOperationException(
                UiStrings.ErrGroupStateWorkUnitNotFound(stateGroupPath));
        }

        transitionPatches.Add(new StateGroupTransitionPatch(statesWwuPath, groupState.Name));

        foreach (var segment in plan.Segments)
        {
            var segmentPath = $"{containerPath}\\{segment.Name}";
            foreach (var segTrack in segment.Tracks)
            {
                var trackPlan = segTrack.Track;
                var activeState = trackPlan.LayerStateName;
                if (string.IsNullOrEmpty(activeState) || !stateIds.ContainsKey(activeState))
                {
                    throw new InvalidOperationException(
                        UiStrings.ErrGroupStateMissing(stateGroupPath, activeState ?? "(null)"));
                }

                var trackPath = $"{segmentPath}\\{trackPlan.TrackName}";
                await client.CallAsync(
                        WaapiUris.CoreObjectSetStateGroups,
                        new Dictionary<string, object?>
                        {
                            ["object"] = trackPath,
                            ["stateGroups"] = new object[] { stateGroupPath },
                        },
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                await client.CallAsync(
                        WaapiUris.CoreObjectSetStateProperties,
                        new Dictionary<string, object?>
                        {
                            ["object"] = trackPath,
                            ["stateProperties"] = StatePropertiesVolume,
                        },
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                var escapedTrack = EscapeWaqlString(trackPath);
                var trackId = await QuerySingleReturnStringAsync(
                        client,
                        $"$ \"{escapedTrack}\"",
                        "id",
                        cancellationToken)
                    .ConfigureAwait(false);
                var trackWwuPath = await QuerySingleReturnStringAsync(
                        client,
                        $"$ \"{escapedTrack}\"",
                        "filePath",
                        cancellationToken)
                    .ConfigureAwait(false);
                if (string.IsNullOrEmpty(trackId)
                    || string.IsNullOrEmpty(trackWwuPath)
                    || !File.Exists(trackWwuPath))
                {
                    throw new InvalidOperationException(
                        UiStrings.ErrGroupStateTrackWorkUnitNotFound(trackPath));
                }

                volumePatches.Add(new MusicTrackStateVolumePatch(
                    trackWwuPath,
                    trackId,
                    trackPlan.TrackName,
                    groupState.Name,
                    stateGroupId,
                    stateIds,
                    groupState.StateNames,
                    activeState,
                    groupState.AdditiveLayers,
                    GroupStateMuteVolumeDb,
                    MusicSyncTypeImmediate));
            }
        }

        return stateGroupPath;
    }

    private static async Task<List<MusicClipPlayAtFix>> ApplyClipTrimsAsync(
        WaapiHttpClient client,
        LayerMusicPlan plan,
        string containerPath,
        IReadOnlyDictionary<int, string> wavPathByTrackIndex,
        CancellationToken cancellationToken)
    {
        var fixes = new List<MusicClipPlayAtFix>();
        var allClips = await QueryAllMusicClipsAsync(client, cancellationToken).ConfigureAwait(false);

        foreach (var segment in plan.Segments)
        {
            var segmentPath = $"{containerPath}\\{segment.Name}";
            foreach (var segTrack in segment.Tracks)
            {
                var trackPlan = segTrack.Track;
                var wavPath = wavPathByTrackIndex[trackPlan.TrackIndex];
                var wavStem = Path.GetFileNameWithoutExtension(wavPath);
                var trackPath = $"{segmentPath}\\{trackPlan.TrackName}";
                var clipIds = FindMusicClipsForTrack(allClips, trackPath, wavStem);
                if (clipIds.Count == 0 && !string.IsNullOrEmpty(wavStem))
                {
                    var guessed = await QuerySingleReturnStringAsync(
                            client,
                            $"$ \"{EscapeWaqlString($"{trackPath}\\{wavStem}")}\"",
                            "id",
                            cancellationToken)
                        .ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(guessed))
                    {
                        clipIds.Add(guessed);
                    }
                }

                if (clipIds.Count == 0)
                {
                    throw new InvalidOperationException(UiStrings.ErrMusicClipNotFound(trackPath));
                }

                if (clipIds.Count > 1)
                {
                    throw new InvalidOperationException(
                        UiStrings.ErrMusicClipAmbiguous(trackPath, clipIds.Count));
                }

                var rate = Math.Max(1, trackPlan.Document.SampleRate);
                var beginMs = segTrack.StartFrame * 1000.0 / rate;
                var endMs = segTrack.EndFrame * 1000.0 / rate;
                var clipId = clipIds[0];
                await SetPropertyAsync(client, clipId, "BeginTrimOffset", beginMs, cancellationToken)
                    .ConfigureAwait(false);
                await SetPropertyAsync(client, clipId, "EndTrimOffset", endMs, cancellationToken)
                    .ConfigureAwait(false);
                if (beginMs > 0.0005)
                {
                    fixes.Add(new MusicClipPlayAtFix(clipId, -beginMs));
                }
            }
        }

        return fixes;
    }

    private static async Task TrySetInitialPreviewStateAsync(
        WaapiHttpClient client,
        string stateGroupName,
        string stateName,
        CancellationToken cancellationToken)
    {
        try
        {
            await client.CallAsync(
                    WaapiUris.SoundEngineSetState,
                    new Dictionary<string, object?>
                    {
                        ["stateGroup"] = stateGroupName,
                        ["state"] = stateName,
                    },
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            // プレビュー用の初期 State 設定失敗は EXPORT 自体は止めない。
        }
    }

    private static async Task<HashSet<string>> QueryStateGroupNamesInParentAsync(
        WaapiHttpClient client,
        string parentPath,
        CancellationToken cancellationToken)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var parent = parentPath.Trim().TrimEnd('\\');
        var result = await client.CallAsync(
                WaapiUris.CoreObjectGet,
                new Dictionary<string, object?>
                {
                    ["waql"] = $"$ \"{EscapeWaqlString(parent)}\" select children where type = \"StateGroup\"",
                },
                new Dictionary<string, object?> { ["return"] = ReturnFieldsIdNameType },
                cancellationToken)
            .ConfigureAwait(false);
        if (!result.TryGetProperty("return", out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return names;
        }

        foreach (var item in arr.EnumerateArray())
        {
            var name = item.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
            if (!string.IsNullOrEmpty(name))
            {
                names.Add(name);
            }
        }

        return names;
    }

    private static async Task<IReadOnlyDictionary<string, string>> QueryStateChildrenAsync(
        WaapiHttpClient client,
        string stateGroupPath,
        IReadOnlyList<string> expectedNames,
        CancellationToken cancellationToken)
    {
        var result = await client.CallAsync(
                WaapiUris.CoreObjectGet,
                new Dictionary<string, object?>
                {
                    ["waql"] = $"$ \"{EscapeWaqlString(stateGroupPath)}\" select children where type = \"State\"",
                },
                new Dictionary<string, object?> { ["return"] = ReturnFieldsIdNameType },
                cancellationToken)
            .ConfigureAwait(false);

        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        if (result.TryGetProperty("return", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var name = item.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
                var id = item.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(id))
                {
                    found[name] = id;
                }
            }
        }

        foreach (var expected in expectedNames)
        {
            if (!found.ContainsKey(expected))
            {
                throw new InvalidOperationException(
                    UiStrings.ErrGroupStateMissing(stateGroupPath, expected));
            }
        }

        return expectedNames.ToDictionary(name => name, name => found[name], StringComparer.Ordinal);
    }

    private static async Task<List<(string Id, string Path)>> QueryAllMusicClipsAsync(
        WaapiHttpClient client,
        CancellationToken cancellationToken)
    {
        var list = new List<(string Id, string Path)>();
        var result = await client.CallAsync(
                WaapiUris.CoreObjectGet,
                new Dictionary<string, object?> { ["waql"] = "$ from type MusicClip" },
                new Dictionary<string, object?> { ["return"] = ReturnFields },
                cancellationToken)
            .ConfigureAwait(false);
        if (!result.TryGetProperty("return", out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var item in arr.EnumerateArray())
        {
            if (!item.TryGetProperty("id", out var idEl))
            {
                continue;
            }

            var id = idEl.GetString();
            if (string.IsNullOrEmpty(id))
            {
                continue;
            }

            var path = item.TryGetProperty("path", out var pathEl)
                ? pathEl.GetString() ?? string.Empty
                : string.Empty;
            list.Add((id, path));
        }

        return list;
    }

    private static List<string> FindMusicClipsForTrack(
        IReadOnlyList<(string Id, string Path)> allClips,
        string trackPath,
        string wavStem)
    {
        var matches = new List<string>();
        var trackFull = trackPath.TrimEnd('\\');
        var prefix = trackFull + "\\";
        foreach (var (id, path) in allClips)
        {
            if (string.IsNullOrEmpty(path))
            {
                continue;
            }

            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || string.Equals(path, trackFull, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(id);
            }
        }

        if (matches.Count > 0 || string.IsNullOrEmpty(wavStem))
        {
            return matches.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        var exactClipPath = prefix + wavStem;
        foreach (var (id, path) in allClips)
        {
            if (string.Equals(path, exactClipPath, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(id);
            }
        }

        return matches.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static Task SetPropertyAsync(
        WaapiHttpClient client,
        string objectId,
        string property,
        object value,
        CancellationToken cancellationToken) =>
        client.CallAsync(
            WaapiUris.CoreObjectSetProperty,
            new Dictionary<string, object?>
            {
                ["object"] = objectId,
                ["property"] = property,
                ["value"] = value,
            },
            cancellationToken: cancellationToken);

    // ------------------------------------------------------------------
    // WWU 直接編集（負の PlayAt / Play post-exit / StateGroup TransitionList / Track State Volume）
    // 手順: project.save → 対象 WWU 特定 → project.close → XML パッチ → project.open
    // ------------------------------------------------------------------

    private static async Task ApplyWorkUnitPatchesAsync(
        WaapiHttpClient client,
        string containerPath,
        string containerName,
        IReadOnlyList<MusicClipPlayAtFix> playAtFixes,
        bool playPostExit,
        IReadOnlyList<StateGroupTransitionPatch> stateGroupTransitionPatches,
        IReadOnlyList<MusicTrackStateVolumePatch> trackStateVolumePatches,
        CancellationToken cancellationToken)
    {
        var containerWwuPath = await QuerySingleReturnStringAsync(
                client,
                $"$ \"{EscapeWaqlString(containerPath)}\"",
                "filePath",
                cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrEmpty(containerWwuPath) || !File.Exists(containerWwuPath))
        {
            throw new InvalidOperationException(UiStrings.ErrWorkUnitPathUnknown);
        }

        var projectPath = await QuerySingleReturnStringAsync(
                client,
                "$ from type Project",
                "filePath",
                cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrEmpty(projectPath) || !File.Exists(projectPath))
        {
            throw new InvalidOperationException(UiStrings.ErrProjectPathUnknown);
        }

        await client.CallAsync(WaapiUris.CoreProjectSave, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        try
        {
            await client.CallAsync(
                    WaapiUris.UiProjectClose,
                    new Dictionary<string, object?> { ["bypassSave"] = true },
                    cancellationToken: CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (IsTransientHttpError(ex))
        {
            // クローズ開始と同時に HTTP 接続が切れて応答を受け取れないことがある。
            // 実際にクローズされたかは直後の WaitForProjectClosedAsync で確認する。
        }

        try
        {
            await WaitForProjectClosedAsync(client).ConfigureAwait(false);

            // ファイルごとにパッチを束ね、同一 WWU の読み書き競合を避ける。
            var allWwuPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                containerWwuPath,
            };

            foreach (var p in stateGroupTransitionPatches)
            {
                allWwuPaths.Add(p.WwuPath);
            }

            foreach (var p in trackStateVolumePatches)
            {
                allWwuPaths.Add(p.WwuPath);
            }

            foreach (var wwuPath in allWwuPaths)
            {
                var isContainerWwu = string.Equals(wwuPath, containerWwuPath, StringComparison.OrdinalIgnoreCase);
                var wwuPlayAtFixes = isContainerWwu ? playAtFixes : [];
                bool? wwuPostExit = isContainerWwu ? playPostExit : null;
                var wwuTransitions = stateGroupTransitionPatches
                    .Where(p => string.Equals(p.WwuPath, wwuPath, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                var wwuVolumes = trackStateVolumePatches
                    .Where(p => string.Equals(p.WwuPath, wwuPath, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                PatchAndVerifyWorkUnitFile(
                    wwuPath,
                    containerName,
                    wwuPlayAtFixes,
                    wwuPostExit,
                    wwuTransitions,
                    wwuVolumes);
            }
        }
        finally
        {
            await CallWithLockRetryAsync(
                    client,
                    WaapiUris.UiProjectOpen,
                    new Dictionary<string, object?>
                    {
                        ["path"] = projectPath,
                        ["bypassSave"] = true,
                    })
                .ConfigureAwait(false);
        }

        await WaitForProjectLoadedAsync(client, projectPath).ConfigureAwait(false);

        foreach (var fix in playAtFixes)
        {
            var actual = await QueryClipReal64Async(client, fix.ClipId, "@PlayAt").ConfigureAwait(false);
            if (actual is null || Math.Abs(actual.Value - fix.PlayAtMs) > 0.01)
            {
                throw new InvalidOperationException(
                    UiStrings.ErrPlayAtVerifyFailed(fix.ClipId, fix.PlayAtMs, actual));
            }
        }
    }

    private static void PatchAndVerifyWorkUnitFile(
        string wwuPath,
        string containerName,
        IReadOnlyList<MusicClipPlayAtFix> playAtFixes,
        bool? playPostExit,
        IReadOnlyList<StateGroupTransitionPatch> stateGroupTransitionPatches,
        IReadOnlyList<MusicTrackStateVolumePatch> trackStateVolumePatches)
    {
        WaitForExclusiveFileAccess(wwuPath);

        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.Load(wwuPath);

        PatchMusicClipPlayAtInDocument(doc, wwuPath, playAtFixes);
        if (playPostExit is { } postExit)
        {
            PatchPlaylistPostExitInDocument(doc, wwuPath, containerName, postExit);
        }

        PatchStateGroupTransitionListInDocument(doc, wwuPath, stateGroupTransitionPatches);
        PatchMusicTrackStateVolumesInDocument(doc, wwuPath, trackStateVolumePatches);

        doc.Save(wwuPath);

        var verifyDoc = new XmlDocument { PreserveWhitespace = true };
        verifyDoc.Load(wwuPath);

        if (playPostExit is { } expectedPostExit)
        {
            VerifyPlaylistPostExitInDocument(verifyDoc, wwuPath, containerName, expected: expectedPostExit);
        }

        VerifyStateGroupTransitionListInDocument(verifyDoc, wwuPath, stateGroupTransitionPatches);
        VerifyMusicTrackStateVolumesInDocument(verifyDoc, wwuPath, trackStateVolumePatches);
    }

    internal static void PatchMusicClipPlayAtInDocument(
        XmlDocument doc,
        string wwuPath,
        IReadOnlyList<MusicClipPlayAtFix> playAtFixes)
    {
        foreach (var fix in playAtFixes)
        {
            var clipNode = doc.SelectSingleNode($"//MusicClip[@ID='{fix.ClipId}']") as XmlElement
                ?? throw new InvalidOperationException(
                    UiStrings.ErrPlayAtClipXmlMissing(fix.ClipId, wwuPath));

            var propertyList = EnsureChildElement(doc, clipNode, "PropertyList", prepend: true);
            UpsertReal64Property(doc, propertyList, "PlayAt", fix.PlayAtMs);
        }
    }

    internal static void PatchPlaylistPostExitInDocument(
        XmlDocument doc,
        string wwuPath,
        string containerName,
        bool playPostExit)
    {
        var rule = FindPlaylistAnyToAnyRule(doc, containerName)
            ?? throw new InvalidOperationException(
                UiStrings.ErrPlaylistAnyToAnyRuleMissing(containerName, wwuPath));
        var propertyList = EnsureChildElement(doc, rule, "PropertyList", prepend: true);
        UpsertBoolProperty(doc, propertyList, "PlaySourcePostExit", value: playPostExit);
    }

    internal static void VerifyPlaylistPostExitInDocument(
        XmlDocument doc,
        string wwuPath,
        string containerName,
        bool expected)
    {
        var rule = FindPlaylistAnyToAnyRule(doc, containerName)
            ?? throw new InvalidOperationException(
                UiStrings.ErrPlaylistAnyToAnyRuleMissing(containerName, wwuPath));
        var prop = rule.SelectSingleNode("PropertyList/Property[@Name='PlaySourcePostExit']") as XmlElement;
        var actualText = prop?.GetAttribute("Value");
        var actual = string.Equals(actualText, "True", StringComparison.OrdinalIgnoreCase)
            || actualText == "1";
        if (actual != expected)
        {
            throw new InvalidOperationException(
                UiStrings.ErrPostExitVerifyFailed(containerName, expected, actual));
        }
    }

    /// <summary>
    /// 全 State 共通の Default Transition Time を使うため、古い Custom TransitionList があれば削除する。
    /// </summary>
    internal static void PatchStateGroupTransitionListInDocument(
        XmlDocument doc,
        string wwuPath,
        IReadOnlyList<StateGroupTransitionPatch> patches)
    {
        foreach (var patch in patches)
        {
            var stateGroup = FindStateGroupElement(doc, patch.StateGroupName)
                ?? throw new InvalidOperationException(
                    UiStrings.ErrGroupStateXmlMissing(patch.StateGroupName, wwuPath));
            var existing = stateGroup.SelectSingleNode("TransitionList") as XmlElement;
            if (existing is not null)
            {
                stateGroup.RemoveChild(existing);
            }
        }
    }

    internal static void VerifyStateGroupTransitionListInDocument(
        XmlDocument doc,
        string wwuPath,
        IReadOnlyList<StateGroupTransitionPatch> patches)
    {
        foreach (var patch in patches)
        {
            var stateGroup = FindStateGroupElement(doc, patch.StateGroupName)
                ?? throw new InvalidOperationException(
                    UiStrings.ErrGroupStateXmlMissing(patch.StateGroupName, wwuPath));
            var transitions = stateGroup.SelectNodes("TransitionList/Transition");
            var actual = transitions?.Count ?? 0;
            if (actual != 0)
            {
                throw new InvalidOperationException(
                    UiStrings.ErrGroupStateTransitionVerifyFailed(patch.StateGroupName, actual));
            }
        }
    }

    /// <summary>
    /// Music Track の StateInfo／CustomStateList に Volume を書く。
    /// 排他（スイッチ）: 対応 State は 0 dB（Property 省略）、他 State は MuteVolumeDb。
    /// Additive（重ねる）: 当該レイヤー以降の State は 0 dB、それ未満は MuteVolumeDb。
    /// </summary>
    internal static void PatchMusicTrackStateVolumesInDocument(
        XmlDocument doc,
        string wwuPath,
        IReadOnlyList<MusicTrackStateVolumePatch> patches)
    {
        foreach (var patch in patches)
        {
            var track = FindMusicTrackElementById(doc, patch.TrackId)
                ?? throw new InvalidOperationException(
                    UiStrings.ErrGroupStateTrackXmlMissing(patch.TrackName, patch.TrackId, wwuPath));

            var stateInfo = track.SelectSingleNode("StateInfo") as XmlElement;
            if (stateInfo is null)
            {
                stateInfo = doc.CreateElement("StateInfo");
                var objectLists = track.SelectSingleNode("ObjectLists");
                if (objectLists is not null)
                {
                    track.InsertBefore(stateInfo, objectLists);
                }
                else
                {
                    track.AppendChild(stateInfo);
                }
            }

            var stateGroupList = stateInfo.SelectSingleNode("StateGroupList") as XmlElement;
            if (stateGroupList is null)
            {
                stateGroupList = doc.CreateElement("StateGroupList");
                var customListExisting = stateInfo.SelectSingleNode("CustomStateList");
                if (customListExisting is not null)
                {
                    stateInfo.InsertBefore(stateGroupList, customListExisting);
                }
                else
                {
                    stateInfo.AppendChild(stateGroupList);
                }
            }

            if (!StateGroupListContains(stateGroupList, patch.StateGroupName))
            {
                stateGroupList.RemoveAll();
                var groupInfo = doc.CreateElement("StateGroupInfo");
                var groupRef = doc.CreateElement("StateGroupRef");
                groupRef.SetAttribute("Name", patch.StateGroupName);
                groupRef.SetAttribute("ID", patch.StateGroupId);
                groupInfo.AppendChild(groupRef);
                stateGroupList.AppendChild(groupInfo);
            }

            ApplyMusicSyncTypeToStateGroupInfo(stateGroupList, patch);

            var customStateList = stateInfo.SelectSingleNode("CustomStateList") as XmlElement;
            if (customStateList is null)
            {
                customStateList = doc.CreateElement("CustomStateList");
                stateInfo.AppendChild(customStateList);
            }
            else
            {
                customStateList.RemoveAll();
            }

            foreach (var stateName in patch.OrderedStateNames)
            {
                if (!patch.StateIdsByName.TryGetValue(stateName, out var stateId))
                {
                    continue;
                }

                var isUnmuted = IsGroupStateVolumeUnmuted(patch, stateName);
                customStateList.AppendChild(
                    BuildCustomStateVolumeElement(
                        doc,
                        stateName,
                        stateId,
                        isUnmuted ? null : patch.MuteVolumeDb));
            }
        }
    }

    internal static void VerifyMusicTrackStateVolumesInDocument(
        XmlDocument doc,
        string wwuPath,
        IReadOnlyList<MusicTrackStateVolumePatch> patches)
    {
        foreach (var patch in patches)
        {
            var track = FindMusicTrackElementById(doc, patch.TrackId)
                ?? throw new InvalidOperationException(
                    UiStrings.ErrGroupStateTrackXmlMissing(patch.TrackName, patch.TrackId, wwuPath));

            foreach (var stateName in patch.OrderedStateNames)
            {
                var isUnmuted = IsGroupStateVolumeUnmuted(patch, stateName);
                var expected = isUnmuted ? 0.0 : patch.MuteVolumeDb;
                var actual = ReadCustomStateVolume(track, stateName);
                if (actual is null || Math.Abs(actual.Value - expected) > 1e-6)
                {
                    throw new InvalidOperationException(
                        UiStrings.ErrGroupStateVolumeVerifyFailed(
                            patch.TrackName,
                            stateName,
                            expected,
                            actual?.ToString(CultureInfo.InvariantCulture) ?? "(null)"));
                }
            }

            var syncType = ReadStateGroupMusicSyncType(track, patch.StateGroupName);
            if (syncType != patch.MusicSyncType)
            {
                throw new InvalidOperationException(
                    UiStrings.ErrGroupStateMusicSyncTypeVerifyFailed(
                        patch.TrackName,
                        patch.StateGroupName,
                        patch.MusicSyncType,
                        syncType));
            }
        }
    }

    internal static bool IsGroupStateVolumeUnmuted(
        MusicTrackStateVolumePatch patch,
        string stateName)
    {
        if (!patch.AdditiveLayers)
        {
            return string.Equals(stateName, patch.LayerStateName, StringComparison.Ordinal);
        }

        var layerIndex = IndexOfStateName(patch.OrderedStateNames, patch.LayerStateName);
        var stateIndex = IndexOfStateName(patch.OrderedStateNames, stateName);
        return layerIndex >= 0 && stateIndex >= layerIndex;
    }

    private static int IndexOfStateName(IReadOnlyList<string> stateNames, string stateName)
    {
        for (var i = 0; i < stateNames.Count; i++)
        {
            if (string.Equals(stateNames[i], stateName, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static XmlElement BuildCustomStateVolumeElement(
        XmlDocument doc,
        string stateName,
        string stateId,
        double? volumeDb)
    {
        var wrapper = doc.CreateElement("CustomState");
        var stateRef = doc.CreateElement("StateRef");
        stateRef.SetAttribute("Name", stateName);
        stateRef.SetAttribute("ID", stateId);
        wrapper.AppendChild(stateRef);

        var custom = doc.CreateElement("CustomState");
        custom.SetAttribute("Name", string.Empty);
        custom.SetAttribute("ID", $"{{{Guid.NewGuid().ToString().ToUpperInvariant()}}}");
        if (volumeDb is { } db)
        {
            var propertyList = doc.CreateElement("PropertyList");
            var property = doc.CreateElement("Property");
            property.SetAttribute("Name", "Volume");
            property.SetAttribute("Type", "Real64");
            property.SetAttribute("Value", db.ToString("0.###", CultureInfo.InvariantCulture));
            propertyList.AppendChild(property);
            custom.AppendChild(propertyList);
        }

        wrapper.AppendChild(custom);
        return wrapper;
    }

    internal static double? ReadCustomStateVolume(XmlElement track, string stateName)
    {
        var nodes = track.SelectNodes("StateInfo/CustomStateList/CustomState");
        if (nodes is null)
        {
            return null;
        }

        foreach (XmlNode node in nodes)
        {
            if (node is not XmlElement wrapper)
            {
                continue;
            }

            var stateRef = wrapper.SelectSingleNode("StateRef") as XmlElement;
            if (stateRef is null
                || !string.Equals(stateRef.GetAttribute("Name"), stateName, StringComparison.Ordinal))
            {
                continue;
            }

            var volumeNode = wrapper.SelectSingleNode(
                "CustomState/PropertyList/Property[@Name='Volume']") as XmlElement;
            if (volumeNode is null)
            {
                return 0.0;
            }

            var value = volumeNode.GetAttribute("Value");
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var db))
            {
                return db;
            }

            return null;
        }

        return null;
    }

    private static XmlElement? FindStateGroupElement(XmlDocument doc, string stateGroupName)
    {
        var nodes = doc.SelectNodes("//StateGroup");
        if (nodes is null)
        {
            return null;
        }

        foreach (XmlNode node in nodes)
        {
            if (node is XmlElement element
                && string.Equals(element.GetAttribute("Name"), stateGroupName, StringComparison.Ordinal))
            {
                return element;
            }
        }

        return null;
    }

    private static XmlElement? FindMusicTrackElementById(XmlDocument doc, string trackId)
    {
        var nodes = doc.SelectNodes("//MusicTrack");
        if (nodes is null)
        {
            return null;
        }

        foreach (XmlNode node in nodes)
        {
            if (node is XmlElement element
                && string.Equals(element.GetAttribute("ID"), trackId, StringComparison.OrdinalIgnoreCase))
            {
                return element;
            }
        }

        return null;
    }

    private static bool StateGroupListContains(XmlElement stateGroupList, string stateGroupName)
    {
        var refs = stateGroupList.SelectNodes("StateGroupInfo/StateGroupRef");
        if (refs is null)
        {
            return false;
        }

        foreach (XmlNode node in refs)
        {
            if (node is XmlElement element
                && string.Equals(element.GetAttribute("Name"), stateGroupName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void ApplyMusicSyncTypeToStateGroupInfo(
        XmlElement stateGroupList,
        MusicTrackStateVolumePatch patch)
    {
        var infos = stateGroupList.SelectNodes("StateGroupInfo");
        if (infos is null)
        {
            return;
        }

        foreach (XmlNode node in infos)
        {
            if (node is not XmlElement groupInfo)
            {
                continue;
            }

            var groupRef = groupInfo.SelectSingleNode("StateGroupRef") as XmlElement;
            if (groupRef is null
                || !string.Equals(groupRef.GetAttribute("Name"), patch.StateGroupName, StringComparison.Ordinal))
            {
                continue;
            }

            groupInfo.SetAttribute(
                "MusicSyncType",
                patch.MusicSyncType.ToString(CultureInfo.InvariantCulture));
            return;
        }
    }

    private static int? ReadStateGroupMusicSyncType(XmlElement track, string stateGroupName)
    {
        var infos = track.SelectNodes("StateInfo/StateGroupList/StateGroupInfo");
        if (infos is null)
        {
            return null;
        }

        foreach (XmlNode node in infos)
        {
            if (node is not XmlElement groupInfo)
            {
                continue;
            }

            var groupRef = groupInfo.SelectSingleNode("StateGroupRef") as XmlElement;
            if (groupRef is null
                || !string.Equals(groupRef.GetAttribute("Name"), stateGroupName, StringComparison.Ordinal))
            {
                continue;
            }

            var raw = groupInfo.GetAttribute("MusicSyncType");
            if (string.IsNullOrEmpty(raw))
            {
                return 0;
            }

            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : null;
        }

        return null;
    }

    private static XmlElement? FindPlaylistAnyToAnyRule(XmlDocument doc, string containerName)
    {
        var containers = doc.SelectNodes("//MusicPlaylistContainer");
        if (containers is null)
        {
            return null;
        }

        foreach (XmlNode node in containers)
        {
            if (node is not XmlElement container
                || !string.Equals(container.GetAttribute("Name"), containerName, StringComparison.Ordinal))
            {
                continue;
            }

            var rules = container.SelectNodes(
                "ReferenceList/Reference[@Name='TransitionRoot']/Custom/MusicTransition"
                + "/ChildrenList/MusicTransition");
            if (rules is null)
            {
                return null;
            }

            foreach (XmlNode ruleNode in rules)
            {
                if (ruleNode is not XmlElement rule || IsMusicTransitionFolder(rule))
                {
                    continue;
                }

                if (ReadTransitionContextType(rule, "SourceContextType") == 0
                    && ReadTransitionContextType(rule, "DestinationContextType") == 0)
                {
                    return rule;
                }
            }

            return null;
        }

        return null;
    }

    private static bool IsMusicTransitionFolder(XmlElement element)
    {
        var isFolder = element.SelectSingleNode("PropertyList/Property[@Name='IsFolder']") as XmlElement;
        return isFolder is not null
            && string.Equals(isFolder.GetAttribute("Value"), "True", StringComparison.OrdinalIgnoreCase);
    }

    private static int ReadTransitionContextType(XmlElement rule, string propertyName)
    {
        var property = rule.SelectSingleNode($"PropertyList/Property[@Name='{propertyName}']") as XmlElement;
        if (property is null)
        {
            return 0;
        }

        return int.TryParse(
            property.GetAttribute("Value"),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var value)
            ? value
            : 0;
    }

    private static XmlElement EnsureChildElement(
        XmlDocument doc,
        XmlElement parent,
        string name,
        bool prepend)
    {
        if (parent.SelectSingleNode(name) is XmlElement existing)
        {
            return existing;
        }

        var created = doc.CreateElement(name);
        if (prepend && parent.HasChildNodes)
        {
            parent.InsertBefore(created, parent.FirstChild);
        }
        else
        {
            parent.AppendChild(created);
        }

        return created;
    }

    private static void UpsertReal64Property(
        XmlDocument doc,
        XmlElement propertyList,
        string name,
        double value)
    {
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        if (propertyList.SelectSingleNode($"Property[@Name='{name}']") is XmlElement existing)
        {
            existing.SetAttribute("Value", text);
            return;
        }

        var property = doc.CreateElement("Property");
        property.SetAttribute("Name", name);
        property.SetAttribute("Type", "Real64");
        property.SetAttribute("Value", text);
        propertyList.AppendChild(property);
    }

    private static void UpsertBoolProperty(
        XmlDocument doc,
        XmlElement propertyList,
        string name,
        bool value)
    {
        var text = value ? "True" : "False";
        if (propertyList.SelectSingleNode($"Property[@Name='{name}']") is XmlElement existing)
        {
            existing.SetAttribute("Type", "bool");
            existing.SetAttribute("Value", text);
            return;
        }

        var property = doc.CreateElement("Property");
        property.SetAttribute("Name", name);
        property.SetAttribute("Type", "bool");
        property.SetAttribute("Value", text);
        propertyList.AppendChild(property);
    }

    private static void WaitForExclusiveFileAccess(string path)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (true)
        {
            try
            {
                using var stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.ReadWrite,
                    FileShare.None);
                return;
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(250);
            }
        }
    }

    private static bool IsTransientHttpError(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException;

    private static async Task WaitForProjectClosedAsync(WaapiHttpClient client)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(90);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var result = await client.CallAsync(
                        WaapiUris.CoreObjectGet,
                        new Dictionary<string, object?> { ["waql"] = "$ from type Project" },
                        new Dictionary<string, object?> { ["return"] = new[] { "id" } },
                        CancellationToken.None)
                    .ConfigureAwait(false);
                if (!result.TryGetProperty("return", out var arr)
                    || arr.ValueKind != JsonValueKind.Array
                    || arr.GetArrayLength() == 0)
                {
                    return;
                }
            }
            catch (WaapiException ex) when (
                ex.Message.Contains(WaapiUris.Locked, StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("exclusive lock", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("in progress", StringComparison.OrdinalIgnoreCase))
            {
                // クローズ進行中。待って再確認する。
            }
            catch (WaapiException)
            {
                return;
            }
            catch (Exception ex) when (IsTransientHttpError(ex))
            {
                // クローズ中は HTTP 接続自体が一瞬落ちることがある。待って再確認する。
            }

            await Task.Delay(500, CancellationToken.None).ConfigureAwait(false);
        }

        throw new InvalidOperationException(UiStrings.ErrProjectCloseTimeout);
    }

    private static async Task WaitForProjectLoadedAsync(WaapiHttpClient client, string projectPath)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(120);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var result = await client.CallAsync(
                        WaapiUris.CoreObjectGet,
                        new Dictionary<string, object?> { ["waql"] = "$ from type Project" },
                        new Dictionary<string, object?> { ["return"] = new[] { "id", "filePath" } },
                        CancellationToken.None)
                    .ConfigureAwait(false);
                if (result.TryGetProperty("return", out var arr)
                    && arr.ValueKind == JsonValueKind.Array
                    && arr.GetArrayLength() > 0
                    && arr[0].TryGetProperty("filePath", out var pathEl)
                    && string.Equals(pathEl.GetString(), projectPath, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            catch (WaapiException)
            {
                // ロック中／ロード中。待って再確認する。
            }
            catch (Exception ex) when (IsTransientHttpError(ex))
            {
                // ロード中は HTTP 接続自体が一瞬落ちることがある。待って再確認する。
            }

            await Task.Delay(500, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static async Task<JsonElement> CallWithLockRetryAsync(
        WaapiHttpClient client,
        string uri,
        object? args = null,
        object? options = null)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(90);
        while (true)
        {
            try
            {
                return await client.CallAsync(uri, args, options, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (WaapiException ex) when (
                DateTime.UtcNow < deadline
                && (ex.Message.Contains(WaapiUris.Locked, StringComparison.OrdinalIgnoreCase)
                    || ex.Message.Contains("exclusive lock", StringComparison.OrdinalIgnoreCase)))
            {
                await Task.Delay(500, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (
                DateTime.UtcNow < deadline && IsTransientHttpError(ex))
            {
                await Task.Delay(500, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static async Task<string?> QuerySingleReturnStringAsync(
        WaapiHttpClient client,
        string waql,
        string field,
        CancellationToken cancellationToken)
    {
        var result = await client.CallAsync(
                WaapiUris.CoreObjectGet,
                new Dictionary<string, object?> { ["waql"] = waql },
                new Dictionary<string, object?> { ["return"] = new[] { "id", field } },
                cancellationToken)
            .ConfigureAwait(false);
        if (!result.TryGetProperty("return", out var arr)
            || arr.ValueKind != JsonValueKind.Array
            || arr.GetArrayLength() == 0)
        {
            return null;
        }

        return arr[0].TryGetProperty(field, out var el) ? el.GetString() : null;
    }

    private static async Task<double?> QueryClipReal64Async(
        WaapiHttpClient client,
        string clipId,
        string returnField)
    {
        var result = await CallWithLockRetryAsync(
                client,
                WaapiUris.CoreObjectGet,
                new Dictionary<string, object?> { ["waql"] = $"$ \"{clipId}\"" },
                new Dictionary<string, object?> { ["return"] = new[] { "id", returnField } })
            .ConfigureAwait(false);
        if (!result.TryGetProperty("return", out var arr)
            || arr.ValueKind != JsonValueKind.Array
            || arr.GetArrayLength() == 0)
        {
            return null;
        }

        return arr[0].TryGetProperty(returnField, out var el)
               && el.ValueKind == JsonValueKind.Number
            ? el.GetDouble()
            : null;
    }

    private static string EscapeWaqlString(string value) =>
        value.Replace("\"", "\\\"", StringComparison.Ordinal);
}
