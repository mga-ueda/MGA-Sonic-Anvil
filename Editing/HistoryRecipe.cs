using System.Text.Json.Serialization;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.Editing;

internal sealed class HistoryRecipe
{
    public string Kind { get; set; } = "";

    public int SourceRate { get; set; }

    public long Start { get; set; }

    public long End { get; set; }

    public long Frame { get; set; }

    public long Playhead { get; set; }

    public long Delta { get; set; }

    public int Value { get; set; }

    /// <summary>1 始まり。0 は全チャンネル（旧レシピ）。</summary>
    public int Channel { get; set; }

    /// <summary>複数ソロ。0 は <see cref="Channel"/> を使う。</summary>
    public int ChannelMask { get; set; }

    public double Amount { get; set; }

    /// <summary>無音検出のクローズスレッショルドなど、第2の dB。</summary>
    public double Amount2 { get; set; }

    public string Text { get; set; } = "";

    public bool Flag { get; set; }

    /// <summary>無音検出のリンク。true なら Amount2 を無視して Amount を使う。</summary>
    public bool Flag2 { get; set; }

    /// <summary>無音検出: 次のゲートまでの最小時間 (ms)。</summary>
    public int Timing0 { get; set; }

    /// <summary>無音検出: クローズまでの最小時間 (ms)。</summary>
    public int Timing1 { get; set; }

    /// <summary>無音検出: プリロール (ms)。</summary>
    public int Timing2 { get; set; }

    /// <summary>無音検出: ポストロール (ms)。</summary>
    public int Timing3 { get; set; }

    public long[] Frames { get; set; } = [];

    public long[] Starts { get; set; } = [];

    public long[] Ends { get; set; } = [];

    public string[] Names { get; set; } = [];

    public string[] Comments { get; set; } = [];

    public float[] ClipSamples { get; set; } = [];

    public int ClipChannels { get; set; }

    public int ClipRate { get; set; }

    public long[] ClipMarkerFrames { get; set; } = [];

    public string[] ClipMarkerComments { get; set; } = [];

    public long[] ClipRegionStarts { get; set; } = [];

    public long[] ClipRegionEnds { get; set; } = [];

    public string[] ClipRegionNames { get; set; } = [];
}

internal sealed class HistorySessionSnapshot
{
    public int CurrentIndex { get; set; }

    public int CleanIndex { get; set; }

    public bool CleanValid { get; set; } = true;

    public HistoryRecipe[] Recipes { get; set; } = [];
}

[JsonSerializable(typeof(HistorySessionSnapshot))]
[JsonSerializable(typeof(HistoryRecipe))]
[JsonSourceGenerationOptions(WriteIndented = false)]
internal partial class HistorySessionJsonContext : JsonSerializerContext;

internal static class HistoryRecipes
{
    public const string FadeIn = "FadeIn";
    public const string FadeOut = "FadeOut";
    public const string FadeAround = "FadeAround";
    public const string Normalize = "Normalize";
    public const string Gain = "Gain";
    public const string PenGain = "PenGain";
    public const string PitchShift = "PitchShift";
    public const string PitchCurve = "PitchCurve";
    public const string VolumeCurve = "VolumeCurve";
    public const string TimeStretch = "TimeStretch";
    public const string Reverse = "Reverse";
    public const string NormalizePerRegion = "NormalizePerRegion";
    public const string Delete = "Delete";
    public const string Trim = "Trim";
    public const string DeleteSilence = "DeleteSilence";
    public const string InsertSilence = "InsertSilence";
    public const string SilenceSelection = "SilenceSelection";
    public const string Paste = "Paste";
    public const string Record = "Record";
    public const string SetSampleLoop = "SetSampleLoop";
    public const string SetRegion = "SetRegion";
    public const string RemoveRegions = "RemoveRegions";
    public const string ClearAllRegions = "ClearAllRegions";
    public const string AddMarker = "AddMarker";
    public const string ReplaceMarkers = "ReplaceMarkers";
    public const string ReplaceRegions = "ReplaceRegions";
    public const string MarkerComment = "MarkerComment";
    public const string RegionName = "RegionName";
    public const string RemoveMarkers = "RemoveMarkers";
    public const string ClearAllMarkers = "ClearAllMarkers";
    public const string MoveMarkers = "MoveMarkers";
    public const string MoveTimeline = "MoveTimeline";
    public const string ConvertRate = "ConvertRate";
    public const string ConvertBits = "ConvertBits";
    public const string ConvertChannels = "ConvertChannels";
    public const string LoopMix = "LoopMix";

