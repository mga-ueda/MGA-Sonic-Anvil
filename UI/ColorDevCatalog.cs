using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

/// <summary>
/// 色パネルのグループ。重要度・色面積の大きい順（共通土台 → 環境ウォッシュ → 編集面 → 細部）。
/// </summary>
internal enum ColorDevGroup
{
    Shared,
    AmbientWash,
    Waveform,
    Overview,
    Guides,
    Selection,
    SampleLoop,
    Crossfade,
    Region,
    Marker,
    Loudness,
    Meter,
    VectorScope,
    Player,
    Transport,
    StatusBar,
    Dialog,
    Other,
}

/// <summary>色パネルのグループ分けと検索。</summary>
internal static class ColorDevCatalog
{
    private static readonly Dictionary<string, ColorDevGroup> Groups = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, int> Ranks = new(StringComparer.OrdinalIgnoreCase);

    static ColorDevCatalog()
    {
        var catalog = new (string Key, ColorDevGroup Group)[]
        {
            ("SurfaceBackBrush", ColorDevGroup.Shared),
            ("ChromeBackBrush", ColorDevGroup.Shared),
            ("ChromeBorderBrush", ColorDevGroup.Shared),
            ("ChromeMidBrush", ColorDevGroup.Shared),
            ("ChromeDimBrush", ColorDevGroup.Shared),
            ("PrimaryForeBrush", ColorDevGroup.Shared),
            ("MutedForeBrush", ColorDevGroup.Shared),
            ("AccentCyanBrush", ColorDevGroup.Shared),
            ("DirtyAccentBrush", ColorDevGroup.Shared),
            ("ScrollThumbBackBrush", ColorDevGroup.Shared),
            ("ScrollThumbHoverBackBrush", ColorDevGroup.Shared),
            ("ScrollThumbPressedBackBrush", ColorDevGroup.Shared),
            ("ScrollThumbGripBrush", ColorDevGroup.Shared),
            ("ControlHoverBorderBrush", ColorDevGroup.Shared),
            ("MenuSeparatorBrush", ColorDevGroup.Shared),
            ("MenuHighlightBackBrush", ColorDevGroup.Shared),
            ("TypeaheadHitBackBrush", ColorDevGroup.Shared),
            ("TypeaheadHitForeBrush", ColorDevGroup.Shared),
            ("UiDropShadowBrush", ColorDevGroup.Shared),
            ("MenuDisabledForeBrush", ColorDevGroup.Shared),
            ("MainMenuBarBackBrush", ColorDevGroup.Shared),
            ("MenuListBackBrush", ColorDevGroup.Shared),
            ("MenuPopupBackBrush", ColorDevGroup.Shared),

            ("PlayerFallbackWashNavyBrush", ColorDevGroup.AmbientWash),
            ("PlayerFallbackWashBlueBrush", ColorDevGroup.AmbientWash),
            ("PlayerFallbackWashCyanBrush", ColorDevGroup.AmbientWash),
            ("PlayerGlowVeilBrush", ColorDevGroup.AmbientWash),

            ("WaveformBackBrush", ColorDevGroup.Waveform),
            ("WaveformRecordBackBrush", ColorDevGroup.Waveform),
            ("WaveFillBrush", ColorDevGroup.Waveform),
            ("WavePreviewClipBrush", ColorDevGroup.Waveform),
            ("VolumeCurveLineBrush", ColorDevGroup.Waveform),
            ("VolumeCurveTimeGuideBrush", ColorDevGroup.Waveform),
            ("VolumeCurvePointFillBrush", ColorDevGroup.Waveform),
            ("VolumeCurvePointLabelBrush", ColorDevGroup.Waveform),
            ("VolumeCurveSelectedPointStrokeBrush", ColorDevGroup.Waveform),
            ("VolumeCurveDbGridBrush", ColorDevGroup.Waveform),
            ("PitchCurveLabelBackBrush", ColorDevGroup.Waveform),
            ("PitchCurveKeyWhiteBrush", ColorDevGroup.Waveform),
            ("PitchCurveKeyBlackBrush", ColorDevGroup.Waveform),
            ("PitchCurveKeyBorderBrush", ColorDevGroup.Waveform),
            ("PitchCurveGridBrush", ColorDevGroup.Waveform),
            ("PitchCurveOctaveGridBrush", ColorDevGroup.Waveform),
            ("WaveFillOverlayBrush", ColorDevGroup.Waveform),
            ("WaveZeroLineBrush", ColorDevGroup.Waveform),
            ("DocumentTabIdleBackBrush", ColorDevGroup.Waveform),
            ("DocumentTabSelectedBackBrush", ColorDevGroup.Waveform),
            ("DocumentTabSelectedDirtyBackBrush", ColorDevGroup.Waveform),
            ("DocumentTabSelectedForeBrush", ColorDevGroup.Waveform),
            ("WaveformTileDividerBrush", ColorDevGroup.Waveform),
            ("TileSearchVeilBrush", ColorDevGroup.Waveform),
            ("TimelineWellBackBrush", ColorDevGroup.Waveform),
            ("ChannelLabelOnTintForeBrush", ColorDevGroup.Waveform),
            ("DbScaleForeBrush", ColorDevGroup.Waveform),
            ("SpectrogramGridBrush", ColorDevGroup.Waveform),
            ("SpectrogramSelectionFillBrush", ColorDevGroup.Waveform),
            ("SpectrogramScaleForeBrush", ColorDevGroup.Waveform),
            ("SpectrogramScaleEdgeBrush", ColorDevGroup.Waveform),
            ("SpectrogramBoostThumbFillBrush", ColorDevGroup.Waveform),
            ("SpectrogramBoostThumbStrokeBrush", ColorDevGroup.Waveform),
            ("SpectrogramBoostThumbHoverFillBrush", ColorDevGroup.Waveform),
            ("SpectrogramBoostThumbHoverStrokeBrush", ColorDevGroup.Waveform),

            ("OverviewOutsideFillBrush", ColorDevGroup.Overview),

            ("PlayheadBrush", ColorDevGroup.Guides),
            ("SeekExitBrush", ColorDevGroup.Guides),
            ("MouseGuideBrush", ColorDevGroup.Guides),
            ("MouseGuideOnSelectionBrush", ColorDevGroup.Guides),

            ("WaveSelectionBackBrush", ColorDevGroup.Selection),
            ("WaveSelectionWaveFillBrush", ColorDevGroup.Selection),
            ("WaveSelectionFillBrush", ColorDevGroup.Selection),
            ("LoopRangeFillBrush", ColorDevGroup.Selection),

            ("SampleLoopTimelineBrush", ColorDevGroup.SampleLoop),
            ("SampleLoopGripBrush", ColorDevGroup.SampleLoop),
            ("SampleLoopWaveFillBrush", ColorDevGroup.SampleLoop),
            ("SampleLoopTimeLabelForeBrush", ColorDevGroup.SampleLoop),

            ("CrossfadePreBrush", ColorDevGroup.Crossfade),
            ("CrossfadePostBrush", ColorDevGroup.Crossfade),

            ("RegionTimelineBrush", ColorDevGroup.Region),
            ("RegionWaveFillBrush", ColorDevGroup.Region),
            ("RegionTimeLabelForeBrush", ColorDevGroup.Region),
            ("RegionWaveFillAnacrusisBrush", ColorDevGroup.Region),
            ("RegionWaveFillLoopBrush", ColorDevGroup.Region),
            ("RegionWaveFillExitBrush", ColorDevGroup.Region),
            ("RegionWaveFillExcludedBrush", ColorDevGroup.Region),

            ("MarkerBrush", ColorDevGroup.Marker),
            ("MarkerSelectedBrush", ColorDevGroup.Marker),
            ("MarkerSelectedBorderBrush", ColorDevGroup.Marker),
            ("MarkerLabelForeBrush", ColorDevGroup.Marker),
            ("MarkerRoleForeAnacrusisBrush", ColorDevGroup.Marker),
            ("MarkerRoleForeLoopBrush", ColorDevGroup.Marker),
            ("MarkerRoleForeExitBrush", ColorDevGroup.Marker),
            ("MarkerRoleForeExcludedBrush", ColorDevGroup.Marker),

            ("LoudnessWaveFillBrush", ColorDevGroup.Loudness),
            ("LoudnessGridBrush", ColorDevGroup.Loudness),
            ("LoudnessTargetLineBrush", ColorDevGroup.Loudness),
            ("LoudnessSafeBrush", ColorDevGroup.Loudness),
            ("LoudnessCautionBrush", ColorDevGroup.Loudness),
            ("LoudnessDangerBrush", ColorDevGroup.Loudness),
            ("LoudnessChipForeBrush", ColorDevGroup.Loudness),

            ("LevelGradFloorBrush", ColorDevGroup.Meter),
            ("LevelGradLowBrush", ColorDevGroup.Meter),
            ("LevelGradMidBrush", ColorDevGroup.Meter),
            ("LevelGradHighBrush", ColorDevGroup.Meter),
            ("LevelGradCeilBrush", ColorDevGroup.Meter),
            ("LevelMeterTrackBackBrush", ColorDevGroup.Meter),
            ("LevelMeterTrackBorderBrush", ColorDevGroup.Meter),
            ("LevelMeterHoldBorderBrush", ColorDevGroup.Meter),
            ("LevelMeterTickBrush", ColorDevGroup.Meter),
            ("LevelMeterClipOffBrush", ColorDevGroup.Meter),
            ("LevelMeterClipOffBorderBrush", ColorDevGroup.Meter),
            ("LevelMeterClipOnBrush", ColorDevGroup.Meter),
            ("LevelMeterClipOnOverlayBrush", ColorDevGroup.Meter),
            ("SurroundHullStrokeBrush", ColorDevGroup.Meter),
            ("SurroundLfeRimBrush", ColorDevGroup.Meter),

            ("VectorScopeBackBrush", ColorDevGroup.VectorScope),
            ("VectorScopeTraceBrush", ColorDevGroup.VectorScope),
            ("VectorScopeGridBrush", ColorDevGroup.VectorScope),
            ("VectorScopeCorrelationBrush", ColorDevGroup.VectorScope),

            ("PlayerJacketReflectionBrush", ColorDevGroup.Player),
            ("PlayerPaneFocusLineBrush", ColorDevGroup.Player),
            ("PlayerSelectionFillBrush", ColorDevGroup.Player),
            ("PlayerHoverFillBrush", ColorDevGroup.Player),
            ("PlayerComboFillBrush", ColorDevGroup.Player),
            ("PlayerComboHoverFillBrush", ColorDevGroup.Player),
            ("PlayerComboDisabledFillBrush", ColorDevGroup.Player),
            ("PlayerComboDropFillBrush", ColorDevGroup.Player),
            ("PlayerComboDropBorderBrush", ColorDevGroup.Player),
            ("PlayerWaveFillBrush", ColorDevGroup.Player),
            ("PlayerAbInBrush", ColorDevGroup.Player),
            ("PlayerAbOutBrush", ColorDevGroup.Player),
            ("PlayerFormatMismatchForeBrush", ColorDevGroup.Player),
            ("PlayerVideoOverlayForeBrush", ColorDevGroup.Player),
            ("PlayerVideoOverlayShadowBrush", ColorDevGroup.Player),
            ("PlayerVideoSeekTrackBrush", ColorDevGroup.Player),
            ("PlayerVideoSeekPlayedBrush", ColorDevGroup.Player),
            ("PlayerWaveSelectionEmptyBrush", ColorDevGroup.Player),
            ("PlayerLevelMeterTrackBorderBrush", ColorDevGroup.Player),
            ("PlayerLevelMeterTickBrush", ColorDevGroup.Player),
            ("PlayerVectorScopeGridBrush", ColorDevGroup.Player),
            ("PlayerSurroundHullStrokeBrush", ColorDevGroup.Player),
            ("PlayerLatchToggleOffBackBrush", ColorDevGroup.Player),
            ("PlayerLatchToggleOffHoverBackBrush", ColorDevGroup.Player),
            ("PlayerLatchToggleOnBackBrush", ColorDevGroup.Player),
            ("PlayerLatchToggleOnHoverBackBrush", ColorDevGroup.Player),

            ("TransportBackBrush", ColorDevGroup.Transport),
            ("TransportToolbarGroupVeilBrush", ColorDevGroup.Transport),
            ("TransportToolbarSectionSeparatorBrush", ColorDevGroup.Transport),
            ("ProjectBarBackBrush", ColorDevGroup.Transport),
            ("TransportForeBrush", ColorDevGroup.Transport),
            ("TransportDisabledForeBrush", ColorDevGroup.Transport),
            ("TransportHoverBackBrush", ColorDevGroup.Transport),
            ("TransportPressedBackBrush", ColorDevGroup.Transport),
            ("RecordLatchForeBrush", ColorDevGroup.Transport),
            ("MonitorLatchBpmOnBrush", ColorDevGroup.Transport),
            ("MonitorLatchMonoOnBrush", ColorDevGroup.Transport),
            ("MonitorLatchDimOnBrush", ColorDevGroup.Transport),
            ("MonitorLatchLowCutOnBrush", ColorDevGroup.Transport),
            ("TransportColorPaletteRedBrush", ColorDevGroup.Transport),
            ("TransportColorPaletteGreenBrush", ColorDevGroup.Transport),
            ("TransportColorPaletteBlueBrush", ColorDevGroup.Transport),
            ("HistoryStripBackBrush", ColorDevGroup.Transport),
            ("HistoryStripHoverBackBrush", ColorDevGroup.Transport),
            ("HistoryStripCurrentForeBrush", ColorDevGroup.Transport),
            ("HistoryStripPastForeBrush", ColorDevGroup.Transport),
            ("HistoryStripFutureForeBrush", ColorDevGroup.Transport),
            ("VstInsertSlotDropBackBrush", ColorDevGroup.Transport),
            ("VstInsertSlotEmptyFillBrush", ColorDevGroup.Transport),
            ("VstInsertSlotEmptyFocusFillBrush", ColorDevGroup.Transport),
            ("VstInsertSlotEmptyHoverFillBrush", ColorDevGroup.Transport),
            ("VstInsertSlotEmptyBackBrush", ColorDevGroup.Transport),
            ("VstInsertSlotEmptyHoverBackBrush", ColorDevGroup.Transport),
            ("VstInsertSlotEmptyPressedBackBrush", ColorDevGroup.Transport),
            ("VstInsertSlotEmptyForeBrush", ColorDevGroup.Transport),
            ("VstInsertSlotFilledFillBrush", ColorDevGroup.Transport),
            ("VstInsertSlotFilledFocusFillBrush", ColorDevGroup.Transport),
            ("VstInsertSlotFilledHoverFillBrush", ColorDevGroup.Transport),
            ("VstInsertSlotFilledBackBrush", ColorDevGroup.Transport),
            ("VstInsertSlotFilledHoverBackBrush", ColorDevGroup.Transport),
            ("VstInsertSlotFilledPressedBackBrush", ColorDevGroup.Transport),
            ("VstInsertSlotFilledForeBrush", ColorDevGroup.Transport),
            ("VstInsertSlotPersistFillBrush", ColorDevGroup.Transport),
            ("VstInsertSlotPersistFocusFillBrush", ColorDevGroup.Transport),
            ("VstInsertSlotPersistHoverFillBrush", ColorDevGroup.Transport),
            ("VstInsertSlotPersistBackBrush", ColorDevGroup.Transport),
            ("VstInsertSlotPersistHoverBackBrush", ColorDevGroup.Transport),
            ("VstInsertSlotPersistPressedBackBrush", ColorDevGroup.Transport),
            ("VstInsertSlotPersistForeBrush", ColorDevGroup.Transport),
            ("ActionCopyrightForeBrush", ColorDevGroup.Transport),
            ("ActionLinkForeBrush", ColorDevGroup.Transport),
            ("ActionLinkHoverForeBrush", ColorDevGroup.Transport),
            ("LatchToggleOffBackBrush", ColorDevGroup.Transport),
            ("LatchToggleOffHoverBackBrush", ColorDevGroup.Transport),
            ("LatchToggleOffForeBrush", ColorDevGroup.Transport),
            ("LatchToggleOnBackBrush", ColorDevGroup.Transport),
            ("LatchToggleOnHoverBackBrush", ColorDevGroup.Transport),
            ("LatchToggleOnForeBrush", ColorDevGroup.Transport),

            ("StatusBarBackBrush", ColorDevGroup.StatusBar),
            ("StatusTimecodeFillBrush", ColorDevGroup.StatusBar),
            ("WaapiBarBackBrush", ColorDevGroup.StatusBar),
            ("StatusBarTitleForeBrush", ColorDevGroup.StatusBar),
            ("StatusBarDetailForeBrush", ColorDevGroup.StatusBar),
            ("StatusBarErrorDetailForeBrush", ColorDevGroup.StatusBar),
            ("StatusBarConnectedBadgeBackBrush", ColorDevGroup.StatusBar),
            ("StatusBarDisconnectedBadgeBackBrush", ColorDevGroup.StatusBar),
            ("PlaylistBusyBadgeBackBrush", ColorDevGroup.Player),
            ("KeepTargetLockForeBrush", ColorDevGroup.StatusBar),
            ("KeepTargetLockHoverForeBrush", ColorDevGroup.StatusBar),
            ("KeepTargetUnlockForeBrush", ColorDevGroup.StatusBar),
            ("KeepTargetUnlockHoverForeBrush", ColorDevGroup.StatusBar),
            ("StatusExportButtonFillBrush", ColorDevGroup.StatusBar),
            ("StatusExportButtonHoverFillBrush", ColorDevGroup.StatusBar),
            ("StatusExportButtonBackBrush", ColorDevGroup.StatusBar),
            ("StatusExportButtonHoverBackBrush", ColorDevGroup.StatusBar),
            ("StatusExportButtonPressedBackBrush", ColorDevGroup.StatusBar),
            ("StatusExportButtonForeBrush", ColorDevGroup.StatusBar),

            ("WindowBackBrush", ColorDevGroup.Dialog),
            ("ColorPanelBackBrush", ColorDevGroup.Dialog),
            ("AcrylicDialogTintBrush", ColorDevGroup.Dialog),
            ("AcrylicToastTintBrush", ColorDevGroup.Dialog),
            ("DialogInputBackBrush", ColorDevGroup.Dialog),
            ("SilenceDetectWaveformBackBrush", ColorDevGroup.Dialog),
            ("SilenceDetectWaveFillBrush", ColorDevGroup.Dialog),
            ("SilenceDetectSelectionBackBrush", ColorDevGroup.Dialog),
            ("SilenceDetectSelectionWaveFillBrush", ColorDevGroup.Dialog),
            ("ExportButtonFillBrush", ColorDevGroup.Dialog),
            ("ExportButtonFocusFillBrush", ColorDevGroup.Dialog),
            ("ExportButtonHoverFillBrush", ColorDevGroup.Dialog),
            ("ExportButtonBackBrush", ColorDevGroup.Dialog),
            ("ExportButtonHoverBackBrush", ColorDevGroup.Dialog),
            ("ExportButtonPressedBackBrush", ColorDevGroup.Dialog),
            ("ExportButtonForeBrush", ColorDevGroup.Dialog),
            ("ClearButtonFillBrush", ColorDevGroup.Dialog),
            ("ClearButtonFocusFillBrush", ColorDevGroup.Dialog),
            ("ClearButtonHoverFillBrush", ColorDevGroup.Dialog),
            ("ClearButtonBackBrush", ColorDevGroup.Dialog),
            ("ClearButtonHoverBackBrush", ColorDevGroup.Dialog),
            ("ClearButtonPressedBackBrush", ColorDevGroup.Dialog),
            ("ClearButtonForeBrush", ColorDevGroup.Dialog),
        };

        for (var i = 0; i < catalog.Length; i++)
        {
            Groups[catalog[i].Key] = catalog[i].Group;
            Ranks[catalog[i].Key] = i;
        }
    }

