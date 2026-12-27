using MgaSonicAnvil.Audio;

namespace MgaSonicAnvil.Wwise;

/// <summary>F3 レイヤーミュージック EXPORT の入力 1 レーン分。</summary>
internal readonly record struct LayerMusicExportTrackInput(
    AudioDocument Document,
    string DisplayName,
    float VolumeLinear);

/// <summary>レイヤー構造 EXPORT のレーン定義（1 レーン＝1 WAV＝各セグメントの 1 Music Track）。</summary>
internal sealed class LayerMusicTrackPlan
{
    public required int TrackIndex { get; init; }
    public required string TrackName { get; init; }
    public required string ExportFileName { get; init; }
    public required AudioDocument Document { get; init; }
    public required double MakeUpGainDb { get; init; }
    public string? LayerStateName { get; init; }
}

/// <summary>Music Segment 内の 1 Music Track の切り出し区間。</summary>
internal sealed class LayerMusicSegmentTrackPlan
{
    public required LayerMusicTrackPlan Track { get; init; }
    public required long StartFrame { get; init; }
    public required long EndFrame { get; init; }
}

/// <summary>レイヤー構造 EXPORT の Music Segment 1 つ分。</summary>
internal sealed class LayerMusicSegmentPlan
{
    public required string Name { get; init; }
    public required long StartFrame { get; init; }
    public required long EndFrame { get; init; }
    public required long EntryCueFrame { get; init; }
    public required long ExitCueFrame { get; init; }
    public required bool LoopInfinite { get; init; }
    public required IReadOnlyList<LayerMusicSegmentTrackPlan> Tracks { get; init; }

    public long FrameCount => Math.Max(0, EndFrame - StartFrame);

    public double DurationMs(int sampleRate) => FrameCount * 1000d / sampleRate;

    public double EntryCueMs(int sampleRate) =>
        Math.Max(0d, (EntryCueFrame - StartFrame) * 1000d / sampleRate);

    public double ExitCueMs(int sampleRate) =>
        Math.Max(0d, (ExitCueFrame - StartFrame) * 1000d / sampleRate);
}

/// <summary>
/// レイヤー切替用 State Group の計画（2 レーン以上時）。
/// <para>
/// <c>Name</c> は State Group に使える ASCII 名ならコンテナ名（記号は <c>_</c> 正規化）、
/// 非 ASCII や先頭数字を含むときは <c>Music_1</c>（既存と衝突時はインポート時に繰り上げ）。
/// </para>
/// </summary>
internal sealed class LayerMusicStateGroupPlan
{
    public required string Name { get; set; }
    public required bool UsesFallbackName { get; init; }
    public required IReadOnlyList<string> StateNames { get; init; }
    public required double DefaultTransitionSeconds { get; init; }
    public required bool AdditiveLayers { get; init; }
}

/// <summary>F3 レイヤーミュージックの Wwise EXPORT 計画。</summary>
internal sealed class LayerMusicPlan
{
    public required string ContainerName { get; init; }
    public required int SampleRate { get; init; }
    public required IReadOnlyList<LayerMusicTrackPlan> Tracks { get; init; }
    public required IReadOnlyList<LayerMusicSegmentPlan> Segments { get; init; }
    public LayerMusicStateGroupPlan? StateGroup { get; init; }
}