    private static readonly HashSet<string> KnownKinds = new(StringComparer.Ordinal)
    {
        FadeIn,
        FadeOut,
        FadeAround,
        Normalize,
        Gain,
        PenGain,
        PitchShift,
        PitchCurve,
        VolumeCurve,
        TimeStretch,
        Reverse,
        NormalizePerRegion,
        Delete,
        Trim,
        DeleteSilence,
        InsertSilence,
        SilenceSelection,
        Paste,
        Record,
        SetSampleLoop,
        SetRegion,
        RemoveRegions,
        ClearAllRegions,
        AddMarker,
        ReplaceMarkers,
        ReplaceRegions,
        MarkerComment,
        RegionName,
        RemoveMarkers,
        ClearAllMarkers,
        MoveMarkers,
        MoveTimeline,
        ConvertRate,
        ConvertBits,
        ConvertChannels,
        LoopMix,
    };

    private static readonly HashSet<string> SampleKinds = new(StringComparer.Ordinal)
    {
        FadeIn,
        FadeOut,
        FadeAround,
        Normalize,
        Gain,
        PenGain,
        PitchShift,
        PitchCurve,
        VolumeCurve,
        TimeStretch,
        Reverse,
        NormalizePerRegion,
        Delete,
        Trim,
        DeleteSilence,
        InsertSilence,
        SilenceSelection,
        Paste,
        Record,
        ConvertRate,
        ConvertBits,
        ConvertChannels,
        LoopMix,
    };

    public static bool IsKnownKind(string? kind) =>
        kind is { Length: > 0 } && KnownKinds.Contains(kind);

    public static bool CanImport(HistorySessionSnapshot? snapshot) =>
        snapshot?.Recipes is { Length: > 0 } recipes
        && recipes.All(recipe => IsKnownKind(recipe.Kind));

    public static bool AffectsSamples(HistoryRecipe recipe) =>
        recipe.Kind is { Length: > 0 } && SampleKinds.Contains(recipe.Kind);

    public static bool AffectsSamples(HistorySessionSnapshot snapshot) =>
        snapshot.Recipes is { Length: > 0 } recipes && recipes.Any(AffectsSamples);

    public static HistoryRecipe Range(
        string kind,
        int sourceRate,
        WaveSelection range,
        int value = 0,
        int channel = ChannelSolo.Off,
        int channelMask = 0) =>
        WithChannel(
            new HistoryRecipe
            {
                Kind = kind,
                SourceRate = sourceRate,
                Start = range.StartFrame,
                End = range.EndFrame,
                Value = value,
            },
            channel,
            channelMask);

    public static HistoryRecipe FromGain(
        int sourceRate,
        WaveSelection range,
        double gainDb,
        int channel = ChannelSolo.Off,
        int channelMask = 0) =>
        WithChannel(
            new HistoryRecipe
            {
                Kind = Gain,
                SourceRate = sourceRate,
                Start = range.StartFrame,
                End = range.EndFrame,
                Amount = gainDb,
            },
            channel,
            channelMask);

    public static HistoryRecipe FromNormalize(
        int sourceRate,
        WaveSelection range,
        NormalizeMode mode,
        double targetDb,
        int channel = ChannelSolo.Off,
        int channelMask = 0) =>
        WithChannel(
            new HistoryRecipe
            {
                Kind = Normalize,
                SourceRate = sourceRate,
                Start = range.StartFrame,
                End = range.EndFrame,
                Value = (int)mode,
                Amount = targetDb,
                Flag = true,
            },
            channel,
            channelMask);