    public static IReadOnlyCollection<string> Keys => Groups.Keys;

    public static ColorDevGroup GroupOf(string key) =>
        Groups.TryGetValue(key, out var group) ? group : ColorDevGroup.Other;

    /// <summary>
    /// プレイヤー UI／環境ウォッシュはライト／ダークで分けず、ダークの色を両方で使う。
    /// </summary>
    public static bool IsPlayerShared(string key) =>
        GroupOf(key) is ColorDevGroup.Player or ColorDevGroup.AmbientWash;

    public static int Rank(string key) =>
        Ranks.TryGetValue(key, out var rank) ? rank : int.MaxValue;

    public static string GroupTitle(ColorDevGroup group) => group switch
    {
        ColorDevGroup.Shared => UiStrings.ColorDevGroupShared,
        ColorDevGroup.AmbientWash => UiStrings.ColorDevGroupAmbientWash,
        ColorDevGroup.Waveform => UiStrings.ColorDevGroupWaveform,
        ColorDevGroup.Overview => UiStrings.ColorDevGroupOverview,
        ColorDevGroup.Loudness => UiStrings.ColorDevGroupLoudness,
        ColorDevGroup.Guides => UiStrings.ColorDevGroupGuides,
        ColorDevGroup.Selection => UiStrings.ColorDevGroupSelection,
        ColorDevGroup.SampleLoop => UiStrings.ColorDevGroupSampleLoop,
        ColorDevGroup.Crossfade => UiStrings.ColorDevGroupCrossfade,
        ColorDevGroup.Region => UiStrings.ColorDevGroupRegion,
        ColorDevGroup.Marker => UiStrings.ColorDevGroupMarker,
        ColorDevGroup.Meter => UiStrings.ColorDevGroupMeter,
        ColorDevGroup.VectorScope => UiStrings.ColorDevGroupVectorScope,
        ColorDevGroup.Player => UiStrings.ColorDevGroupPlayer,
        ColorDevGroup.Transport => UiStrings.ColorDevGroupTransport,
        ColorDevGroup.StatusBar => UiStrings.ColorDevGroupStatus,
        ColorDevGroup.Dialog => UiStrings.ColorDevGroupDialog,
        _ => UiStrings.ColorDevGroupOther,
    };

    public static string GroupTitleOf(string key) => GroupTitle(GroupOf(key));

    public static string Caption(string groupTitle, string item) =>
        UiStrings.IsJapanese ? $"{groupTitle}・{item}" : $"{groupTitle} · {item}";

    public static IEnumerable<UiColorEntry> Sort(IEnumerable<UiColorEntry> entries) =>
        entries
            .OrderBy(entry => Rank(entry.Key))
            .ThenBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase);

    public static bool Matches(string label, string key, string hex, string? query) =>
        Matches(label, key, hex, groupTitle: null, query);

    public static bool Matches(string label, string key, string hex, string? groupTitle, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        var q = query.Trim();
        return label.Contains(q, StringComparison.OrdinalIgnoreCase)
            || key.Contains(q, StringComparison.OrdinalIgnoreCase)
            || hex.Contains(q, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrEmpty(groupTitle)
                && groupTitle.Contains(q, StringComparison.OrdinalIgnoreCase));
    }
}
