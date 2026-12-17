namespace MgaSonicAnvil.Domain;

internal static partial class UiStrings
{
    /// <summary>実行時の配色はダーク固定。</summary>
    public static string ColorDevTitleFor() =>
        Get("色設定", "Color settings");
    /// <summary>閉じる。C にアクセスキー（Alt+C）。Esc では閉じない。</summary>
    public static string ColorDevClose => Get("閉じる(_C)", "_Close");
    public static string ColorDevResetToDefaults => Get("既定に戻す", "Reset to defaults");
    public static string ColorDevResetThis => Get("この色を既定に戻す", "Reset this color");
    public static string ColorDevExport => Get("エクスポート", "Export");
    public static string ColorDevImport => Get("インポート", "Import");
    public static string ColorDevExportTitle => Get("配色を書き出す", "Export color scheme");
    public static string ColorDevImportTitle => Get("配色を読み込む", "Import color scheme");
    public static string FilterColorScheme => Get(
        "配色|*.json|すべて|*.*",
        "Color scheme|*.json|All|*.*");
    public static string ColorDevImportFailed => Get(
        "配色ファイルを読めませんでした。",
        "Could not read the color scheme file.");
    public static string ColorDevExportFailed => Get(
        "配色ファイルを書けませんでした。",
        "Could not write the color scheme file.");
    public static string ColorDevSearch => Get("検索", "Search");
    public static string ColorDevHex => Get("Hex（#AARRGGBB）", "Hex (#AARRGGBB)");
    public static string ColorDevBrightness => Get("明暗", "Brightness");
    public static string ColorDevAlpha => Get("透明", "Opacity");
    public static string ColorDevPickHint => Get(
        "左の一覧から色を選ぶと、ここで調整できます。透明度は「透明」スライダー（0=透明〜255=不透明）か、Hex の8桁（#AARRGGBB）で指定できます。明暗スライダーで明るさだけ変えられます。",
        "Select a color on the left to edit it here. Set transparency with the Opacity slider (0=transparent to 255=opaque) or an 8-digit Hex (#AARRGGBB). Use Brightness to lighten or darken only.");
    public static string ColorDevNoMatches => Get("一致する色がありません。", "No matching colors.");

    public static string ColorDevGroupShared => Get("共通", "Shared");
    public static string ColorDevGroupAmbientWash => Get("環境ウォッシュ", "Ambient wash");
    public static string ColorDevGroupOverview => Get("全体波形", "Overview");
    public static string ColorDevGroupWaveform => Get("波形", "Waveform");
    public static string ColorDevGroupLoudness => Get("ラウドネス", "Loudness");
    public static string ColorDevGroupGuides => Get("ガイド", "Guides");
    public static string ColorDevGroupSelection => Get("選択", "Selection");
    public static string ColorDevGroupSampleLoop => Get("サンプルループ", "Sample loop");
    public static string ColorDevGroupCrossfade => Get("フェード調整", "Crossfade");
    public static string ColorDevGroupRegion => Get("リージョン", "Region");
    public static string ColorDevGroupMarker => Get("マーカー", "Marker");
    public static string ColorDevGroupMeter => Get(
        "レベル（メーター／スペアナ）",
        "Level (meter · spectrum)");
    public static string ColorDevGroupVectorScope => Get("ベクタースコープ", "Vector scope");
    public static string ColorDevGroupPlayer => Get("プレイヤー UI", "Player UI");
    public static string ColorDevGroupTransport => Get("トランスポート", "Transport");
    public static string ColorDevGroupStatus => Get("ステータスバー", "Status bar");
    public static string ColorDevGroupDialog => Get("ダイアログ", "Dialog");
    public static string ColorDevGroupOther => Get("その他", "Other");