    public static HistoryRecipe FromPitchShift(
        int sourceRate,
        WaveSelection range,
        int semitones,
        bool timeStretch = true,
        int channel = ChannelSolo.Off,
        int channelMask = 0) =>
        WithChannel(
            new HistoryRecipe
            {
                Kind = PitchShift,
                SourceRate = sourceRate,
                Start = range.StartFrame,
                End = range.EndFrame,
                Value = Audio.PitchShift.Snap(semitones),
                Flag = !timeStretch,
            },
            channel,
            channelMask);

    public static HistoryRecipe FromPitchCurve(
        int sourceRate,
        WaveSelection range,
        Audio.PitchCurve curve,
        int edgeFadeMs = ClickGuard.DefaultFadeMilliseconds,
        float documentGainScale = 1f,
        int channel = ChannelSolo.Off,
        int channelMask = 0,
        bool timeStretch = true) =>
        WithChannel(
            new HistoryRecipe
            {
                Kind = PitchCurve,
                SourceRate = sourceRate,
                Start = range.StartFrame,
                End = range.EndFrame,
                Value = (int)curve.DefaultShape,
                Timing0 = ClickGuard.ClampFadeMs(edgeFadeMs),
                Amount = documentGainScale,
                Flag = !timeStretch,
                ClipSamples = curve.ToPackedSamples(),
                Frames = curve.ToShapeIds(),
                ClipChannels = 1,
                ClipRate = sourceRate,
            },
            channel,
            channelMask);

    public static HistoryRecipe FromVolumeCurve(
        int sourceRate,
        WaveSelection range,
        Audio.VolumeCurve curve,
        int channel = ChannelSolo.Off,
        int channelMask = 0) =>
        WithChannel(
            new HistoryRecipe
            {
                Kind = VolumeCurve,
                SourceRate = sourceRate,
                Start = range.StartFrame,
                End = range.EndFrame,
                Value = (int)curve.DefaultShape,
                ClipSamples = curve.ToPackedSamples(),
                Frames = curve.ToShapeIds(),
                ClipChannels = 1,
                ClipRate = sourceRate,
            },
            channel,
            channelMask);

    public static HistoryRecipe FromDeleteSilence(
        int sourceRate,
        WaveSelection range,
        double thresholdDb,
        int channel = ChannelSolo.Off,
        int channelMask = 0,
        int fadeMs = ClickGuard.DefaultFadeMilliseconds,
        bool edgesOnly = false) =>
        FromDeleteSilence(
            sourceRate,
            range,
            SilenceDetectOptions.FromThreshold(thresholdDb, edgesOnly, fadeMs),
            channel,
            channelMask);

    public static HistoryRecipe FromDeleteSilence(
        int sourceRate,
        WaveSelection range,
        SilenceDetectOptions options,
        int channel = ChannelSolo.Off,
        int channelMask = 0)
    {
        options = options.Normalized();
        return WithChannel(
            new HistoryRecipe
            {
                Kind = DeleteSilence,
                SourceRate = sourceRate,
                Start = range.StartFrame,
                End = range.EndFrame,
                Amount = options.OpenThresholdDb,
                Amount2 = options.CloseThresholdDb,
                Value = options.FadeInMs,
                Delta = options.FadeOutMs,
                Flag = options.EdgesOnly,
                Flag2 = options.LinkThresholds,
                Timing0 = options.MinGateMs,
                Timing1 = options.MinCloseMs,
                Timing2 = options.PreRollMs,
                Timing3 = options.PostRollMs,
            },
            channel,
            channelMask);
    }

    public static HistoryRecipe FromInsertSilence(
        int sourceRate,
        long insertFrame,
        double seconds,
        bool edgeFade = false,
        int fadeMs = 0) =>
        new()
        {
            Kind = InsertSilence,
            SourceRate = sourceRate,
            Frame = insertFrame,
            Amount = seconds,
            Flag = edgeFade,
            Value = edgeFade ? fadeMs : 0,
        };

    public static HistoryRecipe FromPenGain(
        int sourceRate,
        long startFrame,
        long endFrame,
        float[] gains,
        int channelMask = 0) =>
        WithChannel(
            new HistoryRecipe
            {
                Kind = PenGain,
                SourceRate = sourceRate,
                Start = startFrame,
                End = endFrame,
                ClipSamples = gains,
                ClipChannels = 1,
                ClipRate = sourceRate,
            },
            ChannelSolo.Off,
            channelMask);

    public static HistoryRecipe FromTimeStretch(
        int sourceRate,
        WaveSelection range,
        double ratio,
        int channel = ChannelSolo.Off,
        int channelMask = 0) =>
        WithChannel(
            new HistoryRecipe
            {
                Kind = TimeStretch,
                SourceRate = sourceRate,
                Start = range.StartFrame,
                End = range.EndFrame,
                Amount = ratio,
            },
            channel,
            channelMask);

    public static IEditCommand? TryCreate(AudioDocument document, HistoryRecipe recipe)
    {
        return recipe.Kind switch
        {
            FadeIn => ProcessEdits.FadeIn(document, RangeOf(recipe), ShapeOf(recipe), channelMask: MaskOf(recipe)),
            FadeOut => ProcessEdits.FadeOut(document, RangeOf(recipe), ShapeOf(recipe), channelMask: MaskOf(recipe)),
            FadeAround => ProcessEdits.FadeAroundPlayhead(
                document,
                RangeOf(recipe),
                recipe.Playhead,
                channelMask: MaskOf(recipe)),
            Normalize => ProcessEdits.Normalize(
                document,
                RangeOf(recipe),
                NormalizeModeOf(recipe),
                NormalizeTargetOf(recipe),
                channelMask: MaskOf(recipe)),
            Gain => ProcessEdits.Gain(document, RangeOf(recipe), recipe.Amount, channelMask: MaskOf(recipe)),
            PenGain => ProcessEdits.PenGain(document, recipe.Start, recipe.ClipSamples, channelMask: MaskOf(recipe)),
            PitchShift => ProcessEdits.PitchShift(
                document,
                RangeOf(recipe),
                recipe.Value,
                timeStretch: !recipe.Flag,
                channelMask: MaskOf(recipe)),
            PitchCurve => ProcessEdits.PitchCurve(
                document,
                RangeOf(recipe),
                Audio.PitchCurve.FromPackedSamples(
                    recipe.ClipSamples,
                    recipe.Frames,
                    FadeCurves.ParseStored(((FadeShape)recipe.Value).ToString())),
                edgeFadeMs: recipe.Timing0 > 0 ? recipe.Timing0 : ClickGuard.DefaultFadeMilliseconds,
                documentGainScale: recipe.Amount > 0 && recipe.Amount <= 1 ? (float)recipe.Amount : 1f,
                channelMask: MaskOf(recipe),
                timeStretch: !recipe.Flag),
            VolumeCurve => ProcessEdits.VolumeCurve(
                document,
                RangeOf(recipe),
                Audio.VolumeCurve.FromPackedSamples(
                    recipe.ClipSamples,
                    recipe.Frames,
                    FadeCurves.ParseStored(((FadeShape)recipe.Value).ToString())),
                channelMask: MaskOf(recipe)),
            TimeStretch => ProcessEdits.TimeStretch(
                document,
                RangeOf(recipe),
                Audio.TimeStretch.DestFrameCountFromRatio((int)RangeOf(recipe).Length, recipe.Amount),
                channelMask: MaskOf(recipe)),
            Reverse => ProcessEdits.Reverse(document, RangeOf(recipe), channelMask: MaskOf(recipe)),
            NormalizePerRegion => ProcessEdits.NormalizePerRegion(
                document,
                RangesOf(recipe),
                channelMask: MaskOf(recipe),
                fadeMs: FadeMsOf(recipe)),
            Delete => ProcessEdits.Delete(document, RangeOf(recipe), channelMask: MaskOf(recipe)),
            Trim => ProcessEdits.Trim(document, RangeOf(recipe)),
            DeleteSilence => ProcessEdits.DeleteSilence(
                document,
                RangeOf(recipe),
                OptionsOf(recipe),
                channelMask: MaskOf(recipe)),
            SilenceSelection => ProcessEdits.SilenceSelection(
                document,
                RangeOf(recipe),
                channelMask: MaskOf(recipe),
                edgeFade: recipe.Flag,
                fadeMs: recipe.Value),
            InsertSilence => ProcessEdits.InsertSilence(
                document,
                recipe.Frame,
                recipe.Amount,
                recipe.Flag,
                recipe.Value),
            Paste => TryPaste(document, recipe),
            Record => TryRecord(document, recipe),
            SetSampleLoop => TrySetSampleLoop(document, recipe),
            LoopMix => TryLoopMix(document, recipe),
            SetRegion => TrySetRegion(document, recipe),
            RemoveRegions => ProcessEdits.RemoveRegions(document, RangesOf(recipe)),
            ClearAllRegions => ProcessEdits.ClearAllRegions(document),
            AddMarker => TryAddMarker(document, recipe),
            ReplaceMarkers => ProcessEdits.ApplyMarkers(document, MarkersOf(recipe.Frames, recipe.Comments)),
            ReplaceRegions => ProcessEdits.ApplyRegions(document, RegionsOf(recipe.Starts, recipe.Ends, recipe.Names)),
            MarkerComment => ProcessEdits.SetMarkerComment(document, recipe.Frame, recipe.Text ?? ""),
            RegionName => ProcessEdits.SetRegionName(document, RangeOf(recipe), recipe.Text ?? ""),
            RemoveMarkers => ProcessEdits.RemoveMarkers(document, recipe.Frames ?? []),
            ClearAllMarkers => ProcessEdits.ClearAllMarkers(document),
            MoveMarkers => ProcessEdits.MoveMarkers(document, recipe.Frames ?? [], recipe.Delta, out _),
            MoveTimeline => TryMoveTimeline(document, recipe),
            ConvertRate => ProcessEdits.ConvertSampleRate(document, recipe.Value, headerOnly: recipe.Flag),
            ConvertBits => ProcessEdits.ConvertBitDepth(document, recipe.Value),
            ConvertChannels => TryConvertChannels(document, recipe),
            _ => null,
        };
    }