    public static string ColorLabel(string key)
    {
        var token = key.EndsWith("Brush", StringComparison.Ordinal) ? key[..^5] : key;
        return token switch
        {
            "SurfaceBack" => Get("アプリ基本背景", "App base background"),
            "ChromeBack" => Get("クローム背景", "Chrome background"),
            "ChromeBorder" => Get("クローム境界", "Chrome border"),
            "ChromeMid" => Get("中間グレー", "Mid gray"),
            "ChromeDim" => Get("無効／薄いグレー", "Disabled / dim gray"),
            "PrimaryFore" => Get("標準文字", "Standard text"),
            "MutedFore" => Get("弱い文字", "Muted text"),
            "AccentCyan" => Get("シアンアクセント", "Cyan accent"),
            "DirtyAccent" => Get("未保存アクセント", "Unsaved accent"),
            "ScrollThumbBack" => Get("スクロールつまみ", "Scroll thumb"),
            "ScrollThumbHoverBack" => Get("スクロールつまみ・ホバー", "Scroll thumb · hover"),
            "ScrollThumbPressedBack" => Get("スクロールつまみ・ドラッグ", "Scroll thumb · drag"),
            "ScrollThumbGrip" => Get("スクロールつまみ・端の線", "Scroll thumb · end grips"),
            "ControlHoverBorder" => Get("コントロール・ホバー境界", "Control · hover border"),
            "DialogInputBack" => Get("入力欄の背景", "Input background"),
            "SilenceDetectWaveformBack" => Get("無音検出・背景", "Silence detect · background"),
            "SilenceDetectWaveFill" => Get("無音検出・波形", "Silence detect · waveform"),
            "SilenceDetectSelectionBack" => Get(
                "無音検出・選択の背景",
                "Silence detect · selection background"),
            "SilenceDetectSelectionWaveFill" => Get(
                "無音検出・選択の波形",
                "Silence detect · selection waveform"),
            "MenuSeparator" => Get("メニュー区切り", "Menu separator"),
            "MenuHighlightBack" => Get("メニューハイライト", "Menu highlight"),
            "TypeaheadHitBack" => Get("タイプアヘッド・一致背景", "Typeahead · match background"),
            "TypeaheadHitFore" => Get("タイプアヘッド・一致文字", "Typeahead · match text"),
            "UiDropShadow" => Get("ドロップシャドウ", "Drop shadow"),
            "MenuDisabledFore" => Get("メニュー無効文字", "Menu disabled text"),
            "MainMenuBarBack" => Get("メニューバー背景", "Menu bar background"),
            "MenuListBack" => Get("メニューのリスト背景", "Menu list background"),
            "MenuPopupBack" => Get("プルダウンのリスト背景", "Pulldown list background"),
            "ProjectBarBack" => Get("控えめクロームのボタン枠", "Quiet-chrome button well"),
            "OverviewOutsideFill" => Get("表示範囲外", "Outside the view"),
            "WaveformBack" => Get("エリア背景", "Area background"),
            "WaveformRecordBack" => Get("録音中の背景", "Recording background"),
            "WaveFill" => Get("波形塗り", "Waveform fill"),
            "WavePreviewClip" => Get("プレビュー・クリップ", "Preview · clip"),
            "VolumeCurveLine" => Get("音量カーブ・線", "Volume curve · line"),
            "VolumeCurveTimeGuide" => Get("音量カーブ・時間ガイド", "Volume curve · time guide"),
            "VolumeCurvePointFill" => Get("音量カーブ・点", "Volume curve · point"),
            "VolumeCurvePointLabel" => Get("音量カーブ・点ラベル", "Volume curve · point label"),
            "VolumeCurveSelectedPointStroke" => Get(
                "音量カーブ・選択点の枠",
                "Volume curve · selected point stroke"),
            "VolumeCurveDbGrid" => Get("音量カーブ・dB 罫線", "Volume curve · dB grid"),
            "PitchCurveLabelBack" => Get("ピッチカーブ・ラベル背景", "Pitch curve · label background"),
            "PitchCurveKeyWhite" => Get("ピッチカーブ・白鍵", "Pitch curve · white key"),
            "PitchCurveKeyBlack" => Get("ピッチカーブ・黒鍵", "Pitch curve · black key"),
            "PitchCurveKeyBorder" => Get("ピッチカーブ・鍵枠", "Pitch curve · key border"),
            "PitchCurveGrid" => Get("ピッチカーブ・半音罫線", "Pitch curve · semitone grid"),
            "PitchCurveOctaveGrid" => Get("ピッチカーブ・オクターブ罫線", "Pitch curve · octave grid"),
            "WaveFillOverlay" => Get("スペクトログラム重ね", "Spectrogram overlay"),
            "WaveZeroLine" => Get("0 dB 線", "0 dB line"),
            "TimelineWellBack" => Get("マーカー編集欄", "Marker edit field"),
            "DocumentTabIdleBack" => Get("タブ・非選択背景", "Tab · idle background"),
            "DocumentTabSelectedBack" => Get("タブ・選択背景", "Tab · selected background"),
            "DocumentTabSelectedDirtyBack" => Get("タブ・選択背景（未保存）", "Tab · selected background (unsaved)"),
            "DocumentTabSelectedFore" => Get("タブ・選択文字", "Tab · selected text"),
            "WaveformTileDivider" => Get("タイル仕切り", "Tile divider"),
            "TileSearchVeil" => Get("タイル検索の暗幕", "Tile search veil"),
            "ChannelLabelOnTintFore" => Get("チャンネル名（色バッジ上）", "Channel name (on tint)"),
            "DbScaleFore" => Get("音量目盛", "Volume scale"),
            "SpectrogramScaleFore" => Get("周波数目盛", "Frequency scale"),
            "SpectrogramSelectionFill" => Get("スペクトログラム選択", "Spectrogram selection"),
            "SpectrogramGrid" => Get("スペクトログラム罫線", "Spectrogram grid"),
            "SpectrogramScaleEdge" => Get("周波数目盛の縁", "Frequency scale edge"),
            "SpectrogramBoostThumbFill" => Get("ブーストつまみ", "Boost thumb"),
            "SpectrogramBoostThumbStroke" => Get("ブーストつまみ枠", "Boost thumb · border"),
            "SpectrogramBoostThumbHoverFill" => Get("ブーストつまみ・ホバー", "Boost thumb · hover"),
            "SpectrogramBoostThumbHoverStroke" => Get("ブーストつまみ枠・ホバー", "Boost thumb border · hover"),
            "LoudnessSafe" => Get("安全", "Safe"),
            "LoudnessCaution" => Get("注意", "Caution"),
            "LoudnessDanger" => Get("超過", "Over"),
            "LoudnessWaveFill" => Get("波形", "Waveform"),
            "LoudnessChipFore" => Get("チップ文字", "Chip text"),
            "LoudnessGrid" => Get("罫線", "Grid"),
            "LoudnessTargetLine" => Get("ターゲット線", "Target line"),
            "Playhead" => Get("再生ヘッド", "Playhead"),
            "SeekExit" => Get("Exit 二重再生ヘッド", "Exit dual playhead"),
            "MouseGuide" => Get("マウスガイド", "Mouse guide"),
            "MouseGuideOnSelection" => Get("マウスガイド（選択上）", "Mouse guide (on selection)"),
            "WaveSelectionBack" => Get("選択の背景", "Selection background"),
            "WaveSelectionWaveFill" => Get("選択の波形", "Selection waveform"),
            "WaveSelectionFill" => Get("選択ベール（簡易）", "Selection veil (fallback)"),
            "LoopRangeFill" => Get("ループ塗り", "Loop fill"),
            "SampleLoopTimeline" => Get("タイムライン", "Timeline"),
            "SampleLoopWaveFill" => Get("波形塗り", "Wave fill"),
            "SampleLoopTimeLabelFore" => Get("時刻文字", "Time text"),
            "SampleLoopGrip" => Get("ハンドル", "Handle"),
            "CrossfadePre" => Get("プリ（緑）", "Pre (green)"),
            "CrossfadePost" => Get("ポスト（赤）", "Post (red)"),
            "RegionTimeline" => Get("タイムライン", "Timeline"),
            "RegionWaveFill" => Get("波形塗り", "Wave fill"),
            "RegionTimeLabelFore" => Get("時刻文字", "Time text"),
            "RegionWaveFillAnacrusis" => Get("波形（-A）", "Wave (-A)"),
            "RegionWaveFillLoop" => Get("波形（-L）", "Wave (-L)"),
            "RegionWaveFillExit" => Get("波形（-E）", "Wave (-E)"),
            "RegionWaveFillExcluded" => Get("波形（-R）", "Wave (-R)"),
            "Marker" => Get("通常", "Normal"),
            "MarkerSelected" => Get("選択", "Selected"),
            "MarkerSelectedBorder" => Get("選択枠", "Selected border"),
            "MarkerLabelFore" => Get("番号文字", "Number text"),
            "MarkerRoleForeAnacrusis" => Get("コメント（-A）", "Comment (-A)"),
            "MarkerRoleForeLoop" => Get("コメント（-L）", "Comment (-L)"),
            "MarkerRoleForeExit" => Get("コメント（-E）", "Comment (-E)"),
            "MarkerRoleForeExcluded" => Get("コメント（-R）", "Comment (-R)"),
            "LevelMeterTrackBack" => Get("トラック", "Track"),
            "LevelMeterTrackBorder" => Get("トラック枠", "Track border"),
            "LevelMeterHoldBorder" => Get("ホールド枠", "Hold border"),
            "LevelMeterTick" => Get("目盛", "Ticks"),
            "PlayerFallbackWashNavy" => Get("ネイビー（ジャケットなし）", "Navy (no jacket)"),
            "PlayerFallbackWashBlue" => Get("ブルー（ジャケットなし）", "Blue (no jacket)"),
            "PlayerFallbackWashCyan" => Get("シアン（ジャケットなし）", "Cyan (no jacket)"),
            "PlayerGlowVeil" => Get("ベール（暗幕）", "Veil"),
            "PlayerPaneFocusLine" => Get("ペインフォーカス", "Pane focus"),
            "PlayerSelectionFill" => Get("選択", "Selection"),
            "PlayerHoverFill" => Get("ホバー", "Hover"),
            "PlayerComboFill" => Get("コンボ・塗り", "Combo · fill"),
            "PlayerComboHoverFill" => Get("コンボ・ホバー塗り", "Combo · hover fill"),
            "PlayerComboDisabledFill" => Get("コンボ・無効塗り", "Combo · disabled fill"),
            "PlayerComboDropFill" => Get("コンボ・リスト塗り", "Combo · list fill"),
            "PlayerComboDropBorder" => Get("コンボ・リスト枠", "Combo · list border"),
            "PlayerWaveFill" => Get("波形", "Waveform"),
            "PlayerAbIn" => Get("A-B In（旗）", "A-B In · flag"),
            "PlayerAbOut" => Get("A-B Out（旗）", "A-B Out · flag"),
            "PlayerFormatMismatchFore" => Get(
                "既定 Wave フォーマットと違う文字",
                "Text differing from default Wave format"),
            "PlayerVideoOverlayFore" => Get("動画オーバーレイ文字", "Video overlay text"),
            "PlayerVideoOverlayShadow" => Get("動画オーバーレイ影", "Video overlay shadow"),
            "PlayerVideoSeekTrack" => Get("動画シーク・トラック", "Video seek · track"),
            "PlayerVideoSeekPlayed" => Get("動画シーク・再生済み", "Video seek · played"),
            "PlayerWaveSelectionEmpty" => Get("波形・選択の空き", "Waveform · selection empty"),
            "PlayerLevelMeterTrackBorder" => Get("トラック枠", "Track border"),
            "PlayerLevelMeterTick" => Get("目盛", "Ticks"),
            "PlayerVectorScopeGrid" => Get("十字・罫線", "Cross · grid"),
            "PlayerSurroundHullStroke" => Get("サラウンド RMS 枠", "Surround RMS hull"),
            "PlayerLatchToggleOffBack" => Get("プレイヤーラッチ・オフ背景", "Player latch · off background"),
            "PlayerLatchToggleOffHoverBack" => Get("プレイヤーラッチ・オフホバー", "Player latch · off hover"),
            "PlayerLatchToggleOnBack" => Get("プレイヤーラッチ・オン背景", "Player latch · on background"),
            "PlayerLatchToggleOnHoverBack" => Get("プレイヤーラッチ・オンホバー", "Player latch · on hover"),
            "PlayerJacketReflection" => Get("ジャケット下の映り込み", "Under-jacket reflection"),
            "LevelMeterClipOff" => Get("クリップ消灯", "Clip off"),
            "LevelMeterClipOffBorder" => Get("クリップ消灯枠", "Clip off border"),
            "LevelMeterClipOn" => Get("クリップ点灯", "Clip on"),
            "LevelMeterClipOnOverlay" => Get("クリップ点灯の重ね", "Clip on · overlay"),
            "SurroundHullStroke" => Get("サラウンド RMS 枠", "Surround RMS hull"),
            "SurroundLfeRim" => Get("サラウンド LFE 枠", "Surround LFE rim"),
            "LevelGradFloor" => Get("バー色・暗い端", "Bar · dark end"),
            "LevelGradLow" => Get("バー色・暗い中間", "Bar · dark mid"),
            "LevelGradMid" => Get("バー色・中間", "Bar · mid"),
            "LevelGradHigh" => Get("バー色・明るい中間", "Bar · bright mid"),
            "LevelGradCeil" => Get("バー色・明るい端", "Bar · bright end"),
            "VectorScopeBack" => Get("背景", "Background"),
            "VectorScopeTrace" => Get("軌跡", "Trace"),
            "VectorScopeGrid" => Get("十字", "Cross"),
            "VectorScopeCorrelation" => Get("相関針", "Correlation"),
            "TransportBack" => Get("背景", "Background"),
            "TransportToolbarGroupVeil" => Get("ツールバー・グループ背景", "Toolbar · group veil"),
            "TransportToolbarSectionSeparator" => Get("ツールバー・グループ内区切り", "Toolbar · section separator"),
            "TransportFore" => Get("文字", "Text"),
            "RecordLatchFore" => Get("録音ラッチ", "Record latch"),
            "MonitorLatchBpmOn" => Get("モニター・BPM オン", "Monitor · BPM on"),
            "MonitorLatchMonoOn" => Get("モニター・MONO オン", "Monitor · MONO on"),
            "MonitorLatchDimOn" => Get("モニター・DIM オン", "Monitor · DIM on"),
            "MonitorLatchLowCutOn" => Get("モニター・LC オン", "Monitor · LC on"),
            "TransportColorPaletteRed" => Get("色アイコン・赤", "Color icon · red"),
            "TransportColorPaletteGreen" => Get("色アイコン・緑", "Color icon · green"),
            "TransportColorPaletteBlue" => Get("色アイコン・青", "Color icon · blue"),
            "TransportDisabledFore" => Get("無効文字", "Disabled text"),
            "TransportHoverBack" => Get("ホバー", "Hover"),
            "TransportPressedBack" => Get("押下", "Pressed"),
            "HistoryStripBack" => Get("履歴・背景", "History · background"),
            "HistoryStripHoverBack" => Get("履歴・ホバー", "History · hover"),
            "HistoryStripCurrentFore" => Get("履歴・現在", "History · current"),
            "HistoryStripPastFore" => Get("履歴・過去", "History · past"),
            "HistoryStripFutureFore" => Get("履歴・未来", "History · undone"),
            "VstInsertSlotDropBack" => Get("VST インサート・ドロップ先", "VST insert · drop target"),
            "VstInsertSlotEmptyFill" => Get("VST 空き・塗り", "VST empty · fill"),
            "VstInsertSlotEmptyFocusFill" => Get("VST 空き・フォーカス塗り", "VST empty · focus fill"),
            "VstInsertSlotEmptyHoverFill" => Get("VST 空き・ホバー塗り", "VST empty · hover fill"),
            "VstInsertSlotEmptyBack" => Get("VST 空き・枠", "VST empty · border"),
            "VstInsertSlotEmptyHoverBack" => Get("VST 空き・ホバー枠", "VST empty · hover border"),
            "VstInsertSlotEmptyPressedBack" => Get("VST 空き・押下枠", "VST empty · pressed border"),
            "VstInsertSlotEmptyFore" => Get("VST 空き・文字", "VST empty · text"),
            "VstInsertSlotFilledFill" => Get("VST 使用中・塗り", "VST filled · fill"),
            "VstInsertSlotFilledFocusFill" => Get("VST 使用中・フォーカス塗り", "VST filled · focus fill"),
            "VstInsertSlotFilledHoverFill" => Get("VST 使用中・ホバー塗り", "VST filled · hover fill"),
            "VstInsertSlotFilledBack" => Get("VST 使用中・枠", "VST filled · border"),
            "VstInsertSlotFilledHoverBack" => Get("VST 使用中・ホバー枠", "VST filled · hover border"),
            "VstInsertSlotFilledPressedBack" => Get("VST 使用中・押下枠", "VST filled · pressed border"),
            "VstInsertSlotFilledFore" => Get("VST 使用中・文字", "VST filled · text"),
            "VstInsertSlotPersistFill" => Get("VST 永続・塗り", "VST persist · fill"),
            "VstInsertSlotPersistFocusFill" => Get("VST 永続・フォーカス塗り", "VST persist · focus fill"),
            "VstInsertSlotPersistHoverFill" => Get("VST 永続・ホバー塗り", "VST persist · hover fill"),
            "VstInsertSlotPersistBack" => Get("VST 永続・枠", "VST persist · border"),
            "VstInsertSlotPersistHoverBack" => Get("VST 永続・ホバー枠", "VST persist · hover border"),
            "VstInsertSlotPersistPressedBack" => Get("VST 永続・押下枠", "VST persist · pressed border"),
            "VstInsertSlotPersistFore" => Get("VST 永続・文字", "VST persist · text"),
            "ActionCopyrightFore" => Get("著作権文字", "Copyright text"),
            "ActionLinkFore" => Get("リンク", "Link"),
            "ActionLinkHoverFore" => Get("リンクホバー", "Link hover"),
            "LatchToggleOffBack" => Get("ラッチトグル・オフ背景", "Latch toggle · off background"),
            "LatchToggleOffHoverBack" => Get("ラッチトグル・オフホバー", "Latch toggle · off hover"),
            "LatchToggleOffFore" => Get("ラッチトグル・オフ文字", "Latch toggle · off text"),
            "LatchToggleOnBack" => Get("ラッチトグル・オン背景", "Latch toggle · on background"),
            "LatchToggleOnHoverBack" => Get("ラッチトグル・オンホバー", "Latch toggle · on hover"),
            "LatchToggleOnFore" => Get("ラッチトグル・オン文字", "Latch toggle · on text"),
            "StatusBarBack" => Get("背景", "Background"),
            "StatusTimecodeFill" => Get("時刻欄", "Timecode well"),
            "WaapiBarBack" => Get("WAAPI バー背景", "WAAPI bar background"),
            "StatusBarTitleFore" => Get("見出し", "Heading"),
            "StatusBarDetailFore" => Get("詳細文字", "Detail text"),
            "StatusBarErrorDetailFore" => Get("エラー文字", "Error text"),
            "StatusBarConnectedBadgeBack" => Get("CONNECT", "CONNECT"),
            "StatusBarDisconnectedBadgeBack" => Get("DISCONNECT", "DISCONNECT"),
            "PlaylistBusyBadgeBack" => Get("BUSY", "BUSY"),
            "KeepTargetLockFore" => Get("Keep Target・施錠", "Keep Target · locked"),
            "KeepTargetLockHoverFore" => Get("Keep Target・施錠ホバー", "Keep Target · locked hover"),
            "KeepTargetUnlockFore" => Get("Keep Target・開錠", "Keep Target · unlocked"),
            "KeepTargetUnlockHoverFore" => Get("Keep Target・開錠ホバー", "Keep Target · unlocked hover"),
            "StatusExportButtonFill" => Get("EXPORT・塗り", "EXPORT · fill"),
            "StatusExportButtonHoverFill" => Get("EXPORT・ホバー塗り", "EXPORT · hover fill"),
            "StatusExportButtonBack" => Get("EXPORT・枠", "EXPORT · border"),
            "StatusExportButtonHoverBack" => Get("EXPORT・ホバー枠", "EXPORT · hover border"),
            "StatusExportButtonPressedBack" => Get("EXPORT・押下枠", "EXPORT · pressed border"),
            "StatusExportButtonFore" => Get("EXPORT・文字", "EXPORT · text"),
            "WindowBack" => Get("窓の背景", "Window background"),
            "ColorPanelBack" => Get("パネル面（見出しなど）", "Panel surface (headers)"),
            "AcrylicDialogTint" => Get(
                "すりガラスのティント（ダイアログ／メニュー・明暗・濃さ）",
                "Frosted-glass tint (dialogs · menus · brightness · strength)"),
            "AcrylicToastTint" => Get(
                "トーストのすりガラス（ピッチ・拡縮・ON／OFF・ページ番号など）",
                "Toast frosted glass (pitch · zoom · ON/OFF · page number, etc.)"),
            "ExportButtonFill" => Get("OK・塗り", "OK · fill"),
            "ExportButtonFocusFill" => Get("OK・フォーカス塗り", "OK · focus fill"),
            "ExportButtonHoverFill" => Get("OK・ホバー塗り", "OK · hover fill"),
            "ExportButtonBack" => Get("OK・枠", "OK · border"),
            "ExportButtonHoverBack" => Get("OK・ホバー枠", "OK · hover border"),
            "ExportButtonPressedBack" => Get("OK・押下枠", "OK · pressed border"),
            "ExportButtonFore" => Get("OK・文字", "OK · text"),
            "ClearButtonFill" => Get("Cancel・塗り", "Cancel · fill"),
            "ClearButtonFocusFill" => Get("Cancel・フォーカス塗り", "Cancel · focus fill"),
            "ClearButtonHoverFill" => Get("Cancel・ホバー塗り", "Cancel · hover fill"),
            "ClearButtonBack" => Get("Cancel・枠", "Cancel · border"),
            "ClearButtonHoverBack" => Get("Cancel・ホバー枠", "Cancel · hover border"),
            "ClearButtonPressedBack" => Get("Cancel・押下枠", "Cancel · pressed border"),
            "ClearButtonFore" => Get("Cancel・文字", "Cancel · text"),
            _ => token,
        };
    }
}