    private static WaveSelection RangeOf(HistoryRecipe recipe) =>
        new(recipe.Start, recipe.End);

    private static FadeShape ShapeOf(HistoryRecipe recipe) =>
        Enum.IsDefined(typeof(FadeShape), recipe.Value)
            ? (FadeShape)recipe.Value
            : FadeCurves.Default;

    private static WaveSelection[] RangesOf(HistoryRecipe recipe)
    {
        var starts = recipe.Starts ?? [];
        var ends = recipe.Ends ?? [];
        var count = Math.Min(starts.Length, ends.Length);
        var ranges = new WaveSelection[count];
        for (var i = 0; i < count; i++)
        {
            ranges[i] = new WaveSelection(starts[i], ends[i]);
        }

        return ranges;
    }

    /// <summary>旧レシピ（Flag なし）は Peak −0.1 dB。</summary>
    private static NormalizeMode NormalizeModeOf(HistoryRecipe recipe)
    {
        if (!recipe.Flag)
        {
            return NormalizeMode.Peak;
        }

        return recipe.Value switch
        {
            (int)NormalizeMode.Rms => NormalizeMode.Rms,
            (int)NormalizeMode.Loudness => NormalizeMode.Loudness,
            _ => NormalizeMode.Peak,
        };
    }

    private static double NormalizeTargetOf(HistoryRecipe recipe) =>
        recipe.Flag
            ? recipe.Amount
            : Audio.NormalizeAnalyzer.DefaultPeakTargetDb;

    private static IEditCommand? TryPaste(AudioDocument document, HistoryRecipe recipe)
    {
        var samples = recipe.ClipSamples;
        if (samples is not { Length: > 0 } || recipe.ClipChannels < 1 || recipe.ClipRate < 1)
        {
            return null;
        }

        var clip = new AudioClip(
            samples,
            recipe.ClipChannels,
            recipe.ClipRate,
            MarkersOf(recipe.ClipMarkerFrames, recipe.ClipMarkerComments),
            RegionsOf(recipe.ClipRegionStarts, recipe.ClipRegionEnds, recipe.ClipRegionNames));
        return ProcessEdits.Paste(document, clip, recipe.Frame, channelMask: MaskOf(recipe));
    }

    /// <summary>ClipSamples があれば行列付き。空なら従来の dest ch のみ変換。</summary>
    private static IEditCommand? TryConvertChannels(AudioDocument document, HistoryRecipe recipe)
    {
        var destChannels = recipe.Value;
        if (destChannels < 1)
        {
            return null;
        }

        var gains = recipe.ClipSamples;
        var sourceChannels = recipe.ClipChannels;
        if (gains is { Length: > 0 } && sourceChannels >= 1)
        {
            return ProcessEdits.ConvertChannels(
                document,
                new ChannelMixMatrix(sourceChannels, destChannels, gains));
        }

        return ProcessEdits.ConvertChannels(document, destChannels);
    }

    private static IEditCommand? TrySetSampleLoop(AudioDocument document, HistoryRecipe recipe)
    {
        var after = recipe.Start == recipe.End
            ? WaveSelection.Empty
            : new WaveSelection(recipe.Start, recipe.End).Clamp(document.FrameCount);
        return ProcessEdits.ApplySampleLoop(document, after);
    }

    private static IEditCommand? TryLoopMix(AudioDocument document, HistoryRecipe recipe)
    {
        var state = new CrossfadeEditState
        {
            IsActive = true,
            StartFrame = recipe.Start,
            EndFrame = recipe.End,
            PreCrossfadeFrames = recipe.Frame,
            PostCrossfadeFrames = recipe.Playhead,
            PreOutShape = FadeCurves.ParseStored(((FadeShape)recipe.Value).ToString()),
            PostOutShape = FadeCurves.ParseStored(((FadeShape)recipe.Channel).ToString()),
            TruncateOutside = recipe.Flag,
            DeleteAfterLoop = recipe.Flag2,
        };
        state.PreInShape = recipe.Timing0 > 0
            ? FadeCurves.ParseStored(((FadeShape)(recipe.Timing0 - 1)).ToString())
            : state.PreOutShape;
        state.PostInShape = recipe.Timing1 > 0
            ? FadeCurves.ParseStored(((FadeShape)(recipe.Timing1 - 1)).ToString())
            : state.PostOutShape;
        state.Clamp(document.FrameCount);
        // Amount > 0: 適用時に波形全体をフルスケールへ下げた（旧レシピは 0）。
        return ProcessEdits.ApplyLoopMix(
            document,
            state,
            lowerClippedCrossfade: recipe.Amount > 0,
            out _);
    }

    private static IEditCommand? TrySetRegion(AudioDocument document, HistoryRecipe recipe)
    {
        if (recipe.Start == recipe.End)
        {
            return ProcessEdits.SetRegion(document, WaveSelection.Empty);
        }

        var range = new WaveSelection(recipe.Start, recipe.End);
        if (recipe.Flag)
        {
            return ProcessEdits.RemoveRegions(document, [range]);
        }

        return document.RegionNumber(range) > 0 ? null : ProcessEdits.SetRegion(document, range);
    }

    private static IEditCommand? TryAddMarker(AudioDocument document, HistoryRecipe recipe)
    {
        return document.HasMarkerAt(recipe.Frame)
            ? null
            : ProcessEdits.AddMarker(document, recipe.Frame);
    }

    private static IEditCommand? TryMoveTimeline(AudioDocument document, HistoryRecipe recipe)
    {
        var markersAfter = MarkersOf(recipe.Frames, recipe.Comments);
        var regionsAfter = RegionsOf(recipe.Starts, recipe.Ends, recipe.Names);
        var loopAfter = recipe.Start == recipe.End
            ? WaveSelection.Empty
            : new WaveSelection(recipe.Start, recipe.End);
        return ProcessEdits.ApplyTimeline(document, markersAfter, regionsAfter, loopAfter);
    }

    private static MarkerSnapshot[] MarkersOf(long[]? frames, string[]? comments)
    {
        frames ??= [];
        comments ??= [];
        var markers = new MarkerSnapshot[frames.Length];
        for (var i = 0; i < frames.Length; i++)
        {
            markers[i] = new MarkerSnapshot(frames[i], i < comments.Length ? comments[i] : "");
        }

        return markers;
    }

    private static WaveRegion[] RegionsOf(long[]? starts, long[]? ends, string[]? names)
    {
        starts ??= [];
        ends ??= [];
        names ??= [];
        if (starts.Length == 0 || starts.Length != ends.Length)
        {
            return [];
        }

        var regions = new WaveRegion[starts.Length];
        for (var i = 0; i < starts.Length; i++)
        {
            regions[i] = new WaveRegion(
                new WaveSelection(starts[i], ends[i]),
                i < names.Length ? names[i] : "");
        }

        return regions;
    }

    private static IEditCommand? TryRecord(AudioDocument document, HistoryRecipe recipe)
    {
        var samples = recipe.ClipSamples;
        if (samples is not { Length: > 0 } || recipe.ClipChannels < 1)
        {
            return null;
        }

        if (recipe.ClipRate > 0 && recipe.ClipRate != document.SampleRate)
        {
            samples = FormatConvert.Resample(samples, recipe.ClipChannels, recipe.ClipRate, document.SampleRate);
        }

        if (recipe.ClipChannels != document.Channels)
        {
            samples = new AudioClip(samples, recipe.ClipChannels, document.SampleRate).AdaptTo(document.Channels);
        }

        return ProcessEdits.RecordOverwrite(document, recipe.Frame, samples);
    }

    public static HistoryRecipe FromRecord(int sourceRate, long startFrame, float[] take, int channels) =>
        new()
        {
            Kind = Record,
            SourceRate = sourceRate,
            Frame = startFrame,
            ClipSamples = take,
            ClipChannels = channels,
            ClipRate = sourceRate,
        };

    public static HistoryRecipe FromPaste(
        int sourceRate,
        long insertFrame,
        AudioClip clip,
        int channel = ChannelSolo.Off,
        int channelMask = 0) =>
        WithChannel(
            new HistoryRecipe
            {
                Kind = Paste,
                SourceRate = sourceRate,
                Frame = insertFrame,
                ClipSamples = clip.Interleaved,
                ClipChannels = clip.Channels,
                ClipRate = clip.SampleRate,
                ClipMarkerFrames = clip.Markers.Select(item => item.Frame).ToArray(),
                ClipMarkerComments = clip.Markers.Select(item => item.Comment ?? "").ToArray(),
                ClipRegionStarts = clip.Regions.Select(item => item.StartFrame).ToArray(),
                ClipRegionEnds = clip.Regions.Select(item => item.EndFrame).ToArray(),
                ClipRegionNames = clip.Regions.Select(item => item.Name).ToArray(),
            },
            channel,
            channelMask);

    private static HistoryRecipe WithChannel(HistoryRecipe recipe, int channel, int channelMask = 0)
    {
        if (channelMask != 0 && ChannelSolo.Count(channelMask) > 1)
        {
            recipe.Channel = 0;
            recipe.ChannelMask = channelMask;
            return recipe;
        }

        recipe.Channel = channel < 0 ? 0 : channel + 1;
        if (recipe.Channel == 0 && channelMask != 0)
        {
            var primary = ChannelSolo.Primary(channelMask);
            recipe.Channel = primary < 0 ? 0 : primary + 1;
        }

        recipe.ChannelMask = 0;
        return recipe;
    }

    internal static int MaskOf(HistoryRecipe recipe)
    {
        if (recipe.ChannelMask != 0)
        {
            return recipe.ChannelMask;
        }

        return recipe.Channel <= 0 ? 0 : 1 << (recipe.Channel - 1);
    }

    public static HistoryRecipe FromMarkers(string kind, int sourceRate, IReadOnlyList<long> frames, long delta = 0) =>
        new()
        {
            Kind = kind,
            SourceRate = sourceRate,
            Frames = [.. frames],
            Delta = delta,
        };

    public static HistoryRecipe FromMarkerSnapshots(
        string kind,
        int sourceRate,
        IReadOnlyList<MarkerSnapshot> markers) =>
        new()
        {
            Kind = kind,
            SourceRate = sourceRate,
            Frames = markers.Select(item => item.Frame).ToArray(),
            Comments = markers.Select(item => item.Comment ?? "").ToArray(),
        };

    public static HistoryRecipe FromRegionSnapshots(
        string kind,
        int sourceRate,
        IReadOnlyList<WaveRegion> regions) =>
        new()
        {
            Kind = kind,
            SourceRate = sourceRate,
            Starts = regions.Select(item => item.StartFrame).ToArray(),
            Ends = regions.Select(item => item.EndFrame).ToArray(),
            Names = regions.Select(item => item.Name ?? "").ToArray(),
        };

    public static HistoryRecipe FromRanges(string kind, int sourceRate, IReadOnlyList<WaveSelection> ranges) =>
        new()
        {
            Kind = kind,
            SourceRate = sourceRate,
            Starts = ranges.Select(item => item.StartFrame).ToArray(),
            Ends = ranges.Select(item => item.EndFrame).ToArray(),
        };

    public static HistoryRecipe FromRegionEdits(
        string kind,
        int sourceRate,
        IReadOnlyList<WaveSelection> ranges,
        int channel = ChannelSolo.Off,
        int channelMask = 0,
        int fadeMs = ClickGuard.DefaultFadeMilliseconds)
    {
        var recipe = FromRanges(kind, sourceRate, ranges);
        recipe.Value = ClickGuard.ClampFadeMs(fadeMs);
        return WithChannel(recipe, channel, channelMask);
    }

    internal static int FadeMsOf(HistoryRecipe recipe) =>
        recipe.Value > 0
            ? ClickGuard.ClampFadeMs(recipe.Value)
            : ClickGuard.DefaultFadeMilliseconds;

    internal static SilenceDetectOptions OptionsOf(HistoryRecipe recipe)
    {
        var open = SilentSkip.ClampThresholdDb(recipe.Amount);
        var linked = recipe.Flag2 || recipe.Amount2 == 0;
        var close = linked
            ? open
            : SilentSkip.ClampThresholdDb(recipe.Amount2);
        // 旧レシピは Timing / Amount2 / Flag2 未保存。ピークカバー境界互換で再現する。
        var hasTiming = recipe.Timing0 != 0 || recipe.Timing1 != 0 || recipe.Timing2 != 0 || recipe.Timing3 != 0
            || recipe.Amount2 != 0 || recipe.Flag2;
        var isNewDetect = recipe.Amount2 != 0 || recipe.Flag2;
        var fadeIn = isNewDetect || recipe.Value > 0
            ? SilenceDetectOptions.ClampFadeMs(recipe.Value)
            : SilenceDetectOptions.DefaultFadeMs;
        var fadeOut = isNewDetect
            ? SilenceDetectOptions.ClampFadeMs((int)recipe.Delta)
            : fadeIn;
        return new SilenceDetectOptions(
            open,
            close,
            LinkThresholds: linked,
            hasTiming ? recipe.Timing0 : 0,
            hasTiming ? recipe.Timing1 : 0,
            recipe.Timing2,
            recipe.Timing3,
            recipe.Flag,
            fadeIn,
            fadeOut).Normalized();
    }

    public static HistoryRecipe FromTimeline(
        int sourceRate,
        MarkerSnapshot[] markers,
        WaveRegion[] regions,
        WaveSelection loop) =>
        new()
        {
            Kind = MoveTimeline,
            SourceRate = sourceRate,
            Frames = markers.Select(item => item.Frame).ToArray(),
            Comments = markers.Select(item => item.Comment ?? "").ToArray(),
            Starts = regions.Select(item => item.StartFrame).ToArray(),
            Ends = regions.Select(item => item.EndFrame).ToArray(),
            Names = regions.Select(item => item.Name).ToArray(),
            Start = loop.StartFrame,
            End = loop.EndFrame,
        };
}
