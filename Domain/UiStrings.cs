namespace MgaSonicAnvil.Domain;

/// <summary>
/// ユーザーに見えるすべての表示テキストを一箇所に集約する。
/// 日本語版は現状の文言（英語のままの UI も含む）を維持し、英語版だけ日本語を訳す。
/// </summary>
internal static partial class UiStrings
{
    public static UiLanguage Language { get; private set; } = UiLanguage.Japanese;

    public static event EventHandler? LanguageChanged;

    public static bool IsJapanese => Language == UiLanguage.Japanese;

    public static void SetLanguage(UiLanguage language)
    {
        if (Language == language)
        {
            return;
        }

        Language = language;
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    public static UiLanguageChoice ParseLanguageChoice(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return UiLanguageChoice.Auto;
        }

        var trimmed = value.Trim();
        if (trimmed.Equals("auto", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("os", StringComparison.OrdinalIgnoreCase))
        {
            return UiLanguageChoice.Auto;
        }

        if (trimmed.Equals("en", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("english", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals(nameof(UiLanguage.English), StringComparison.OrdinalIgnoreCase))
        {
            return UiLanguageChoice.English;
        }

        if (trimmed.Equals("ja", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("jp", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("japanese", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals(nameof(UiLanguage.Japanese), StringComparison.OrdinalIgnoreCase))
        {
            return UiLanguageChoice.Japanese;
        }

        return UiLanguageChoice.Auto;
    }

    public static UiLanguage ParseLanguage(string? value) =>
        ResolveLanguage(ParseLanguageChoice(value));

    public static UiLanguage ResolveLanguage(UiLanguageChoice choice, string? osTwoLetterIso = null)
    {
        if (choice == UiLanguageChoice.English)
        {
            return UiLanguage.English;
        }

        if (choice == UiLanguageChoice.Japanese)
        {
            return UiLanguage.Japanese;
        }

        var os = osTwoLetterIso
            ?? System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return os.Equals("ja", StringComparison.OrdinalIgnoreCase)
            ? UiLanguage.Japanese
            : UiLanguage.English;
    }

    public static string ToStoredValue(UiLanguageChoice choice) =>
        choice switch
        {
            UiLanguageChoice.English => "en",
            UiLanguageChoice.Japanese => "ja",
            _ => "auto",
        };

    public static string Get(string japanese, string english) =>
        IsJapanese ? japanese : english;

    public static string Format(string japaneseFormat, string englishFormat, params object[] args) =>
        string.Format(
            System.Globalization.CultureInfo.CurrentCulture,
            Get(japaneseFormat, englishFormat),
            args);

    /// <summary>設定ラベルなどアクセスキー無し文言へ <c>(_X)</c> を付ける。</summary>
    public static string WithParenAccessKey(string label, char accessKey) =>
        $"{label}(_{char.ToUpperInvariant(accessKey)})";

    /// <summary>
    /// メニューヘッダからアクセスキー表記を除く。
    /// 日本語の <c>(_X)</c> と英語の <c>_</c> マーカーを落とし、ツールバー等と表記を揃える。
    /// </summary>
    public static string WithoutAccessKey(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var s = text;
        if (s.Length >= 4
            && s[^1] == ')'
            && s[^3] == '_'
            && s[^4] == '('
            && char.IsLetterOrDigit(s[^2]))
        {
            s = s[..^4];
        }

        return s.Replace("_", string.Empty, StringComparison.Ordinal);
    }

    public const string AppName = AppVersion.ProductName;

    /// <summary>
    /// バージョン情報の権利表記。会社行・Wwise 商標・リンク行。
    /// リンク文言と Wwise 行は IM Importer と同様に常に英語。
    /// 商標一文は <c>THIRD_PARTY_NOTICES.md</c>（ライセンス）にも載せる。
    /// </summary>
    public static string CopyrightText =>
        "© 2026 " + AppVersion.CompanyName
        + "\n" + CopyrightWwiseLine
        + "\n" + CopyrightGitHub
        + " / " + CopyrightMitLink
        + " / " + CopyrightLameLink
        + " / " + CopyrightFfmpegLink
        + " / " + CopyrightEffetuneLink
        + " / " + CopyrightWinBlurLink;

    public const string CopyrightGitHub = "GitHub";

    /// <summary>IM Importer と同じ英語の商標一文。</summary>
    public const string CopyrightWwiseLine =
        "Wwise® and Audiokinetic® are trademarks of Audiokinetic Inc.";

    public const string CopyrightMitLink = "MIT License";

    public const string CopyrightLameLink = "LAME";

    public const string CopyrightFfmpegLink = "FFmpeg";

    /// <summary>Version フッタ。EffeTune 上流 GitHub へのリンク。</summary>
    public const string CopyrightEffetuneLink = "EffeTune";

    /// <summary>Version フッタ。WinBlur 上流 GitHub へのリンク。</summary>
    public const string CopyrightWinBlurLink = "WinBlur";

    public static string UntitledDocument => Get("untitled", "untitled");

    public static string LabelAlwaysOnTop => Get("Always on Top", "Always on Top");
    public static string LabelSilentSkip => Get("Silent Skip", "Silent Skip");
    public static string LabelSilentSkipThreshold => Get(
        "無音しきい値（Silent Skip）",
        "Silence threshold (Silent Skip)");
    public static string ErrorSilentSkipThresholdRange => Get(
        "無音しきい値は -120 から 0 の dB で入力してください。",
        "Enter a silence threshold between -120 and 0 dB.");
    public static string LabelSilentSkipRecordPad => Get(
        "スキップ時の無音挿入時間",
        "Silence insert duration on skip");
    public static string LabelConfirmRecordSilentSkip => Get(
        "_Silent Skip をオンにする",
        "Turn on _Silent Skip");
    public static string LabelSilentSkipRecordAddRegion => Get(
        "録音部分にリージョンを付加(_R)",
        "Add _regions to recorded parts");
    public static string LabelMs => Get("ms", "ms");
    public static string ErrorSilentSkipRecordPadRange => Get(
        "スキップ時の無音挿入時間は 0 から 10000 の ms で入力してください。",
        "Enter a silence insert duration on skip between 0 and 10000 ms.");
    public static string LabelClickGuardFade => Get(
        "プチノイズ防止フェード",
        "Click-prevention fade");
    public static string ErrorClickGuardFadeRange => Get(
        "プチノイズ防止フェードは 1 から 100 の ms で入力してください。",
        "Enter a click-prevention fade between 1 and 100 ms.");
    public static string LabelAudioApi => Get("Audio API", "Audio API");
    public static string LabelAudioDevice => Get("オーディオデバイス", "Audio device");
    public static string LabelSettingsTabGeneral => Get("一般", "General");
    public static string LabelSettingsTabLayout => Get("レイアウト", "Layout");
    public static string LabelSettingsTabAudio => Get("オーディオ", "Audio");
    public static string LabelSettingsTabLayouts => Get("表示項目", "Shown");
    public static string LabelSettingsTabColor => Get("カラー", "Color");
    public static string LabelSettingsTabPlayer => Get("プレイヤー", "Player");
    public static string LabelSettingsTabEditing => Get("編集", "Editing");
    public static string LabelSettingsTabExport => Get("書き出し・パス", "Export · Paths");
    public static string LabelSettingsTabWwise => Get("Wwise", "Wwise");
    public static string LabelSettingsTabVst => Get("VST", "VST");
    public static string LabelSettingsTabBackupAndReset => Get("バックアップと初期化", "Backup & reset");
    public static string TooltipVstInsertBounce => Get(
        "選択タブ（無ければアクティブ）のインサートを波形へバウンスし、スロットをバイパスします (Ctrl+Shift+B)",
        "Bounce inserts on the selected tabs (or the active tab if none), then bypass those slots (Ctrl+Shift+B)");
    /// <summary>バウンス直前の Include Tail 確認。</summary>
    public static string TitleVstBounceIncludeTail => Get("Include Tail", "Include Tail");
    public static string ConfirmVstBounceIncludeTail => Get(
        "バウンス時にテイルを付加しますか？\n残す：残響が消えるまで波形を伸ばします\n切る：元の長さのまま切ります",
        "Include effect tails when bouncing?\nKeep: extend the waveform until tails die out\nCut: keep the original length");
    /// <summary>VST バウンス確認の Yes 相当。Y アクセスキー（Alt+Y）。</summary>
    public static string ButtonVstBounceKeepTail => Get("残す(_Y)", "Keep(_Y)");
    /// <summary>VST バウンス確認の No 相当。N アクセスキー（Alt+N）。</summary>
    public static string ButtonVstBounceCutTail => Get("切る(_N)", "Cut(_N)");
    public static string ErrorVstBounceNoInsert => Get(
        "バウンスできるインサートがありません。",
        "There are no inserts to bounce.");
    public static string ErrorVstBounceBypassed => Get(
        "インサートがバイパスされているためバウンスできません。",
        "Cannot bounce because the inserts are bypassed.");
    public static string ErrorVstBounceFaulted => Get(
        "プラグインを読み込めないためバウンスできません。",
        "Cannot bounce because a plug-in failed to load.");
    public static string ErrorVstBounceEmptyWave => Get(
        "波形が空のためバウンスできません。",
        "Cannot bounce because the waveform is empty.");
    public static string ErrorVstBounceFadeTool => Get(
        "フェード調整中はバウンスできません。",
        "Cannot bounce while the fade tool is open.");

    public static string ErrorVolumeCurveModeActive => Get(
        "音量カーブ調整中です。終了してからほかのモードへ切り替えてください。",
        "Volume curve editing is active. Exit it before switching to another mode.");

    public static string ErrorVolumeCurveModeBlocksTile => Get(
        "音量カーブ調整中はタイル表示に切り替えられません。",
        "Cannot switch to tile view while volume curve editing is active.");

    public static string ErrorLoudnessPenBlocksVolumeCurve => Get(
        "ラウドネス調整中です。E キーでペンを終了してから音量カーブへ切り替えてください。",
        "Loudness pen is active. Press E to leave the pen before entering volume curve mode.");
    public static string ErrorVstBounceRecording => Get(
        "録音中はバウンスできません。",
        "Cannot bounce while recording.");
    public static string ErrorVstBounceBusy => Get(
        "処理中はバウンスできません。",
        "Cannot bounce while another operation is running.");
    public static string ErrorVstBouncePlayer => Get(
        "プレイヤー表示中はバウンスできません。",
        "Cannot bounce in the player.");
    public static string OverlayVstInsertBounce => Get("インサートをバウンス中", "Bouncing inserts");
    public static string OverlayVstInsertBounceFile(string name) => Format(
        "バウンス中: {0}",
        "Bouncing: {0}",
        name);
    public static string LabelToolbarBounce => WithoutAccessKey(WaveMenuBounce);
    public static string TooltipBounce => TooltipVstInsertBounce;
    public static string LabelVstInsert => Get("インサート(_I)", "_Insert");
    public static string LabelVstInsertAllTabs => Get("全てのタブにインサート(_A)", "Insert to _All Tabs");
    public static string LabelVstInsertBypass => Get("バイパス(_B)", "_Bypass");
    public static string LabelVstInsertPersist => Get("永続化(_P)", "_Persist");
    public static string LabelVstInsertPersistClear => Get("永続化を解除(_C)", "_Release persistence");
    public static string LabelVstInsertRemove => Get("削除(_D)", "Remove(_D)");
    public static string LabelVstInsertRemoveAllTabs => Get("全てのタブから削除(_T)", "Remove from All _Tabs");
    public static string LabelVstInsertRemoveAll => Get("すべて削除(_A)", "Remove _All");
    public static string LabelVstInsertOpenEditor => Get("エディタを開く(_O)", "_Open editor");
    public static string LabelVstInsertCopySettings => Get("設定をコピー(_Y)", "Copy _Settings");
    public static string LabelVstInsertPasteSettings => Get("設定をペースト(_V)", "Paste _Settings");
    public static string LabelVstInsertPasteSettingsAllTabs => Get(
        "全てのタブへペースト(_S)",
        "Paste Settings to All Tabs (_S)");
    public static string TooltipVstInsertPersist => Get(
        "このスロットと、今刺さっているプラグインとパラメータを記憶します。タブを閉じても、別の波形を開くと同じスロットに同じ設定で有効になります。他のタブのプラグイン設定が消えるときは、置き換えるか中止するかを確認します",
        "Remember this slot, plug-in, and its parameters. After you close the tab, opening any other waveform restores the same slot with the same settings. If that would erase plug-in settings on other tabs, you are asked whether to replace them or cancel");
    public static string TitleVstPersistReplace => Get("永続化", "Persist");
    /// <summary>永続化で他タブのプラグイン設定が消えるときの確認（OK＝上書き／Cancel＝中止）。</summary>
    public static string WarnVstPersistReplacesOtherTabs(string list) => Format(
        "このスロットを永続化すると、他のタブで使っているプラグインの設定が消えます。\n\n対象:\n{0}\n\nOK: 他のタブもこの設定に置き換えて永続化する\nCancel: 永続化しない",
        "Persisting this slot would erase plug-in settings used on other tabs.\n\nAffected:\n{0}\n\nOK: replace the other tabs with this setup and persist it\nCancel: do not persist",
        list);
    public static string TitleVstPasteReplace => Get("設定のペースト", "Paste Settings");
    /// <summary>使用中スロットへペーストするときの確認（OK＝置き換え／Cancel＝中止）。</summary>
    public static string WarnVstPasteReplacesSlot(string plugin) => Format(
        "このスロットには既に「{0}」がインサートされています。置き換えてペーストしますか？\n\nOK: 置き換える\nCancel: 中止",
        "This slot already has “{0}” inserted. Replace it and paste?\n\nOK: replace\nCancel: cancel",
        plugin);
    /// <summary>全タブペーストで使用中スロットがあるときの確認。</summary>
    public static string WarnVstPasteReplacesSlots(string list) => Format(
        "既にインサートされているスロットの内容が消えます。置き換えてペーストしますか？\n\n対象:\n{0}\n\nOK: 置き換える\nCancel: 中止",
        "This will erase plug-ins already inserted in the target slots. Replace and paste?\n\nAffected:\n{0}\n\nOK: replace\nCancel: cancel",
        list);
    public static string VstPersistLossLine(string tab, string plugin) => Format(
        "{0}（{1}）",
        "{0} ({1})",
        tab,
        plugin);
    public static string TooltipVstInsertPersistClear => Get(
        "このスロットとプラグインの組の記憶を消します。以降に開く波形には入りません",
        "Forget this slot and plug-in pair. Later waveforms won’t get it");
    public static string TooltipVstInsertPreset => Get(
        "スロット 1–8 の組をプリセットとして呼び出します。同じプリセットを再度適用するときは、いったん Effect Preset を選んでから選び直します",
        "Recall a saved setup for insert slots 1–8. To apply the same preset again, choose Effect Preset first, then pick it again");
    /// <summary>プリセットコンボ先頭の空欄（再適用のための選択解除用）。表示名のみ。</summary>
    public static string LabelVstInsertPresetBlank => Get("Effect Preset", "Effect Preset");
    public static string TooltipVstInsertPresetSave => Get(
        "今のスロット 1–8 をプリセットとして保存します",
        "Save the current slots 1–8 as a preset");
    public static string TooltipVstInsertPresetDelete => Get(
        "選んでいるプリセットを削除します",
        "Delete the selected preset");
    public static string LabelVstInsertPresetSave => Get("Save", "Save");
    public static string LabelVstInsertPresetDelete => Get("Delete", "Delete");
    /// <summary>電源記号（U+23FB）。全バイパス／全オン切替ボタン用。</summary>
    public static string LabelVstInsertAllBypass => "\u23FB";
    public static string TooltipVstInsertAllBypass => Get(
        "全バイパス／全オン切替（Ctrl+Shift+クリックと同じ）",
        "Bypass all / enable all (same as Ctrl+Shift+click)");
    public static string LabelVstInsertPresetRename => Get("名前を変更(_R)", "_Rename");
    public static string TitleVstInsertPresetSave => Get("プリセットを保存", "Save Preset");
    public static string TitleVstInsertPresetRename => Get("プリセット名を変更", "Rename Preset");
    public static string TitleVstInsertPresetApply => Get("プリセットの適用", "Apply Preset");
    public static string TitleVstInsertPresetDelete => Get("プリセットの削除", "Delete Preset");
    public static string TitleVstInsertPresetReplace => Get("プリセットの上書き", "Overwrite Preset");
    public static string AskVstInsertPresetApplyScope => Get(
        "このプリセットをどこへ適用しますか？\n\n今のタブ: アクティブなタブだけ\n全てのタブ: 開いているすべてのタブ",
        "Where should this preset be applied?\n\nThis tab: the active tab only\nAll tabs: every open tab");
    public static string ButtonVstInsertPresetThisTab => Get("今のタブ", "This Tab");
    public static string ButtonVstInsertPresetAllTabs => Get("全てのタブ", "All Tabs");
    public static string WarnVstInsertPresetOverwrite(string list) => Format(
        "既にインサートされているスロットの内容が消えます。置き換えて適用しますか？\n\n対象:\n{0}\n\nOK: 置き換える\nCancel: 中止",
        "This will erase plug-ins already inserted in the target slots. Replace and apply?\n\nAffected:\n{0}\n\nOK: replace\nCancel: cancel",
        list);
    public static string WarnVstInsertPresetDelete(string name) => Format(
        "プリセット「{0}」を削除しますか？\n\nOK: 削除する\nCancel: 中止",
        "Delete preset “{0}”?\n\nOK: delete\nCancel: cancel",
        name);
    public static string WarnVstInsertPresetReplaceName(string name) => Format(
        "同名のプリセット「{0}」があります。上書きしますか？\n\nOK: 上書きする\nCancel: 中止",
        "A preset named “{0}” already exists. Overwrite it?\n\nOK: overwrite\nCancel: cancel",
        name);
    public static string VstInsertPresetOverwriteLine(string tab, int slotNumber, string plugin) => Format(
        "{0} / スロット {1}（{2}）",
        "{0} / slot {1} ({2})",
        tab,
        slotNumber,
        plugin);
    public static string ErrorVstInsertPresetNameEmpty => Get(
        "プリセット名を入力してください。",
        "Enter a preset name.");
    public static string LabelVstInsertPickerTitle => Get("インサート", "Insert");
    public static string LabelVstInsertPickerGroupVendor => Get("メーカー名(_M)", "Vendor(_M)");
    public static string LabelVstInsertPickerGroupCategory => Get("種別(_T)", "Category(_T)");
    public static string LabelVstInsertPickerSearchHint => Get(
        "検索（Ctrl+F / Alt+F）",
        "Find (Ctrl+F / Alt+F)");
    public static string LabelVstInsertNoneRecognized => Get(
        "認識済みプラグインがありません（設定 → VST）",
        "No recognized plug-ins (Settings → VST)");
    public static string LabelVstInsertVendorUnknown => Get("（メーカー不明）", "(Unknown vendor)");
    public static string LabelVstInsertCategoryUnknown => Get("Other", "Other");
    public static string TooltipVstInsertSlot => Get(
        "クリックでインサート／全てのタブにインサート / Ctrl+Shift+クリックで全バイパス・全オン / Ctrl+Shift+1–8 でも操作",
        "Click for Insert / Insert to All Tabs / Ctrl+Shift+click to bypass all / enable all / also Ctrl+Shift+1–8");
    public static string TooltipVstInsertSlotFilled => Get(
        "クリックで UI / 空きスロットへドラッグで移動（使用中どうしは入れ替え） / 右クリックでメニュー / Ctrl+クリックでバイパス / Ctrl+Shift+クリックで全バイパス・全オン / Ctrl+Shift+1–8 でも操作",
        "Click for UI / drag to an empty slot to move (swap if occupied) / right-click for menu / Ctrl+click to bypass / Ctrl+Shift+click to bypass all / enable all / also Ctrl+Shift+1–8");
    public static string ErrorVstInsertLoadFailed => Get(
        "プラグインを読み込めませんでした。",
        "Could not load the plug-in.");
    public static string ErrorVstInsertAltiverbNeedsExeLaunch => Get(
        "Altiverb など一部のプラグインは、Cursor / Visual Studio のデバッガ付きプロセスでは読み込めません（iLok）。\n起動構成「MGA Sonic Anvil (デバッガなし)」で F5 すると、デバッガ無しの exe が起動します。",
        "Some plug-ins (e.g. Altiverb / iLok) cannot load in a Cursor/Visual Studio debugged process.\nUse launch config “MGA Sonic Anvil (デバッガなし)” — F5 starts the exe without a debugger.");
    public static string ErrorVstInsertEditorFailed => Get(
        "プラグインの UI を開けませんでした。音声処理は使える場合があります。",
        "Could not open the plug-in UI. Audio processing may still work.");
    public static string LabelUiColorSettings => Get("色設定", "Color settings");
    public static string HintUiColorSettings => Get(
        "波形や UI の配色を編集します。開いたままメイン画面を見ながら変更できます。",
        "Edit waveform and UI colors. Keep the panel open to preview changes on the main window.");
    public static string ButtonOpenColorSettings => Get(
        "色設定を開く (Ctrl+Shift+C)",
        "Open color settings (Ctrl+Shift+C)");
    public static string LabelSpectrogramColorPalette => Get(
        "スペクトログラムの色",
        "Spectrogram colors");
    public static string LabelSpectrogramColorPaletteBlue => Get("青系", "Blue");
    public static string LabelSpectrogramColorPaletteRed => Get("赤系", "Red");
    public static string LabelLibraryExplorerRoots => Get("ツリーのルート", "Tree roots");
    public static string LabelLibraryListColumns => Get("プレイリストの列", "Playlist columns");
    public static string LabelLibraryListColumnsWave => Get("WAVE / AIFF のとき", "For WAVE / AIFF");
    public static string LabelLibraryListColumnsMp3 => Get("MP3 のとき", "For MP3");
    public static string LabelLibraryListColumnsVideo => Get("動画のとき", "For video");
    public static string LabelLibraryListColumnsReset => Get("既定に戻す", "Reset to defaults");
    public static string LabelLibraryPlaylistWaveformSize => Get("波形表示の幅", "Waveform width");
    public static string LabelLibraryPlaylistWaveformSizeS => Get("S（短）", "S (short)");
    public static string LabelLibraryPlaylistWaveformSizeM => Get("M（中）", "M (medium)");
    public static string LabelLibraryPlaylistWaveformSizeL => Get("L（長）", "L (long)");
    public static string LabelGaplessPlayback => Get("ギャップレス再生(_G)", "_Gapless playback");
    /// <summary>設定・レイアウト。ウィンドウ上部メニューバーの表示。</summary>
    public static string LabelShowMainMenuBar => Get(
        "メニューバーを表示(_M)",
        "Show _menu bar");
    /// <summary>設定・レイアウト。メニューバー項目列の横位置コンボの見出し。</summary>
    public static string LabelMainMenuBarAlign => Get("配置", "Align");
    /// <summary>設定・レイアウト。メニュー直下ツールバー領域の表示。</summary>
    public static string LabelShowTransportToolbar => Get(
        "ツールバーを表示(_T)",
        "Show _toolbar");
    /// <summary>設定・レイアウト。ツールバーアイコンの拡大（最大 2 倍）。</summary>
    public static string LabelTransportToolbarIconScale => Get(
        "アイコンサイズ",
        "Icon size");
    /// <summary>設定・レイアウトプリセット。ツールバー位置コンボの見出し。</summary>
    public static string LabelTransportToolbarDock => Get("ツールバー", "Toolbar");
    public static string ButtonTransportToolbarCustomize => Get(
        "ツールバーをカスタマイズ",
        "Customize toolbar");
    public static string DialogTransportToolbarCustomizeTitle => Get(
        "ツールバーのユーザー設定",
        "Customize Toolbar");
    public static string LabelTransportToolbarAvailable => Get(
        "コマンドの選択",
        "Choose commands from");
    public static string LabelTransportToolbarCurrent => Get(
        "ツールバーの配置",
        "Toolbar layout");
    public static string ButtonTransportToolbarAdd => Get("追加(_A) >>", "Add(_A) >>");
    public static string ButtonTransportToolbarRemove => Get("<< 削除(_R)", "<< Remove(_R)");
    public static string ButtonTransportToolbarResetLayout => Get(
        "既定に戻す",
        "Reset to default");
    public static string LabelTransportToolbarDescriptionHint => Get(
        "項目を選ぶと、ここに機能の説明が表示されます。",
        "Select an item to see its description here.");
    public static string LabelTransportToolbarSeparatorDescription => Get(
        "区切り線。メニューのカテゴリ境界と、メニュー内の区切り・サブメニューに合わせて自動で入ります。",
        "Separator. Added automatically at menu category boundaries and at menu separators / submenus.");
    public static string NoteToolbarEditorModeOnly => Get(
        "エディタモードで使用（プレイヤーモードでは無効）。",
        "Editor mode only (unavailable in player mode).");
    public static string NoteToolbarPlayerMode => Get(
        "プレイヤーモード向け。",
        "Intended for player mode.");
    public static string NoteToolbarLayoutModeSwitch => Get(
        "レイアウトモード切替（F3／F9〜F12）。",
        "Layout mode switch (F3 / F9–F12).");
    public static string LabelTransportToolbarIconStates => Get("状態ごとのアイコン", "Icons by state");
    public static string IconStateStopped => Get("停止中", "Stopped");
    public static string IconStatePlaying => Get("再生中", "Playing");
    public static string IconStateRecordIdle => Get("待機中", "Idle");
    public static string IconStateRecording => Get("録音中", "Recording");
    public static string IconStateNoLoop => Get("ループなし", "No loop");
    public static string IconStateHasLoop => Get("ループあり", "Loop set");
    public static string IconStateMarkerClickOff => Get("オフ", "Off");
    public static string IconStateMarkerClickOn => Get("オン", "On");
    public static string IconStateOptionOff => IconStateMarkerClickOff;
    public static string IconStateOptionOn => IconStateMarkerClickOn;
    // ツールバー表示名はメニュー文言を正本にし、アクセスキーだけ除く（表記揺れ防止）。
    public static string LabelToolbarPlay => WithoutAccessKey(WaveMenuPlay);
    public static string LabelToolbarRecord => WithoutAccessKey(WaveMenuRecord);
    public static string LabelToolbarGoToStart => WithoutAccessKey(WaveMenuGoStart);
    public static string LabelToolbarGoToEnd => WithoutAccessKey(WaveMenuGoEnd);
    public static string LabelToolbarPreviousMarker => WithoutAccessKey(WaveMenuPrevMarker);
    public static string LabelToolbarNextMarker => WithoutAccessKey(WaveMenuNextMarker);
    public static string LabelToolbarUndo => WithoutAccessKey(WaveMenuUndo);
    public static string LabelToolbarRedo => WithoutAccessKey(WaveMenuRedo);
    public static string LabelToolbarFadeIn => WithoutAccessKey(WaveMenuFadeIn);
    public static string LabelToolbarFadeOut => WithoutAccessKey(WaveMenuFadeOut);
    public static string LabelToolbarFadeAround => WithoutAccessKey(WaveMenuFadeAround);
    public static string LabelToolbarNormalize => WithoutAccessKey(WaveMenuNormalize);
    public static string LabelToolbarVolume => WithoutAccessKey(WaveMenuVolume);
    public static string LabelToolbarPitch => WithoutAccessKey(WaveMenuPitch);
    public static string LabelToolbarTimeStretch => WithoutAccessKey(WaveMenuTimeStretch);
    public static string LabelToolbarReverse => WithoutAccessKey(WaveMenuReverse);
    public static string LabelToolbarDelete => WithoutAccessKey(WaveMenuDelete);
    public static string LabelToolbarTrim => WithoutAccessKey(WaveMenuTrim);
    public static string LabelToolbarNew => WithoutAccessKey(WaveMenuNew);
    public static string LabelToolbarOpen => WithoutAccessKey(WaveMenuOpen);
    public static string LabelToolbarSave => WithoutAccessKey(WaveMenuSave);
    public static string LabelToolbarSaveAs => WithoutAccessKey(WaveMenuSaveAs);
    public static string LabelToolbarSaveMp3 => WithoutAccessKey(WaveMenuExportMp3);
    public static string LabelToolbarExportWave => WithoutAccessKey(WaveMenuExportWave);
    public static string LabelToolbarExportByMarkers => WithoutAccessKey(WaveMenuExportByMarkers);
    public static string LabelToolbarExportByRegions => WithoutAccessKey(WaveMenuExportByRegions);
    public static string LabelToolbarCopyFilePath => WithoutAccessKey(WaveMenuCopyFilePath);
    public static string LabelToolbarCopyFileName => WithoutAccessKey(WaveMenuCopyFileName);
    public static string LabelToolbarCopyGoogleDriveLink => WithoutAccessKey(WaveMenuCopyGoogleDriveLink);
    public static string LabelToolbarCopyGoogleDriveLinkPath => WithoutAccessKey(WaveMenuCopyGoogleDriveLinkPath);
    public static string LabelToolbarMergeTabs => WithoutAccessKey(WaveMenuMergeTabs);
    public static string LabelToolbarExportByChannels => WithoutAccessKey(WaveMenuExportByChannels);
    public static string LabelToolbarDeleteAllMarkers => WithoutAccessKey(WaveMenuDeleteAllMarkers);
    public static string LabelToolbarDeleteRegions => WithoutAccessKey(WaveMenuDeleteRegions);
    public static string LabelToolbarDeleteAllRegions => WithoutAccessKey(WaveMenuDeleteAllRegions);
    public static string LabelToolbarPreviousTrack => WithoutAccessKey(WaveMenuPreviousTrack);
    public static string LabelToolbarNextTrack => WithoutAccessKey(WaveMenuNextTrack);
    public static string LabelToolbarCopyAllTabTimes => WithoutAccessKey(WaveMenuCopyAllTabTimes);
    public static string LabelToolbarCloseTab => WithoutAccessKey(TabMenuCloseThis);
    public static string LabelToolbarSelectToStart => WithoutAccessKey(WaveMenuSelectToStart);
    public static string LabelToolbarSelectToEnd => WithoutAccessKey(WaveMenuSelectToEnd);
    public static string LabelToolbarCopySelectionTime => WithoutAccessKey(WaveMenuCopySelectionTime);
    public static string LabelToolbarSeekViewLeft => WithoutAccessKey(WaveMenuViewLeft);
    public static string LabelToolbarSeekViewRight => WithoutAccessKey(WaveMenuViewRight);
    public static string LabelToolbarLoopPlay => WithoutAccessKey(WaveMenuLoopPlay);
    public static string LabelToolbarRestart => WithoutAccessKey(WaveMenuRestart);
    public static string LabelToolbarPreroll => WithoutAccessKey(WaveMenuPreroll);
    public static string LabelToolbarMarkerClick => WithoutAccessKey(WaveMenuRangeClick).Trim();
    public static string LabelToolbarSilentSkip => WithoutAccessKey(WaveMenuSilentSkip).Trim();
    public static string LabelToolbarAutoLoop => WithoutAccessKey(WaveMenuAutoLoop).Trim();
    public static string LabelToolbarHeaderStructure => WithoutAccessKey(WaveMenuHeaderStructure).Trim();
    public static string LabelToolbarAlwaysOnTop => WithoutAccessKey(WaveMenuAlwaysOnTop).Trim();
    public static string LabelToolbarCenterLock => WithoutAccessKey(WaveMenuCenterLock).Trim();
    public static string LabelToolbarForceVideoProxy => WithoutAccessKey(WaveMenuForceVideoProxy);
    public static string LabelToolbarCopyVideoProxy => WithoutAccessKey(WaveMenuCopyVideoProxy);
    public static string LabelToolbarWaveformMaximize => LabelLayoutPresetF11;
    public static string LabelToolbarMinimalChrome => LabelLayoutPresetF9;
    public static string LabelToolbarAddMarker => WithoutAccessKey(WaveMenuAddMarker);
    public static string LabelToolbarSetLoop => WithoutAccessKey(WaveMenuSetLoop);
    public static string LabelToolbarSetRegion => WithoutAccessKey(WaveMenuSetRegion);
    public static string LabelToolbarCut => WithoutAccessKey(WaveMenuCut);
    public static string LabelToolbarCopy => WithoutAccessKey(WaveMenuCopy);
    public static string LabelToolbarPaste => WithoutAccessKey(WaveMenuPaste);
    public static string LabelToolbarSilenceSelection => WithoutAccessKey(WaveMenuSilenceSelection);
    public static string LabelToolbarInsertSilence => WithoutAccessKey(WaveMenuInsertSilence);
    public static string LabelToolbarDetectSilence => WithoutAccessKey(WaveMenuDetectSilence);
    public static string LabelToolbarSelectAll => WithoutAccessKey(WaveMenuSelectAll);
    public static string LabelToolbarSelectSameColor => WithoutAccessKey(WaveMenuSelectSameColor);
    public static string LabelToolbarClearSelection => WithoutAccessKey(WaveMenuClearSelection);
    public static string LabelToolbarCrossfadeEdit => WithoutAccessKey(WaveMenuCrossfadeEdit);
    public static string LabelToolbarNormalizePerRegion => WithoutAccessKey(WaveMenuNormalizePerRegion);
    public static string LabelToolbarSampleRate => WithoutAccessKey(WaveMenuSampleRate);
    public static string LabelToolbarBitDepth => WithoutAccessKey(WaveMenuBitDepth);
    public static string LabelToolbarChannels => WithoutAccessKey(WaveMenuChannels);
    public static string LabelToolbarDeleteMarkers => WithoutAccessKey(WaveMenuDeleteMarkers);
    public static string LabelToolbarJumpToTime => WithoutAccessKey(WaveMenuFocusTime);
    public static string LabelToolbarSpectrogram => WithoutAccessKey(WaveMenuViewSpectrogram);
    public static string LabelToolbarLoudness => WithoutAccessKey(WaveMenuViewLoudness);
    public static string LabelToolbarHistory => WithoutAccessKey(WaveMenuHistory);
    public static string LabelToolbarLibraryMaximize => LabelLayoutPresetF10;
    public static string LabelToolbarAnalyzerMaximize => LabelLayoutPresetF12;
    public static string LabelToolbarLayerMusic => LabelLayoutPresetF3;
    public static string LabelToolbarColorPanel => WithoutAccessKey(WaveMenuColorPanel);
    public static string LabelToolbarSettings => WithoutAccessKey(WaveMenuSettings);
    public static string LabelToolbarManual => WithoutAccessKey(WaveMenuManual);
    public static string LabelLayoutPresetF3 => Get(
        "F3：Layer Music Checker",
        "F3: Layer Music Checker");
    public static string LabelLayoutPresetF9 => Get(
        "F09：プレイヤーモード１",
        "F09: Player mode 1");
    public static string LabelLayoutPresetF10 => Get(
        "F10：プレイヤーモード２",
        "F10: Player mode 2");
    public static string LabelLayoutPresetF11 => Get(
        "F11：エディタモード１",
        "F11: Editor mode 1");
    public static string LabelLayoutPresetF12 => Get(
        "F12：エディタモード２",
        "F12: Editor mode 2");
    public static string ToastLayerMusicNeedSelection => Get(
        "音声ファイルを選択してから F3 を押してください（最大 8 トラック）",
        "Select audio files, then press F3 (up to 8 tracks)");
    public static string ToastLayerMusicTruncated => Get(
        "先頭の 8 トラックだけを持ち込みました",
        "Only the first 8 tracks were loaded");
    public static string ToastLayerMusicKeepTwo => Get(
        "Layer Music Checker では最低 2 トラック必要です",
        "Layer Music Checker needs at least 2 tracks");
    public static string ToastLayerMusicSlotsFull => Get(
        "Layer Music Checker は最大 8 トラックです",
        "Layer Music Checker allows up to 8 tracks");
    public static string ToastLayerMusicReopenRejected => Get(
        "このファイルは Layer Music Checker に戻せません",
        "This file cannot be restored to Layer Music Checker");
    public static string LabelLayoutFullscreen => Get("全画面", "Fullscreen");
    public static string LabelLayoutFullscreenOff => Get("オフ", "Off");
    public static string LabelLayoutFullscreenOn => Get("オン", "On");
    public static string LabelLayoutFullscreenToggle => Get("トグル", "Toggle");
    public static string LabelLayoutFullscreenToggleStart => Get("初回全画面", "Initial fullscreen");
    /// <summary>表示名は「ライブラリ」。内部的にお気に入り列も含む。</summary>
    public static string LabelLayoutLibraryAndFavorites => Get("ライブラリ", "Library");
    public static string LabelLayoutShowWaveform => Get("波形表示", "Waveform");
    public static string LabelLayoutAnalyzerArea => Get("アナライザーエリア", "Analyzer area");
    public static string LabelLayoutAnalyzerDock => Get("位置", "Position");
    public static string LabelLayoutAnalyzerDockBottom => Get("下", "Bottom");
    public static string LabelLayoutAnalyzerDockTop => Get("上", "Top");
    public static string LabelLayoutToolbarAlignLeft => Get("左", "Left");
    public static string LabelLayoutToolbarAlignCenter => Get("中", "Center");
    public static string LabelLayoutToolbarAlignRight => Get("右", "Right");
    public static string LabelLayoutLevelMeter => Get("レベルメーター", "Level meter");
    public static string LabelLayoutStatusBar => Get("ステータスバー", "Status bar");
    public static string LabelLayoutPresetReset => Get("既定に戻す", "Reset to defaults");
    public static string LabelLayoutOn => Get("オン", "On");
    public static string LabelLayoutOff => Get("オフ", "Off");
    public static string LabelLibraryPlaylistDocuments => Get(
        "プレイリストに載せる書類・動画",
        "Documents and video in the playlist");
    public static string LabelLibraryShowPlaylistPdf => Get("PDF (_P)", "PDF (_P)");
    public static string LabelLibraryShowPlaylistMov => Get("MOV (_O)", "MOV (_O)");
    public static string LabelLibraryShowPlaylistMp4 => Get("MP4 (_4)", "MP4 (_4)");
    public static string LabelLibraryShowPlaylistAvi => Get("AVI (_V)", "AVI (_V)");
    public static string LabelLibraryShowPlaylistMkv => Get("MKV (_K)", "MKV (_K)");
    public static string LabelLibraryShowPlaylistWebm => Get("WebM (_W)", "WebM (_W)");
    public static string LabelLibraryShowPlaylistMpg => Get("MPG (_1)", "MPG (_1)");
    public static string LabelVideoProxyRetention => Get(
        "未使用プロキシの保存日数",
        "Unused proxy retention");
    public static string LabelVideoProxyRetentionDays(int days) =>
        days == 1
            ? Get("1 日", "1 day")
            : Format("{0} 日", "{0} days", days);
    public static string LabelFfmpegPath => Get("FFmpeg のパス", "FFmpeg Path");
    public static string FilterFfmpegExe => Get(
        "FFmpeg|ffmpeg.exe|実行ファイル|*.exe|すべて|*.*",
        "FFmpeg|ffmpeg.exe|Executable|*.exe|All|*.*");
    public static string LabelVideoProxyDisableAutoEncode => Get(
        "プロキシを自動生成しない(_D)",
        "_Do not auto-build proxies");
    public static string LabelVideoProxyUsage(long bytes) =>
        Format("現在の容量: {0}", "Current size: {0}", FormatFileBytesCompact(bytes));
    public static string ButtonVideoProxyClearAll => Get("すべて削除", "Delete all");
    public static string ConfirmVideoProxyClearAll => Get(
        "保存中の動画プロキシをすべて削除しますか？ 期限は問いません。",
        "Delete every stored video proxy now, ignoring retention?");
    public static string InfoVideoProxyCleared(int count) => count <= 0
        ? Get("削除するプロキシはありません。", "There are no proxies to delete.")
        : Format("{0} 件削除しました。", "Deleted {0} file(s).", count);
    public static string ButtonLibraryExplorerRootAdd => Get("登録", "Add");
    public static string TitleLibraryExplorerRootAdd => Get("フォルダを追加", "Add folder");
    public static string ButtonLibraryExplorerRootRemove => Get("削除", "Remove");
    public static string ButtonLibraryExplorerRootUp => Get("上へ", "Up");
    public static string ButtonLibraryExplorerRootDown => Get("下へ", "Down");
    public static string LabelLibraryCatalog => Get("ライブラリ索引", "Library catalog");
    public static string LabelLibraryCatalogUsage(long bytes) =>
        Format("現在の容量: {0}", "Current size: {0}", FormatFileBytesCompact(bytes));
    public static string ButtonLibraryCatalogClear => Get("Clear", "Clear");
    public static string ConfirmLibraryCatalogClear => Get(
        "ライブラリ索引を消去しますか？ タイトルやアーティストなどのタグ検索は、次に Ctrl+F5 で構築するまで当たりません。",
        "Clear the library catalog? Tag searches such as title and artist will miss files until the next Ctrl+F5 build.");
    public static string InfoLibraryCatalogCleared => Get(
        "ライブラリ索引を消去しました。",
        "Cleared the library catalog.");
    public static string LabelSettingsBackup => Get("設定のバックアップ", "Settings backup");
    public static string HintSettingsBackup => Get(
        "テーマ／配色、スピーカー配置、VST 一覧などをファイルに書き出し、別の PC で読み込めます。使えないデバイスやパスは読み込み時にスキップします。",
        "Export themes / colors, speaker layouts, the VST list, and other settings to a file, then import on another PC. Unavailable devices and paths are skipped on import.");
    public static string ButtonSettingsExport => Get("書き出し", "Export");
    public static string ButtonSettingsImport => Get("読み込み", "Import");
    public static string TitleSettingsExport => Get("設定を書き出し", "Export settings");
    public static string TitleSettingsImport => Get("設定を読み込み", "Import settings");
    public static string FilterSettingsTransfer => Get(
        "Sonic Anvil 設定 (*.anvilsettings.json)|*.anvilsettings.json|JSON (*.json)|*.json|すべてのファイル (*.*)|*.*",
        "Sonic Anvil settings (*.anvilsettings.json)|*.anvilsettings.json|JSON (*.json)|*.json|All files (*.*)|*.*");
    public static string InfoSettingsExported => Get(
        "設定を書き出しました。",
        "Settings exported.");
    public static string ErrorSettingsExportFailed => Get(
        "設定の書き出しに失敗しました。",
        "Could not export settings.");
    public static string ErrorSettingsImportFailed => Get(
        "設定ファイルを読めませんでした。",
        "Could not read the settings file.");
    public static string InfoSettingsImported => Get(
        "設定を読み込みました。",
        "Settings imported.");
    public static string InfoSettingsImportedWithSkips(int count) => Format(
        "設定を読み込みました。この PC では使えないため {0} 件をスキップしました。",
        "Settings imported. Skipped {0} item(s) that are unavailable on this PC.",
        count);
    public static string TitleSettingsImportSkips => Get(
        "スキップした項目",
        "Skipped items");
    public static string SkipSettingsOpenDocuments => Get(
        "開いていた／閉じたタブ（セッション）",
        "Open / closed documents (session)");
    public static string SkipSettingsSpeakerDevice(string preset, string device) => Format(
        "スピーカー「{0}」のデバイス: {1}",
        "Speaker \"{0}\" device: {1}",
        preset,
        device);
    public static string SkipSettingsPlaybackDevice(string device) => Format(
        "再生デバイス: {0}",
        "Playback device: {0}",
        device);
    public static string SkipSettingsRecordDevice(string device) => Format(
        "録音デバイス: {0}",
        "Record device: {0}",
        device);
    public static string SkipSettingsPath(string label, string path) => Format(
        "{0}: {1}",
        "{0}: {1}",
        label,
        path);
    public static string SkipSettingsPathLame => Get("LAME", "LAME");
    public static string SkipSettingsPathFfmpeg => Get("FFmpeg", "FFmpeg");
    public static string SkipSettingsPathWallpaper => Get("壁紙", "Wallpaper");
    public static string SkipSettingsPathLibrary => Get("ライブラリの場所", "Library path");
    public static string SkipSettingsPathLastOpen => Get("最後に開いたフォルダ", "Last open folder");
    public static string SkipSettingsPathLastExport => Get("最後の書き出しフォルダ", "Last export folder");
    public static string SkipSettingsPathLastBounce => Get("最後のバウンス", "Last bounce path");
    public static string SkipSettingsPathLastDocument => Get("最後のドキュメント", "Last document");
    public static string SkipSettingsPathWaapi => Get("Wwise パス", "Wwise path");
    public static string SkipSettingsPathWaapiProject => Get("Wwise プロジェクト", "Wwise project");
    public static string SkipSettingsPathWaapiOutput => Get("Wwise 出力", "Wwise output");
    public static string SkipSettingsPathVst3 => Get("VST3 検索フォルダ", "VST3 search folder");
    public static string SkipSettingsPathLibraryRoot => Get("ライブラリルート", "Library root");
    public static string SkipSettingsPathLibraryFavorite => Get("お気に入り", "Library favorite");
    public static string SkipSettingsPathFileColor => Get("ファイル色", "File color");
    public static string SkipSettingsVstPath(string kind, string path) => Format(
        "VST インサート（{0}）: {1}",
        "VST insert ({0}): {1}",
        kind,
        path);
    public static string SkipSettingsVstPluginList(string name, string path) => Format(
        "VST プラグイン一覧「{0}」: {1}",
        "VST plug-in list \"{0}\": {1}",
        name,
        path);

    public static string LabelEnvironmentReset => Get("環境の全初期化", "Reset all environment");
    public static string HintEnvironmentReset => Get(
        "設定・VST 一覧・セッション・プロキシ／ライブラリキャッシュなどをすべて既定に戻します。元に戻せません。",
        "Resets settings, the VST list, sessions, and proxy / library caches to defaults. This cannot be undone.");
    public static string ButtonEnvironmentReset => Get("環境の全初期化", "Reset all environment");
    public static string TitleEnvironmentReset => Get("環境の全初期化", "Reset all environment");
    public static string MessageEnvironmentReset => Get(
        "次をすべて削除または既定値に戻します。\n・アプリ設定（settings.json）\n・VST プラグイン一覧（vst-plugins.json）\n・編集セッション／未保存タブの保存データ\n・動画プロキシキャッシュ\n・ライブラリ索引・メディアキャッシュ\n・一時スペクトログラムキャッシュ\n\nこの操作は取り消せません。",
        "This will delete or reset all of the following:\n• App settings (settings.json)\n• VST plug-in list (vst-plugins.json)\n• Edit sessions / saved open tabs\n• Video proxy cache\n• Library catalog and media cache\n• Temporary spectrogram cache\n\nThis cannot be undone.");
    public static string InfoEnvironmentResetDone => Get(
        "環境を初期化しました。設定画面を閉じます。",
        "Environment reset. Settings will close.");

    public static string LabelVstUseSteinbergHostCache => Get(
        "Cubase / Nuendo のプラグインキャッシュを使う（この PC の候補を足す）",
        "Use Cubase / Nuendo plug-in cache (add candidates from this PC)");
    public static string LabelVst3SearchPaths => Get(
        "VST3 検索フォルダ（空なら既定のフォルダ）",
        "VST3 search folders (empty = default folders)");
    public static string TitleVst3SearchPathAdd => Get("VST3 フォルダを追加", "Add VST3 folder");
    public static string LabelVstPluginList => Get("見つかったプラグイン", "Discovered plug-ins");
    public static string HintVstSteinbergHostCache => Get(
        "オン時、この PC の Cubase / Nuendo キャッシュ（vst3plugins.xml）から実体があるプラグインをスキャン候補に足します。無い path は無視。各 PC でスキャンしてください。",
        "When on, scan also adds plug-ins listed in this PC’s Cubase / Nuendo cache (vst3plugins.xml) if they still exist. Missing paths are ignored. Scan on each PC.");
    public static string HintVstInstrumentsAutoExcluded => Get(
        "Instrument 系（シンセ・サンプラーなど）と OnlyARA はスキャン時に自動で「認識しない」側へ振り分けます。",
        "Instrument plug-ins (synths, samplers, and so on) and OnlyARA plug-ins are moved to \"Not recognized\" automatically on scan.");
    public static string ButtonVstScan => Get("スキャン", "Scan");
    public static string ButtonVstScanning => Get("スキャン中", "Scanning");
    public static string ButtonVstClear => Get("一覧をクリア", "Clear list");
    public static string ConfirmVstClear => Get(
        "VST プラグイン一覧を消去しますか？ 再度スキャンするまで一覧は空になります。",
        "Clear the VST plug-in list? The list stays empty until you scan again.");
    public static string InfoVstScanned(int count, int failed, int instruments = 0, int ara = 0)
    {
        var lines = new List<string>
        {
            Format(
                "{0} 件の VST3 プラグインが見つかりました。",
                "Found {0} VST3 plug-in(s).",
                count),
        };
        if (failed > 0)
        {
            lines.Add(Format(
                "認識に失敗した {0} 件は「認識しない」側へ移しました。",
                "{0} plug-in(s) could not be recognized and were moved to \"Not recognized\".",
                failed));
        }

        if (instruments > 0)
        {
            lines.Add(Format(
                "楽器（Instrument）{0} 件は本アプリでは使わないため「認識しない」側へ移しました。",
                "{0} instrument plug-in(s) were moved to \"Not recognized\" because this app does not use them.",
                instruments));
        }

        if (ara > 0)
        {
            lines.Add(Format(
                "OnlyARA {0} 件は本アプリでは使えないため「認識しない」側へ移しました。",
                "{0} OnlyARA plug-in(s) were moved to \"Not recognized\" because this app does not support ARA.",
                ara));
        }

        return string.Join("\n", lines);
    }
    public static string LabelVstExcluded(int count) => Format("認識しない（{0}）", "Not recognized ({0})", count);
    public static string LabelVstRecognized(int count) => Format("認識する（{0}）", "Recognized ({0})", count);
    public static string ButtonVstPluginAdd => Get("追加 >>", "Add >>");
    public static string ButtonVstPluginRemove => Get("<< 除外", "<< Exclude");
    public static string ColumnVstName => Get("名前", "Name");
    public static string ColumnVstVendor => Get("ブランド", "Brand");
    public static string ColumnVstCategory => Get("種別", "Category");
    public static string ColumnVstStatus => Get("状態", "Status");
    public static string LabelVstStatusManual => Get("手動", "Manual");
    public static string LabelVstStatusFailed => Get("認識失敗", "Failed");
    public static string LabelVstStatusInstrument => Get("楽器", "Instrument");
    public static string LabelVstStatusAra => Get("OnlyARA", "OnlyARA");
    public static string LabelVstFailureReason(string? code) => code switch
    {
        "missing" => Get("ファイルが見つかりません。", "The file was not found."),
        "empty-bundle" => Get(
            "バンドル内にバイナリも moduleinfo.json もありません。",
            "The bundle contains neither a binary nor moduleinfo.json."),
        "moduleinfo-corrupt" => Get(
            "moduleinfo.json が壊れていて、バイナリもありません。",
            "moduleinfo.json is corrupt and no binary was found."),
        "unreadable" => Get("フォルダまたはファイルを読めません。", "The folder or file could not be read."),
        null or "" => string.Empty,
        _ => code,
    };
    public static string TooltipVstManual => Get(
        "手動で「認識しない」にしたプラグインです。「追加 >>」で戻せます。",
        "Excluded manually. Use \"Add >>\" to recognize it again.");
    public static string TooltipVstInstrument => Get(
        "楽器（Instrument）プラグインのため、本アプリでは認識しません。「追加 >>」で強制的に認識させることもできます（次のスキャンで再判定）。",
        "Instrument plug-ins are excluded in this app. You can force recognition with \"Add >>\" (re-checked on the next scan).");
    public static string TooltipVstAra => Get(
        "OnlyARA プラグインのため、本アプリでは認識しません。「追加 >>」で強制的に認識させることもできます（次のスキャンで再判定）。",
        "OnlyARA plug-ins are excluded in this app. You can force recognition with \"Add >>\" (re-checked on the next scan).");
    public static string TooltipVstFailed(string reason) => Format(
        "認識に失敗しました: {0}\n「追加 >>」で強制的に認識させることもできます（次のスキャンで再判定）。",
        "Recognition failed: {0}\nYou can force it with \"Add >>\" (re-checked on the next scan).",
        reason);
    public static string InfoVstCleared => Get(
        "VST プラグイン一覧を消去しました。",
        "Cleared the VST plug-in list.");
    public static string ErrorVstScanFailed(string detail) => Format(
        "VST3 のスキャンに失敗しました。\n{0}",
        "VST3 scan failed.\n{0}",
        detail);
    public static string ErrorVstListSaveFailed => Get(
        "VST プラグイン一覧を保存できませんでした。",
        "Could not save the VST plug-in list.");
    public static string LabelVstNotScanned => Get(
        "未スキャン（「スキャン」を押すと一覧を取得します）",
        "Not scanned yet (press Scan to build the list)");
    public static string LabelVstScanStatus(int count, int recognized, int failed, DateTimeOffset scannedAtUtc) => Format(
        "{0} 件（認識 {1} ・ 認識失敗 {2}） ・ 最終スキャン {3}",
        "{0} plug-in(s) (recognized {1} · failed {2}) · Last scanned {3}",
        count,
        recognized,
        failed,
        scannedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture));
    public static string LabelSettingsInput => Get("録音", "Recording");
    public static string LabelSettingsOutput => Get("再生", "Playback");
    public static string LabelSpeaker => Get("スピーカー", "Speakers");
    public static string LabelSpeakerIo => Get("スピーカーと入出力", "Speakers and I/O");
    public static string LabelSpeakerVisibility => Get("有効にするスピーカー定義", "Speaker definitions to enable");
    public static string LabelSpeakerPreferAutoSelect => Get("優先", "Prefer");
    public static string TipSpeakerPreferAutoSelect => Get(
        "自動スピーカー選択がオンのとき、同本数／同マスクの候補の中でこれを先に選びます。複数に付けると意図とずれることがあるので、よく使う定義だけにしてください。",
        "When auto speaker selection is on, this layout is chosen first among same channel-count or same-mask candidates. Prefer only the layouts you use often if several would match.");
    public static string ButtonAddCustomSpeakerLayout => Get("カスタムを追加(_A)", "Add _custom");
    public static string ButtonEditCustomSpeakerLayout => Get("編集(_E)", "_Edit");
    public static string ButtonRemoveCustomSpeakerLayout => Get("削除(_D)", "_Delete");
    public static string DialogCustomSpeakerLayoutAddTitle => Get(
        "カスタムスピーカー配置",
        "Custom speaker layout");
    public static string DialogCustomSpeakerLayoutEditTitle => Get(
        "カスタムスピーカー配置を編集",
        "Edit custom speaker layout");
    public static string LabelCustomSpeakerLayoutName => Get("名前", "Name");
    public static string LabelCustomSpeakerLayoutChannels => Get("チャンネル数", "Channels");
    public static string LabelCustomSpeakerLayoutDefaultName => Get("カスタム", "Custom");
    public static string CustomSpeakerLayoutNameRequired => Get(
        "名前を入力してください。",
        "Enter a name.");
    public static string ConfirmRemoveCustomSpeakerLayout(string name) => Format(
        "カスタム配置「{0}」を削除しますか？",
        "Delete custom layout \"{0}\"?",
        name);
    public static string LabelAutoSpeakerSelect => Get("自動スピーカー選択(_S)", "Auto _speaker selection");
    public static string TipAutoSpeakerSelect => Get(
        "WAVE/AIFF のチャンネルマスクが有効なスピーカー配置（カスタム含む）に一致すれば、本数の推定より先にその配置へ切り替えます。「優先」が付いた定義は、同本数／同マスクの規定より先に選びます。",
        "If the WAVE/AIFF channel mask matches an enabled speaker layout (including custom), that layout is chosen before falling back to channel-count matching. Layouts marked Prefer win over the built-in same-count / same-mask default.");
    public static string TipSpeakerLayoutPreviewConflict => Get(
        "ファイルのチャンネルマスク／本数と、いまのスピーカー設定が一致しません。必要な配置が無効だと切り替えられず、プレビューや再生の割り当てがずれることがあります。",
        "The file’s channel mask or channel count does not match the current speaker layout. If the needed layout is disabled you cannot switch, and preview or playback routing may be wrong.");
    public static string ButtonSineMinusTwenty => Get("Sine -20 dB", "Sine -20 dB");
    public static string ButtonChannelVoice => Get("Voice", "Voice");
    public static string LabelPortOff => Get("なし", "Off");
    public static string LabelAudioApiWaveOut => Get("WaveOut", "WaveOut");
    public static string LabelAudioApiWasapi => Get("WASAPI", "WASAPI");
    public static string LabelAudioApiAsio => Get("ASIO", "ASIO");
    public static string ButtonOk => Get("OK", "OK");
    /// <summary>OK。O にアンダーバー（Alt+O）。設定など Enter では確定しないダイアログ向け。</summary>
    public static string ButtonOkMnemonic => Get("_OK", "_OK");
    public static string ButtonCancel => Get("Cancel", "Cancel");
    /// <summary>Cancel。C にアンダーバー（Alt+C）。設定ダイアログ向け。</summary>
    public static string ButtonCancelMnemonic => Get("_Cancel", "_Cancel");
    public static string ButtonClose => Get("Close", "Close");
    /// <summary>Close。C にアンダーバー（Alt+C）。Esc では閉じないウィンドウ向け。</summary>
    public static string ButtonCloseMnemonic => Get("_Close", "_Close");
    public static string ButtonNo => Get("No", "No");
    /// <summary>No。N にアンダーバー（Alt+N）。</summary>
    public static string ButtonNoMnemonic => Get("_No", "_No");
    /// <summary>Yes。Y にアンダーバー（Alt+Y）。</summary>
    public static string ButtonYesMnemonic => Get("_Yes", "_Yes");
    public static string ButtonYesNoCancel => ButtonCancelMnemonic;
    /// <summary>まとめて保存して閉じる。S にアンダーバー（Alt+S）。</summary>
    public static string ButtonSaveAllAndClose => Get("すべて保存して閉じる(_S)", "_Save all and close");
    /// <summary>まとめて破棄して閉じる。D にアンダーバー（Alt+D）。</summary>
    public static string ButtonDiscardAllAndClose => Get("すべて保存せずに閉じる(_D)", "Close without saving any (_D)");
    /// <summary>まとめて保存。S にアンダーバー（Alt+S）。</summary>
    public static string ButtonSaveAll => Get("すべて保存(_S)", "_Save all");
    /// <summary>まとめて破棄。D にアンダーバー（Alt+D）。</summary>
    public static string ButtonDiscardAll => Get("すべて破棄(_D)", "_Discard all");
    public static string ConfirmRecord => Get("録音を開始します。", "Start recording.");
    public static string ConfirmRecordSilentSkip(double thresholdDb, int padMs) => Format(
        "Silent Skip をオンにすると、ピークが {0} dB を超えたときだけ録音します。しきい値を下回るとすぐ無音を挟み、{1} ms で止めます。しきい値と無音の尺は設定から変えられます。",
        "When Silent Skip is on, recording writes only audio above {0} dB. When the level falls, silence is inserted immediately and stops at {1} ms. The threshold and silence length can be changed in Settings.",
        thresholdDb.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture),
        padMs);
    public static string DialogSettingsTitle => Get("設定", "Settings");
    public static string LabelUiLanguage => Get("言語", "Language");
    public static string LabelUiScale => Get("表示倍率", "UI scale");
    public static string LabelMultiFileArrange => Get("複数ファイル", "Multiple files");
    public static string LabelMultiFileArrangeTabs => Get("タブのまま", "Keep tabs");
    public static string LabelMultiFileArrangeHorizontal => Get("左右", "Side by side");
    public static string LabelMultiFileArrangeVertical => Get("上下", "Stacked");
    public static string LabelMultiFileArrangeGrid => Get("上下左右", "Grid");
    public static string WarnTileArrangeTooSmall => Get(
        "ウィンドウが狭いため、タイル表示（上下・左右・格子）を配置できません。ウィンドウを広げてから再度お試しください。",
        "The window is too small for tile layout (stacked, side by side, or grid). Enlarge the window and try again.");
    public static string LabelAppLaunchMode => Get("起動モード", "Startup mode");
    public static string LabelAppLaunchModeHint => Get(
        "引数なし起動で有効。前回タブがあるときも適用（プレイヤー起動ならリストとして軽く戻す）。",
        "Applies on argument-less launch. Also after restoring tabs (player starts them as a light playlist).");
    public static string LabelDefaultAudioFormat => Get("既定 Wave フォーマット", "Default Wave format");
    public static string LabelDefaultSampleRate => Get("サンプルレート", "Sample rate");
    public static string LabelDefaultBitDepth => Get("ビット深度", "Bit depth");
    public static string LabelDefaultChannelLayout => Get("チャンネル", "Channels");
    public static string LabelWallpaper => Get("壁紙", "Wallpaper");
    public static string LabelWallpaperPath => Get("壁紙画像", "Wallpaper image");
    public static string LabelWallpaperOpacity => Get("壁紙の不透明度", "Wallpaper opacity");
    /// <summary>設定・一般。ジャケット由来の動的背景色の動き。</summary>
    public static string LabelEnableBackgroundAnimation => Get(
        "背景アニメーション速度(_B)",
        "Background animation _speed");
    public static string LabelControlCornerRadius => Get("GUI の角の丸み", "GUI corner radius");
    public static string ButtonWallpaperClear => Get("クリア", "Clear");
    public static string FilterWallpaperImage => Get(
        "画像|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff|すべてのファイル|*.*",
        "Image|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff|All files|*.*");
    public static string LabelFileAssociations => Get("関連付け", "File associations");
    public static string ButtonFileAssociationsAllOn => Get("すべてオン", "All on");
    public static string ButtonFileAssociationsAllOff => Get("すべてオフ", "All off");
    public static string LabelFileAssociationsAudio => Get("オーディオ", "Audio");
    public static string LabelFileAssociationsVideo => Get("ビデオ", "Video");
    public static string LabelLanguageAuto => Get("Auto", "Auto");
    public static string LabelLanguageJapanese => Get("Japanese", "Japanese");
    public static string LabelLanguageEnglish => Get("English", "English");
    public static string LabelFadeCurveDefaults => Get("フェードカーブ既定", "Default Fade Curves");
    public static string LabelDefaultFadeIn => Get("波形フェードイン", "Waveform Fade In");
    public static string LabelDefaultFadeOut => Get("波形フェードアウト", "Waveform Fade Out");
    public static string DialogNewDocumentTitle => Get("新規", "New");
    public static string DialogAboutTitle => Get("バージョン情報", "About");
    public static string DialogLicenseTitle => Get("ライセンス", "License");
    public static string DialogLicenseMissing => Get(
        "THIRD_PARTY_NOTICES.md を読み込めませんでした。",
        "Could not read THIRD_PARTY_NOTICES.md.");
    /// <summary>バージョン情報ダイアログの版表示。言語に関わらず Version。</summary>
    public static string AboutVersionLabel(string version) => "Version " + version;

    /// <summary>バージョン情報ダイアログから GitHub Releases を開くリンク。言語に関わらず英語。</summary>
    public const string AboutReleasesLink = "Release Page";
    public static string DialogSilenceDetectTitle => Get("無音・ヒット検出", "Silence & Hit Detection");
    public static string LabelSilenceDetectOpenThreshold => Get("オープンスレッショルド", "Open Threshold");
    public static string LabelSilenceDetectCloseThreshold => Get("クローズスレッショルド", "Close Threshold");
    public static string LabelSilenceDetectLink => Get("リンク(_L)", "_Link");
    public static string LabelSilenceDetectMinGate => Get("次のゲートまでの最小時間", "Minimum Time to Next Gate");
    public static string LabelSilenceDetectMinClose => Get("クローズまでの最小時間", "Minimum Time to Close");
    public static string LabelSilenceDetectPreRoll => Get("プリロール", "Pre-Roll");
    public static string LabelSilenceDetectPostRoll => Get("ポストロール", "Post-Roll");
    public static string LabelSilenceDetectFadeIn => Get("カット時フェードイン", "Cut Fade In");
    public static string LabelSilenceDetectFadeOut => Get("カット時フェードアウト", "Cut Fade Out");
    public static string LabelSilenceDetectTargetSelection => Get("対象: 選択範囲", "Target: selection");
    public static string LabelSilenceDetectTargetEntire => Get("対象: ファイル全体", "Target: entire file");
    public static string LabelSilenceDetectEdgesOnly => Get("冒頭＆末尾のみ(_S)", "_Start & end only");
    public static string LabelSilenceDetectEntire => Get("全体(_A)", "Entire (_A)");
    public static string LabelSilenceDetectDelete => Get("無音を削除(_D)", "_Delete silence");
    public static string LabelSilenceDetectCreateRegions => Get("音があるところへリージョン付加(_R)", "Add _regions to audio");
    public static string LabelSilenceDetectCreateMarkers => Get("音があるところへマーカー付与(_M)", "Add _markers to audio");
    public static string LabelSilenceDetectHitPoints => Get("ヒットポイントにマーカー(_H)", "Mark _hit points");
    public static string LabelHitPointThreshold => Get("ヒットのスレッショルド", "Hit Threshold");
    public static string LabelHitPointMinGap => Get("ヒット間隔の最小時間", "Minimum Time Between Hits");
    public static string LabelHitPointRise => Get("立ち上がり比率", "Rise Ratio");
    public static string LabelHitPointRiseDefault(int percent) => Format(
        "既定{0}",
        "Default {0}",
        percent.ToString(System.Globalization.CultureInfo.InvariantCulture) + LabelPercent);
    public static string ConfirmSilenceDetectSelectedFiles(int count) => Format(
        "選択した {0} 個のファイルに、現在の無音・ヒット検出設定を適用しますか？",
        "Apply the current Silence & Hit Detection settings to the {0} selected files?",
        count);
    public static string SilenceDetectDetectedSpans(int count) => Format(
        "{0}のリージョンを検出",
        "{0} region(s) detected",
        count);
    public static string ErrorNoSilenceDetectSpans => Get(
        "検出できる区間がありません。",
        "No spans were detected.");
    public static string HitPointDetectedCount(int count) => Format(
        "{0} のヒットポイントを検出",
        "{0} hit point(s) detected",
        count);
    public static string ErrorNoHitPoints => Get(
        "検出できるヒットポイントがありません。",
        "No hit points were detected.");
    public static string LabelSettingsExportAudio => Get("オーディオ", "Audio");
    public static string LabelSettingsExportMovie => Get("ムービー", "Movie");
    public static string LabelWindowsMp3BitRate => Get(
        "Windows ビットレート（LAME を使わないとき）",
        "Windows Bit Rate (when not using LAME)");
    public static string LabelKbps => Get("kbps", "kbps");
    public static string LabelLamePath => Get("LAME のパス", "LAME Path");
    public static string LabelLameOptions => Get("LAME オプション", "LAME Options");
    public static string LabelExportParallel => Get("同時処理数", "Parallel job count");
    public static string LabelExportParallelHint => Get(
        "Auto を推奨。手動の場合、CPU コア数の 1/2 までを推奨",
        "Auto recommended. For manual, up to ½ of CPU cores");
    public static string LabelExportParallelAuto(int workers) => Format(
        "Auto（{0}）",
        "Auto ({0})",
        workers);
    public static string ButtonBrowse => Get("参照", "Browse");
    public static string FilterLameExe => Get(
        "LAME|lame.exe|実行ファイル|*.exe|すべて|*.*",
        "LAME|lame.exe|Executable|*.exe|All|*.*");
    public static string FilterSaveMp3 => Get("MP3|*.mp3", "MP3|*.mp3");
    public static string MenuSaveMp3 => Get("MP3 として保存", "Save as MP3");
    public static string ErrorLameFailed => Get(
        "LAME での MP3 変換に失敗しました。",
        "LAME failed to encode the MP3.");
    public static string ErrorWindowsMp3Failed => Get(
        "Windows での MP3 変換に失敗しました。",
        "Windows failed to encode the MP3.");
    public static string LabelMp3EncoderLame => Get("LAME", "LAME");
    public static string LabelMp3EncoderWindows => Get("Windows", "Windows");
    public static string InfoMp3Wrote(Mp3EncoderKind encoder) => encoder == Mp3EncoderKind.Lame
        ? Get("LAME で MP3 を書き出しました。", "Wrote the MP3 with LAME.")
        : Get("Windows で MP3 を書き出しました。", "Wrote the MP3 with Windows.");
    public static string FilterSaveWave => Get("Wave|*.wav", "Wave|*.wav");
    public static string FilterTabTimeCsv => Get("CSV|*.csv|すべて|*.*", "CSV|*.csv|All|*.*");
    public static string FilterTabTimePdf => Get("PDF|*.pdf|すべて|*.*", "PDF|*.pdf|All|*.*");
    public static string MenuExportWave => Get("Wave として保存", "Save as Wave");
    public static string MenuExportMp3 => Get("MP3 として保存", "Save as MP3");
    public static string ExportFolderTitle => Get("書き出し先フォルダ", "Export folder");
    public static string SaveFolderTitle => Get("保存先フォルダ", "Save folder");
    public static string ConfirmMp3SaveDropsMeta => Get(
        "この MP3 には、MP3 へ保存できない情報があります（マーカーなど）。\n\nWave で保存するか、情報を捨てて MP3 のまま保存するか選んでください。",
        "This MP3 has information that cannot be stored in MP3 (such as markers).\n\nSave as Wave, or save as MP3 and discard that information?");
    public static string ButtonSaveWave => Get("Wave で保存(_W)", "Save as _Wave");
    public static string ButtonSaveMp3DiscardMeta => Get("MP3 のまま保存(_M)", "Save as _MP3");
    public static string ConfirmOverwriteFiles(int count, string list) => Format(
        "既にあるファイルが {0} 件あります。上書きしますか？{1}{1}{2}{1}{1}OK = 上書き、No = それらをスキップ、Cancel = 中止",
        "{0} existing file(s). Overwrite them?{1}{1}{2}{1}{1}OK = overwrite, No = skip them, Cancel = stop",
        count,
        Environment.NewLine,
        list);
    public static string OverwriteMoreFiles(int hidden, int total) => Format(
        "ほか {0} 件（合計 {1} 件）",
        "and {0} more ({1} total)",
        hidden,
        total);
    public static string ExportNone => Get(
        "書き出すファイルがありません。",
        "There is nothing to export.");
    public static string ExportWaveDone(int count) => Format(
        "Wave を {0} 件書き出しました。",
        "Exported {0} Wave file(s).",
        count);
    public static string ExportMp3Done(int count, Mp3EncoderKind encoder) => Format(
        "{1} で MP3 を {0} 件書き出しました。",
        "Exported {0} MP3 file(s) with {1}.",
        count,
        encoder == Mp3EncoderKind.Lame ? LabelMp3EncoderLame : LabelMp3EncoderWindows);
    public static string ExportPartial(
        int ok,
        int skipped,
        int failed,
        string? encoder,
        string errors) => Format(
        "成功 {0} 件{1}{2}スキップ {3} 件{2}失敗 {4} 件{5}",
        "Succeeded: {0}{1}{2}Skipped: {3}{2}Failed: {4}{5}",
        ok,
        string.IsNullOrEmpty(encoder) ? string.Empty : Format("（{0}）", " ({0})", encoder),
        Environment.NewLine,
        skipped,
        failed,
        string.IsNullOrWhiteSpace(errors) ? string.Empty : Environment.NewLine + errors);

    public static string LabelMono => Get("Mono", "Mono");

    public static string LabelMonitorMono => Get("MONO", "MONO");

    public static string TooltipMonitorMono => Get(
        "MONO：ステレオをモノラルに畳んで聴く（クリック／Alt+Shift+M）",
        "MONO: fold stereo to mono (click / Alt+Shift+M)");

    public static string TooltipMonitorMonoUnavailable => Get(
        "MONO：ステレオソースのみ（スピーカー設定に関係なく、ソースが多チャンネル）",
        "MONO: stereo sources only (multi-channel source, regardless of speaker setup)");

    public static string LabelMonitorDim => Get("DIM", "DIM");

    public static string TooltipMonitorDim(double db) => Format(
        "DIM：モニターを {0}（クリック／Alt+Shift+D）",
        "DIM: monitor {0} (click / Alt+Shift+D)",
        FormatSignedDb(db));

    public static string LabelMonitorLowCut => Get("LC", "LC");

    public static string TooltipMonitorLowCut(double hz) => Format(
        "LC：モニターに {0} Hz ローシェルフ −20 dB（クリック／Alt+Shift+C）",
        "LC: {0} Hz low-shelf −20 dB on monitor (click / Alt+Shift+C)",
        hz.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));

    public static string TooltipMonitorBpm => Get(
        "BPM：解析・表示・クリック（クリック／Alt+Shift+B）。既定オフ。表示は拍間隔から算出",
        "BPM: analysis, display, and click (click / Alt+Shift+B). Default off. Display from beat intervals");

    public static string LabelMonitor => Get("モニター", "Monitor");

    public static string LabelMonitorDimAmount => Get(
        "DIM 減衰",
        "DIM attenuation");

    public static string ErrorMonitorDimDbRange => Get(
        "DIM 減衰は -60 から 0 の dB で入力してください。",
        "Enter a DIM attenuation between -60 and 0 dB.");

    public static string LabelMonitorLowCutCutoff => Get(
        "ローカット周波数",
        "Low-cut frequency");

    public static string ErrorMonitorLowCutHzRange => Get(
        "ローカット周波数は 20 から 500 の Hz で入力してください。",
        "Enter a low-cut frequency between 20 and 500 Hz.");

    public static string LabelStereo => Get("Stereo", "Stereo");
    public static string LabelHertz => Get("Hz", "Hz");
    public static string LabelPeak => Get("Peak", "Peak");
    public static string LabelRms => Get("RMS", "RMS");
    public static string LabelNormalize => Get("ノーマライズ", "Normalize");
    public static string LabelNormalizePreset => Get("プリセット(_P)", "_Preset");
    public static string LabelNormalizePresetBlank => Get("（プリセット）", "(Preset)");
    public static string LabelNormalizePresetSave => Get("保存(_S)", "_Save");
    public static string LabelNormalizePresetRename => Get("名前変更(_M)", "Rena_me");
    public static string LabelNormalizePresetDelete => Get("削除(_D)", "_Delete");
    public static string LabelNormalizePeak => Get("Peak(_K)", "Pea_k");
    public static string LabelNormalizeRms => Get("RMS(_R)", "_RMS");
    public static string LabelNormalizeLufs => Get("LKFS(_L)", "_LKFS");
    public static string LabelNormalizeGain => Get("ゲイン", "Gain");
    public static string LabelChannelConvert => Get("チャンネル コンバータ", "Channel Converter");
    public static string LabelSampleRateConvert => Get("サンプルレート コンバータ", "Sample Rate Converter");
    public static string LabelSampleRateConvertOutput => Get("出力サンプルレート(_R)", "Output Sample _Rate");
    public static string LabelSampleRateConvertSemitones => Get("半音(_T)", "Semi_tones");
    public static string LabelSampleRateConvertCustom => Get("任意(_Z)", "Custom H_z");
    public static string LabelSampleRateHeaderOnly => Get(
        "サンプルレートのみを設定（リサンプリングしない）(_H)",
        "Set sample rate only (no resampling) (_H)");
    public static string LabelSampleRateHeaderOnlySuffix => Get("（ヘッダのみ）", " (header only)");
    public static string LabelSampleRateConvertSize => Get("推定容量", "Estimated size");
    public static string ButtonSampleRateConvertPreview => Get("Preview(_V)", "Pre_view");
    public static string LabelChannelConvertPreset => LabelNormalizePreset;
    public static string LabelChannelConvertPresetBlank => LabelNormalizePresetBlank;
    public static string LabelChannelConvertPresetSave => LabelNormalizePresetSave;
    public static string LabelChannelConvertPresetRename => LabelNormalizePresetRename;
    public static string LabelChannelConvertPresetDelete => LabelNormalizePresetDelete;
    public static string LabelChannelConvertOutputChannels => Get("出力チャンネル(_U)", "O_utput Channels");
    public static string LabelChannelConvertSource(int index) => Format(
        "ソース {0}",
        "Source {0}",
        Math.Max(1, index));
    public static string LabelChannelConvertOutput(int index) => Format(
        "出力 {0}",
        "Output {0}",
        Math.Max(1, index));
    public static string LabelChannelConvertInvertMix => Get("ミックスの反転", "Invert Mix");
    public static string LabelChannelConvertPresetStereoToMono => Get(
        "[Preset] ステレオからモノ",
        "[Preset] Stereo to Mono");
    public static string LabelChannelConvertPresetStereoToMonoLeft => Get(
        "[Preset] ステレオからモノ（Lのみ）",
        "[Preset] Stereo to Mono (L only)");
    public static string LabelChannelConvertPresetStereoToMonoRight => Get(
        "[Preset] ステレオからモノ（Rのみ）",
        "[Preset] Stereo to Mono (R only)");
    public static string LabelChannelConvertPresetMonoToStereo => Get(
        "[Preset] モノからステレオ",
        "[Preset] Mono to Stereo");
    public static string LabelChannelConvertPreset51ToStereo => Get(
        "[Preset] 5.1ch からステレオ",
        "[Preset] 5.1ch to Stereo");
    public static string FormatChannelConvertPercent(double percent) =>
        Math.Round(percent, 1, MidpointRounding.AwayFromZero)
            .ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
        + " %";

    public static string TitleNormalizePresetSave => Get("プリセットを保存", "Save Preset");
    public static string TitleNormalizePresetRename => Get("プリセット名を変更", "Rename Preset");
    public static string TitleNormalizePresetDelete => Get("プリセットの削除", "Delete Preset");
    public static string TitleNormalizePresetReplace => Get("プリセットの上書き", "Overwrite Preset");
    public static string TitleChannelConvertPresetSave => TitleNormalizePresetSave;
    public static string TitleChannelConvertPresetRename => TitleNormalizePresetRename;
    public static string TitleChannelConvertPresetDelete => TitleNormalizePresetDelete;
    public static string TitleChannelConvertPresetReplace => TitleNormalizePresetReplace;
    public static string ErrorChannelConvertPresetNameEmpty => ErrorNormalizePresetNameEmpty;
    public static string WarnChannelConvertPresetDelete(string name) => WarnNormalizePresetDelete(name);
    public static string WarnChannelConvertPresetReplaceName(string name) => WarnNormalizePresetReplaceName(name);
    public static string ErrorNormalizePresetNameEmpty => Get(
        "プリセット名を入力してください。",
        "Enter a preset name.");
    public static string WarnNormalizePresetDelete(string name) => Get(
        $"プリセット「{name}」を削除しますか？",
        $"Delete preset \"{name}\"?");
    public static string WarnNormalizePresetReplaceName(string name) => Get(
        $"同名のプリセット「{name}」を上書きしますか？",
        $"Overwrite preset \"{name}\"?");
    public static string FormatNormalizeTargetPeak(double targetDb) =>
        LabelPeak + " " + FormatLevelDb(targetDb);
    public static string FormatNormalizeTargetRms(double targetDb) =>
        LabelRms + " " + FormatLevelDb(targetDb);
    public static string FormatNormalizeTargetLufs(double targetLufs)
    {
        var value = Math.Round(targetLufs, 1, MidpointRounding.AwayFromZero);
        return value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
            + " "
            + LabelLufs;
    }

    /// <summary>適用トースト用。1行目 Normalize、2行目にターゲット（例: −18.0 LKFS）。</summary>
    public static string FormatNormalizeToast(NormalizeMode mode, double targetDb)
    {
        var detail = mode switch
        {
            NormalizeMode.Rms => FormatNormalizeTargetRms(targetDb),
            NormalizeMode.Loudness => FormatNormalizeTargetLufs(targetDb),
            _ => FormatLevelDb(targetDb),
        };
        return "Normalize\n" + detail;
    }

    public static string FormatLevelDb(double levelDb)
    {
        var value = Math.Round(levelDb, 1, MidpointRounding.AwayFromZero);
        return value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
            + " "
            + LabelDb;
    }
    public static string LabelVolume => Get("音量", "Volume");
    public static string LabelPitch => Get("ピッチ", "Pitch");
    public static string LabelSemitone => Get("半音", "st");
    public static string ErrorPitchShiftFailed => Get(
        "ピッチシフトに失敗しました。",
        "Pitch shift failed.");
    public static string LabelInsertSilence => Get("無音を挿入", "Insert silence");
    public static string LabelSilenceSelection => Get("選択範囲を無音化", "Mute selection");
    public static string LabelSilenceSeconds => Get("秒数", "Seconds");
    public static string LabelInsertSilenceEdgeFade => Get("前後に既定のフェード(_F)", "Default _fade on both sides");
    public static string LabelSecondsUnit => Get("秒", "s");
    public static string LabelTimeStretch => Get("タイムストレッチ", "Time stretch");
    public static string LabelTimeStretchSource => Get("元の時間", "Original");
    public static string LabelTimeStretchDest => Get("時間", "Time");
    public static string LabelTimeStretchPercent => Get("割合", "Ratio");
    public static string LabelPercent => "％";
    public static string ErrorTimeStretchFailed => Get(
        "タイムストレッチに失敗しました。",
        "Time stretch failed.");
    public static string OverlayTimeStretch => Get("タイムストレッチ", "Time stretch");

    public static string FormatTimeStretchExtra(int sampleRate, int sourceFrames, int destFrames)
    {
        var percent = TimeStretchPercentOf(sourceFrames, destFrames)
            .ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        return FormatStatusTime(sourceFrames, sampleRate, asSamples: false)
            + "→"
            + FormatStatusTime(destFrames, sampleRate, asSamples: false)
            + "  "
            + percent
            + "%";
    }

    /// <summary>タイムストレッチ割合の表示。Audio.TimeStretch.PercentOf と同じ計算。</summary>
    private static double TimeStretchPercentOf(int sourceFrames, int destFrames)
    {
        sourceFrames = Math.Max(0, sourceFrames);
        destFrames = Math.Max(0, destFrames);
        if (sourceFrames == 0)
        {
            return 100;
        }

        return Math.Clamp(
            Math.Round(destFrames * 100d / sourceFrames, 1, MidpointRounding.AwayFromZero),
            10,
            1000);
    }

    public static string FormatSignedDb(double gainDb)
    {
        var value = Math.Clamp(Math.Round(gainDb, 1, MidpointRounding.AwayFromZero), -60, 60);
        return value.ToString("+0.0;-0.0;0.0", System.Globalization.CultureInfo.InvariantCulture)
            + " "
            + LabelDb;
    }

    public static string FormatSignedSemitones(int semitones)
    {
        var value = Math.Clamp(semitones, -24, 24);
        return value.ToString("+0;-0;0", System.Globalization.CultureInfo.InvariantCulture)
            + " "
            + LabelSemitone;
    }

    public static string FormatPitchShiftExtra(int semitones, bool timeStretch)
    {
        var pitch = FormatSignedSemitones(semitones);
        return timeStretch
            ? pitch
            : pitch + Get("（ストレッチなし）", " (no stretch)");
    }

    public static string FormatPitchCurveExtra(Audio.PitchCurve curve, float documentGainScale, bool timeStretch = true)
    {
        string text;
        if (curve.IsConstant(out var semi))
        {
            text = FormatSignedSemitones((int)Math.Round(semi));
        }
        else
        {
            text = Get($"カーブ {curve.Points.Count} 点", $"curve {curve.Points.Count} pts");
        }

        if (!timeStretch)
        {
            text += Get("（ストレッチなし）", " (no stretch)");
        }

        return documentGainScale < 0.9999f
            ? text + Get("（全体音量調整）", " (level reduced)")
            : text;
    }

    public static string LabelPitchCurveBrush => Get("ブラシ(_B)", "_Brush");

    public static string LabelPitchCurvePoints => Get("ポイント(_I)", "Po_ints");

    /// <summary>波形クリックでシークするための非編集モード。Alt+F。</summary>
    public static string LabelPitchCurveSeekBar => Get("シークバー(_F)", "Seek Bar (_F)");

    public static string LabelPitchCurveAddPoint => Get("ポイントを追加 (Alt+A)", "Add Point (Alt+A)");

    public static string LabelPitchCurveShape => Get("カーブ形状", "Curve Shape");

    /// <summary>ピッチカーブエディタの数値欄ラベル。Alt+N でフォーカス。</summary>
    public static string LabelPitchCurvePitchValue => Get("ピッチ(_N)", "Pitch (_N)");

    public static string LabelPitchCurveSnapToScale => Get(
        "音階にスナップする(_S)",
        "Snap to _scale");

    /// <summary>メニュー「この位置(_H)」と被らないよう D（Don't）。</summary>
    public static string LabelPitchCurveNoTimeStretch => Get(
        "タイムストレッチをしない(_D)",
        "_Don't time stretch");

    public static string LabelPitchCurveLightweightMode => Get(
        "軽量演算モード(_L)（視聴時のみ有効）",
        "_Lightweight mode (preview only)");

    public static string TipPitchCurveLightweightMode => Get(
        "プレビューを速くします（音質は下がります）。OK で適用するときは通常の演算を使います。",
        "Faster preview (lower quality). OK always uses full-quality processing.");

    public static string LabelPitchCurveReset => Get("リセット", "Reset");

    public static string LabelPitchCurvePlayBypass => Get(
        "ピッチカーブを無視して再生",
        "Play Ignoring Pitch Curve");

    /// <summary>ピッチカーブ OK 時のクリップ確認。{0} は下げる dB（V モードと同形式）。</summary>
    public static string ConfirmPitchCurveClip(string lowerDb) => Format(
        "処理後の音量が 0 dBFS を超えます。このままでは歪む可能性があります。\n\nYes: 波形全体を {0} dB 下げてから適用する\nNo: 音量を変えずに適用する（クリップする）\nCancel: 適用をやめて編集に戻る",
        "Applying this pitch curve would go above 0 dBFS and may distort.\n\nYes: lower the whole waveform by {0} dB before applying\nNo: apply without changing level (will clip)\nCancel: cancel apply and keep editing",
        lowerDb);

    /// <summary>未確定のまま Esc／キャンセルで抜けるときの確認（音量カーブと同文言パターン）。</summary>
    public static string ConfirmPitchCurveDiscard => Get(
        "ピッチカーブの編集はまだ確定されていません。破棄して終了しますか？",
        "Pitch curve edits are not applied yet. Discard them and exit?");

    public static string ErrorPitchCurveModeActive => Get(
        "ピッチカーブ調整中です。終了してからほかのモードへ切り替えてください。",
        "Pitch curve editing is active. Exit it before switching to another mode.");

    public static string ErrorPitchCurveModeBlocksTile => Get(
        "ピッチカーブ調整中はタイル表示に切り替えられません。",
        "Cannot switch to tile view while pitch curve editing is active.");

    public static string DialogPitchConstantTitle => Get("ピッチシフト（一括）", "Pitch Shift (Batch)");

    // --- 音量カーブ。ブラシ／ポイント／シークバー／追加／形状／リセットのラベルはピッチカーブ側を共有。
    /// <summary>音量カーブエディタの数値欄ラベル。Alt+N でフォーカス。</summary>
    public static string LabelVolumeCurveGainValue => Get("音量(_N)", "Volume (_N)");

    /// <summary>音量カーブバーの OK。O にアンダーバー（Alt+O）。</summary>
    public static string ButtonVolumeCurveOk => ButtonOkMnemonic;

    /// <summary>未確定のまま Esc／キャンセルで抜けるときの確認。</summary>
    public static string ConfirmVolumeCurveDiscard => Get(
        "音量カーブの編集はまだ確定されていません。破棄して終了しますか？",
        "Volume curve edits are not applied yet. Discard them and exit?");

    public static string ErrorVolumeCurveFailed => Get(
        "音量処理に失敗しました。",
        "Volume processing failed.");

    public static string FormatSignedGainDb(float gainDb)
    {
        if (float.IsNegativeInfinity(gainDb) || gainDb <= Audio.VolumeCurve.FiniteSilenceDb)
        {
            return "-∞ " + LabelDb;
        }

        var value = Math.Clamp(gainDb, Audio.VolumeCurve.FiniteSilenceDb, Audio.VolumeCurve.MaxGainDb);
        return value.ToString("+0.0;-0.0;0.0", System.Globalization.CultureInfo.InvariantCulture)
            + " "
            + LabelDb;
    }

    public static string FormatVolumeCurveExtra(Audio.VolumeCurve curve) =>
        curve.IsConstant(out var gainDb)
            ? FormatSignedGainDb(gainDb)
            : Get($"カーブ {curve.Points.Count} 点", $"curve {curve.Points.Count} pts");

    public static string MenuOpen => Get("開く", "Open");
    public static string MenuSaveAs => Get("名前を付けて保存", "Save As");

    public static string DialogUpdateAvailableTitle => Get(
        "アップデートのお知らせ",
        "Update available");

    public static string DialogUpdateAvailableBody(
        string localVersion,
        string remoteVersion,
        bool isPrerelease) => Format(
        "新しいバージョンがあります。{0}{0}"
        + "現在: {1}{0}"
        + "最新: {2}{3}{0}{0}"
        + "GitHub のリリースページを開きますか？{0}"
        + "（自動ダウンロードは行いません）",
        "A newer version is available.{0}{0}"
        + "Current: {1}{0}"
        + "Latest: {2}{3}{0}{0}"
        + "Open the GitHub release page?{0}"
        + "(This app does not download updates automatically.)",
        Environment.NewLine,
        localVersion,
        remoteVersion,
        isPrerelease
            ? Get("（プレリリース）", " (pre-release)")
            : string.Empty);

    public static string DialogOpenGithubFailed => Get(
        "GitHub を開けませんでした。",
        "Unable to open GitHub.");

    public static string ConfirmSpeakerSettingsSave(string name) => Format(
        "{0} の設定を保存しますか？",
        "Save settings for {0}?",
        name);

    public static string ConfirmSaveFor(string name) => Format(
        "{0} に未保存の変更があります。保存しますか？",
        "{0} has unsaved changes. Save them?",
        name);
    public static string ConfirmSaveBatchHint(int remaining) => Format(
        "未保存のタブが {0} 件あります。まとめて閉じることもできます。",
        "{0} tab(s) have unsaved changes. You can close them all at once.",
        remaining);

    public static string ConfirmSaveBeforePlayerHint(int remaining) => Format(
        "未保存のタブが {0} 件あります。残りもまとめて保存、または破棄できます。",
        "{0} tab(s) have unsaved changes. You can save or discard the rest at once.",
        remaining);

    public static string LabelWaveformLoading => Get("Now Loading", "Now Loading");
    public static string ErrorOpenFailed => Get("読み込みに失敗しました。", "Failed to open the file.");
    public static string StatusOpeningFiles(int current, int total, string name) => Format(
        "開いています {0} / {1}  {2}",
        "Opening {0} / {1}  {2}",
        current,
        total,
        name);
    public static string ErrorSaveFailed => Get("書き出しに失敗しました。", "Failed to save the file.");
    public static string ErrorRenameFailed => Get("名前の変更に失敗しました。", "Failed to rename the file.");
    public static string ErrorDeleteFailed => Get("ファイルの削除に失敗しました。", "Failed to delete the file.");
    public static string ErrorDuplicateFailed => Get("ファイルの複製に失敗しました。", "Failed to duplicate the file.");
    public static string ErrorMergeFailed => Get(
        "ミックスダウンに失敗しました。",
        "Failed to mix down the tabs.");
    /// <summary>ミックスダウンは 2 本以上が必要（1 本だけではやらない）。</summary>
    public static string ErrorMergeNeedMultiple => Get(
        "ミックスダウンには2つ以上のファイルが必要です。",
        "Mixdown needs two or more files.");
    /// <summary>ミックスダウン対象に MP3 が 1 本でもあるとき。</summary>
    public static string ErrorMergeContainsMp3 => Get(
        "MP3 が含まれているため、ミックスダウンを中止しました。",
        "Mixdown was cancelled because the selection includes MP3.");
    /// <summary>ミックスダウンは Wave / AIFF のみ（M4A・動画・PDF など）。</summary>
    public static string ErrorMergeWaveAiffOnly => Get(
        "ミックスダウンは Wave / AIFF のみ対応です。",
        "Mixdown is only available for Wave / AIFF.");
    public static string ErrorMergeNeedPcm => Get(
        "ミックスダウン用の波形を読み込めませんでした。",
        "Could not load the waveforms needed for mixdown.");
    public static string ErrorMergeFormatMismatch(string firstFile, string mismatches) => Format(
        "フォーマットが違うファイルがあるため、ミックスダウンを中止しました。サンプルレート、チャンネル数、ビット深度は変換しません。\n先頭: {0}\n一致しないファイル:\n{1}",
        "Mixdown was cancelled because some files do not match the first file. Sample rate, channel count, and bit depth were not converted.\nFirst file: {0}\nFiles that do not match:\n{1}",
        firstFile,
        mismatches);
    public static string MergeFormatFile(string name, int sampleRate, int channels, int bits) => Format(
        "{0}（{1} Hz, {2} ch, {3} bit）",
        "{0} ({1} Hz, {2} ch, {3} bit)",
        name,
        sampleRate,
        channels,
        bits);
    public static string ConfirmPenClip(string lowerDb) => Format(
        "描いた音量が 0 dBFS を超えています。このままでは歪む可能性があります。\n\nOK: 描いた範囲全体を {0} dB 下げて 0 dBFS 以内に収める\nCancel: この一筆を取り消して描き直す",
        "The stroke goes above 0 dBFS and may distort.\n\nOK: lower the whole stroke by {0} dB to stay within 0 dBFS\nCancel: discard this stroke and draw it again",
        lowerDb);

    public static string ConfirmVolumeCurveClip(string lowerDb) => Format(
        "適用後の音量が 0 dBFS を超えます。このままでは歪む可能性があります。\n\nOK: カーブ全体を {0} dB 下げて 0 dBFS 以内に収める\nCancel: 適用をやめて編集に戻る",
        "Applying this curve would go above 0 dBFS and may distort.\n\nOK: lower the whole curve by {0} dB to stay within 0 dBFS\nCancel: cancel apply and keep editing",
        lowerDb);

    public static string WarnMergeClip(string overDb) => Format(
        "加算結果が 0 dBFS を {0} dB 超えています。このまま 16bit / 24bit で書くと、超えた分は切り詰められます。\n\nOK: ミックス全体を {0} dB 下げてミックスダウンする\nCancel: ミックスダウンを中止する",
        "The summed mix is {0} dB over 0 dBFS. Writing 16-bit or 24-bit would truncate the excess.\n\nOK: lower the entire mix by {0} dB and mix down\nCancel: cancel the mixdown",
        overDb);

    /// <summary>ミックスダウン時、選択に有効な VST インサートがある注意（OK＝続行／Cancel＝中止）。</summary>
    public static string WarnMergeActiveVstInserts(string list) => Format(
        "選択中に有効な VST インサートがあります。ミックスダウンでは各タブのインサートは通りません。波形へ載せるには先にバウンスしてください。\n\n対象:\n{0}\n\nOK: このままミックスダウンする\nCancel: ミックスダウンを中止する",
        "Some selected tabs have active VST inserts. Mixdown does not apply per-tab inserts. Bounce first to render them into the waveform.\n\nAffected:\n{0}\n\nOK: continue the mixdown\nCancel: cancel the mixdown",
        list);

    /// <summary>ミックスダウンの保存ダイアログのタイトル。</summary>
    public static string TitleMergeTabs => Get("ミックスダウン", "Mixdown");
    public static string ErrorFileNameEmpty => Get("ファイル名を入力してください。", "Enter a file name.");
    public static string ErrorFileNameInvalid => Get("使えないファイル名です。", "That file name is not allowed.");
    public static string ErrorFileNameExists => Get("同じ名前のファイルがあります。", "A file with that name already exists.");
    public static string ErrorFileNameOpen => Get("そのファイルは別のタブで開いています。", "That file is already open in another tab.");
    public static string ConfirmDeleteFile(string name) => Format(
        "{0} をディスクから削除しますか？この操作は元に戻せません。",
        "Delete {0} from disk? This cannot be undone.",
        name);
    public static string ConfirmDeleteUntitled(string name) => Format(
        "{0} を削除しますか？タブを閉じ、未保存の変更は破棄されます。",
        "Delete {0}? The tab will close and unsaved changes will be discarded.",
        name);
    public static string ConfirmDuplicateFile(string name) => Format(
        "{0} を複製しますか？",
        "Duplicate {0}?",
        name);
    public static string ConfirmDuplicateFileAs(string name, string copyName) => Format(
        "{0} を複製しますか？{2}{1} として隣のタブで開きます。",
        "Duplicate {0}?{2}It will open in the next tab as {1}.",
        name,
        copyName,
        Environment.NewLine);
    public static string ConfirmDuplicateSelectedFiles(int count) => Format(
        "選択した {0} 個のファイルを複製しますか？それぞれ元のタブの隣で開きます。",
        "Duplicate the {0} selected files? Each copy opens next to its own tab.",
        count);
    public static string ConfirmDeleteSelectedFiles(int count) => Format(
        "選択した {0} 個のファイルをディスクから削除しますか？この操作は元に戻せません。{1}（未保存のファイルはタブを閉じ、変更を破棄します）",
        "Delete the {0} selected files from disk? This cannot be undone.{1}(Unsaved files just close and discard their changes.)",
        count,
        Environment.NewLine);
    public static string ErrorAiffExport => Get(
        "AIFF の書き出しには対応していません。Wave または MP3 を選んでください。",
        "AIFF export is not supported. Choose Wave or MP3.");
    public static string ErrorNoDocument => Get("ファイルが開かれていません。", "No file is open.");
    public static string ErrorNoSelection => Get("選択範囲がありません。", "Nothing is selected.");
    public static string ErrorNoRegions => Get("リージョンがありません。", "There are no regions.");
    public static string ErrorClipboardEmpty => Get("クリップボードが空です。", "The clipboard is empty.");
    public static string ErrorClipboardBusy => Get(
        "クリップボードを開けませんでした。別のプログラムが使用中の可能性があります。",
        "Could not open the clipboard. Another program may be using it.");

    public static string ErrorEmptyAfterDelete => Get(
        "ファイル全体は削除できません。",
        "The entire file cannot be deleted.");
    public static string ErrorNoSilenceToDelete => Get(
        "削除できる無音がありません。",
        "There is no silence to delete.");
    public static string ErrorMp3NoRegionLoop => Get(
        "MP3 にはリージョンとサンプルループを付けられません。マーカーは置けますが、MP3 保存では書き出しません。",
        "MP3 cannot take regions or a sample loop. Markers are allowed, but they are not written when you save as MP3.");
    public static string LabelLoudness => Get("Loudness", "Loudness");
    public static string LabelLoudnessShortTerm => Get("Short Term", "Short Term");
    public static string LabelLoudnessIntegrated => Get("Integrated", "Integrated");
    public static string LabelLoudnessMomentary => Get("Momentary", "Momentary");
    public static string LabelMaxLufs => Get("LKFS Max", "LKFS Max");
    public static string LabelLufs => Get("LKFS", "LKFS");
    public static string LabelLra => Get("Loudness Range", "Loudness Range");
    public static string LabelLu => Get("LU", "LU");
    public static string LabelTruePeak => Get("True Peak", "True Peak");
    public static string LabelDb => Get("dB", "dB");
    public static string LabelSilentSkipFloorNote => Get("（谷の平均）", "(avg. floor)");
    public static string LabelLoudnessTarget => Get("ラウドネスターゲット", "Loudness Target");
    /// <summary>F3 ノーマライズ。オン＝Vol. 付き全レーンミックスの Peak／RMS／LKFS から共通ゲイン。</summary>
    public static string LabelPreserveLaneBalance => Get("バランスを保つ(_B)", "Preserve _balance");
    public static string ErrorLoudnessTargetRange => Get(
        "ラウドネスターゲットは -70 から 0 の LKFS で入力してください。",
        "Enter a loudness target between -70 and 0 LKFS.");
    public static string ConfirmMatchLoudnessTarget(int count, bool saveAfter = false)
    {
        if (saveAfter)
        {
            return Format(
                "選択した {0} 個の Wave / AIFF を、次のラウドネスターゲットに揃えて保存しますか？{1}この編集は元に戻せません。",
                "Match the {0} selected Wave / AIFF file(s) to the loudness target below and save?{1}This edit cannot be undone.",
                count,
                Environment.NewLine);
        }

        return Format(
            "選択した {0} 個の Wave / AIFF を、次のラウドネスターゲットに揃えますか？",
            "Match the {0} selected Wave / AIFF file(s) to the loudness target below?",
            count);
    }
    public static string ErrorNoWaveAiffForLoudnessMatch => Get(
        "ラウドネス揃えは Wave / AIFF のみ対応です。",
        "Loudness matching is only available for Wave / AIFF.");
    public static string ErrorNoAudioForMp3Export => Get(
        "MP3 に変換できる音声ファイルがありません。",
        "No audio files are available to convert to MP3.");
    public static string ConfirmConvertDestination(bool mp3) => Format(
        "{0} として保存します。\n\n書き出し先を選んでください。\n\n同じ場所＝各ファイルの隣に書きます。\nフォルダを選ぶ＝まとめて指定できます。",
        "Save as {0}.\n\nChoose where to write the files.\n\nSame location = next to each source file.\nChoose folder = write all into one folder.",
        mp3 ? "MP3" : "Wave");
    public static string ButtonConvertBesideSource => Get("同じ場所(_S)", "_Same location");
    public static string ButtonConvertChooseFolder => Get("フォルダを選ぶ(_F)", "Choose _folder");
    public static string ConvertFolderTitle(bool mp3) => Format(
        "{0} の書き出し先フォルダ",
        "Save {0} destination folder",
        mp3 ? "MP3" : "Wave");
    public static string ErrorAllSelectedAlreadyWave => Get(
        "選択中のファイルはすべて Wave です。Wave を Wave としては書き出しません。",
        "All selected files are already Wave. Wave files are not saved as Wave again.");
    public static string ErrorNoAudioForWaveConvert => Get(
        "Wave に変換できる音声ファイルがありません。",
        "No audio files can be converted to Wave.");
    public static string ErrorAllSelectedAlreadyMp3 => Get(
        "選択中のファイルはすべて MP3 です。MP3 を MP3 としては書き出しません。",
        "All selected files are already MP3. MP3 files are not saved as MP3 again.");
    public static string ConfirmFormatSaveSkipsIneligible(int skipped, int eligible, bool mp3) => Format(
        "{1} を {1} としては書き出しません。すでに {1} のものなど {0} 件を除き、残りの {2} 件を {1} として保存します。",
        "{1} files are not saved as {1} again. {0} file(s) are left out, including files already in {1}. The remaining {2} file(s) will be saved as {1}.",
        skipped,
        mp3 ? "MP3" : "Wave",
        eligible);
    public static string OverlaySampleRateConvert => Get("サンプリングレート変換", "Sample rate conversion");
    public static string OverlayPitchShift => Get("ピッチシフト", "Pitch shift");
    public static string OverlayVstScan => Get("VST プラグインをスキャンしています", "Scanning VST plug-ins");
    public static string OverlayVstScanProgress(int current, int total) =>
        Get($"VST プラグインをスキャンしています（{current}/{total}）", $"Scanning VST plug-ins ({current}/{total})");
    public static string OverlayPasteHistory => Get("編集履歴を貼り付けています", "Pasting edit history");
    public static string OverlayApplySelected => Get("選択したファイルへ適用しています", "Applying to the selected files");
    public static string OverlayMerge => Get("ミックスダウンしています", "Mixing down");
    public static string OverlayOpening => Get("読み込んでいます（Esc で中断）", "Opening (Esc to stop)");
    public static string OverlayExportWave => Get("Wave を書き出しています", "Exporting Wave");
    public static string OverlayExportMp3 => Get("MP3 を書き出しています", "Exporting MP3");
    public static string OverlaySave => Get("保存しています", "Saving");
    public static string OverlayLibraryCatalog => Get(
        "ライブラリ索引を更新しています（Esc で中断）",
        "Updating library cache (Esc to stop)");
    public static string OverlayVideoProxy => Get(
        "動画プロキシを生成しています（Esc で中断）",
        "Creating video proxy (Esc to stop)");
    public static string OverlayVideoProxyBatch(int current, int total) => Format(
        "動画プロキシを生成しています {0} / {1}（Esc で中断）",
        "Creating video proxy {0} / {1} (Esc to stop)",
        current,
        total);
    public static string InfoVideoProxyAlreadyReady => Get(
        "再生成の必要はありません。現行のプロキシがあります。",
        "Regeneration is not needed. A current proxy already exists.");
    public static string ErrorVideoProxyFailed => Get(
        "動画プロキシを生成できませんでした。",
        "Could not create the video proxy.");
    public static string ErrorVideoProxyFailedDetail(string detail)
    {
        var text = (detail ?? string.Empty).Trim();
        return string.IsNullOrEmpty(text)
            ? ErrorVideoProxyFailed
            : Format(
                "動画プロキシを生成できませんでした。\n{0}",
                "Could not create the video proxy.\n{0}",
                text);
    }
    public static string CopyVideoProxyFolderTitle => Get(
        "プロキシの保存先フォルダ",
        "Save proxy to folder");
    public static string FilterSaveVideoProxy => Get("AVI|*.avi|All|*.*", "AVI|*.avi|All|*.*");
    public static string InfoVideoProxyCopied(int count) => count <= 1
        ? Get("プロキシを保存しました。", "Saved the video proxy.")
        : Format("プロキシを {0} 件保存しました。", "Saved {0} video proxies.", count);
    public static string ErrorVideoProxyCopyFailed => Get(
        "プロキシを保存できませんでした。",
        "Could not save the video proxy.");
    public static string ErrorVideoProxyCopyFailedDetail(string detail)
    {
        var text = (detail ?? string.Empty).Trim();
        return string.IsNullOrEmpty(text)
            ? ErrorVideoProxyCopyFailed
            : Format(
                "プロキシを保存できませんでした。\n{0}",
                "Could not save the video proxy.\n{0}",
                text);
    }
    public static string OverlayExportCount(int finished, int total) => Format(
        "{0} / {1}",
        "{0} / {1}",
        finished,
        total);

    public static string FilterOpenAudio => Get(
        "Audio|*.wav;*.wave;*.aif;*.aiff;*.mp3|Wave|*.wav;*.wave|AIFF|*.aif;*.aiff|MP3|*.mp3|All|*.*",
        "Audio|*.wav;*.wave;*.aif;*.aiff;*.mp3|Wave|*.wav;*.wave|AIFF|*.aif;*.aiff|MP3|*.mp3|All|*.*");

    public static string FilterOpenPlayer => Get(
        "Player|*.wav;*.wave;*.aif;*.aiff;*.mp3;*.m4a;*.mp4;*.mov;*.avi;*.mkv;*.webm;*.mpg;*.mpeg;*.pdf|Audio|*.wav;*.wave;*.aif;*.aiff;*.mp3;*.m4a|Video|*.mp4;*.mov;*.avi;*.mkv;*.webm;*.mpg;*.mpeg|PDF|*.pdf|All|*.*",
        "Player|*.wav;*.wave;*.aif;*.aiff;*.mp3;*.m4a;*.mp4;*.mov;*.avi;*.mkv;*.webm;*.mpg;*.mpeg;*.pdf|Audio|*.wav;*.wave;*.aif;*.aiff;*.mp3;*.m4a|Video|*.mp4;*.mov;*.avi;*.mkv;*.webm;*.mpg;*.mpeg|PDF|*.pdf|All|*.*");

    public static string FilterSaveAudio => Get(
        "Wave|*.wav|MP3|*.mp3",
        "Wave|*.wav|MP3|*.mp3");

    public static string TooltipRecord => Get("録音 (Ctrl+R)", "Record (Ctrl+R)");
    public static string TooltipPlay => Get("再生 / 停止 (Space)", "Play / stop (Space)");
    public static string TooltipGoToStart => Get("先頭へ (Ctrl+Home)", "Go to start (Ctrl+Home)");
    public static string TooltipGoToEnd => Get("末尾へ (Ctrl+End)", "Go to end (Ctrl+End)");
    public static string TooltipPreviousMarker => Get("前の地点へ (Ctrl+Left)", "Previous point (Ctrl+Left)");
    public static string TooltipNextMarker => Get("次の地点へ (Ctrl+Right)", "Next point (Ctrl+Right)");
    public static string TooltipJumpToTime => Get("時間へ移動 (G)", "Jump to time (G)");
    public static string TooltipUndo => Get("元に戻す (Ctrl+Z)", "Undo (Ctrl+Z)");
    public static string TooltipRedo => Get("やり直す (Ctrl+Y)", "Redo (Ctrl+Y)");
    public static string TooltipCut => Get("切り取り (Ctrl+X)", "Cut (Ctrl+X)");
    public static string TooltipCopy => Get("コピー (Ctrl+C)", "Copy (Ctrl+C)");
    public static string TooltipPaste => Get("貼り付け (Ctrl+V)", "Paste (Ctrl+V)");
    public static string TooltipSilenceSelection => Get("選択範囲を無音化 (Shift+Delete)", "Mute selection (Shift+Delete)");
    public static string TooltipInsertSilence => Get("無音を挿入 (Ctrl+Ins)", "Insert silence (Ctrl+Ins)");
    public static string TooltipDetectSilence => Get("無音・ヒット検出 (Ctrl+D)", "Silence & hit detection (Ctrl+D)");
    public static string TooltipSelectAll => Get("すべて選択 (Ctrl+A)", "Select all (Ctrl+A)");
    public static string TooltipSelectSameColor => Get(
        "同じ色のファイルをすべて選択 (Shift+C)",
        "Select all same color (Shift+C)");
    public static string TooltipClearSelection => Get("選択を解除 (Esc)", "Clear selection (Esc)");
    public static string TooltipCrossfadeEdit => Get("フェード調整ツール (Shift+X)", "Fade adjust tool (Shift+X)");
    public static string TooltipNormalizePerRegion => Get("リージョン毎にノーマライズ", "Normalize per region");
    public static string TooltipSampleRate => Get("サンプルレート (S)", "Sample rate (S)");
    public static string TooltipBitDepth => Get("ビット深度 (B)", "Bit depth (B)");
    public static string TooltipChannels => Get("チャンネル (C)", "Channels (C)");
    public static string TooltipClearLoop => Get("ループを解除", "Clear loop");
    public static string TooltipDeleteMarkers => Get("マーカーを削除 (Ctrl+Delete)", "Delete markers (Ctrl+Delete)");
    public static string TooltipTimeZoomIn => Get("時間拡大 (↑)", "Zoom in time (↑)");
    public static string TooltipTimeZoomOut => Get("時間縮小 (↓)", "Zoom out time (↓)");
    public static string TooltipAmpZoomIn => Get("振幅拡大 (Shift+↑)", "Zoom in amplitude (Shift+↑)");
    public static string TooltipAmpZoomOut => Get("振幅縮小 (Shift+↓)", "Zoom out amplitude (Shift+↓)");
    public static string TooltipFadeIn => Get("フェードイン (I)", "Fade in (I)");
    public static string TooltipFadeOut => Get("フェードアウト (O)", "Fade out (O)");
    public static string TooltipNormalize => Get("ノーマライズ (N) — Peak / RMS / LKFS", "Normalize (N) — Peak / RMS / LKFS");
    public static string TooltipDelete => Get("部分削除 (Delete)", "Ripple delete (Delete)");
    public static string TooltipTrim => Get("トリム — 選択範囲外を削除 (Ctrl+T)", "Trim — delete outside selection (Ctrl+T)");
    public static string TooltipSave => Get("保存 (Ctrl+S)  複数選択時は選択ファイル全部", "Save (Ctrl+S)  all selected files when several tabs are selected");
    public static string TooltipSaveMp3 => Get("MP3 として保存 (Ctrl+Shift+M)", "Save as MP3 (Ctrl+Shift+M)");
    public static string TooltipExportWave => Get("Wave として保存 (Ctrl+Shift+N)", "Save as Wave (Ctrl+Shift+N)");
    public static string TooltipExportByMarkers => Get("マーカーでセパレート書き出し", "Export split by markers");
    public static string TooltipExportByRegions => Get("リージョンでセパレート書き出し", "Export split by regions");
    public static string TooltipCopyFilePath => Get("フルパスをコピー", "Copy full path");
    public static string TooltipCopyFileName => LabelToolbarCopyFileName;
    public static string TooltipCopyGoogleDriveLink => Get(
        "Google Drive のリンクをコピー（ファイル名＋URL）",
        "Copy Google Drive link (file name + URL)");
    public static string TooltipCopyGoogleDriveLinkPath => Get(
        "Google Drive のリンクをフルパスでコピー（フルパス＋URL）",
        "Copy Google Drive link with full path (full path + URL)");
    public static string TooltipMergeTabs => LabelToolbarMergeTabs;
    public static string TooltipExportByChannels => LabelToolbarExportByChannels;
    public static string TooltipDeleteAllMarkers => LabelToolbarDeleteAllMarkers;
    public static string TooltipDeleteRegions => LabelToolbarDeleteRegions;
    public static string TooltipDeleteAllRegions => LabelToolbarDeleteAllRegions;
    public static string TooltipPreviousTrack => LabelToolbarPreviousTrack;
    public static string TooltipNextTrack => LabelToolbarNextTrack;
    public static string TooltipCopyAllTabTimes => LabelToolbarCopyAllTabTimes;
    public static string TooltipCloseTab => Get("タブを閉じる (Ctrl+W)", "Close tab (Ctrl+W)");
    public static string TooltipSelectToStart => Get("先頭まで選択 (Ctrl+Shift+Home)", "Select to start (Ctrl+Shift+Home)");
    public static string TooltipSelectToEnd => Get("末尾まで選択 (Ctrl+Shift+End)", "Select to end (Ctrl+Shift+End)");
    public static string TooltipCopySelectionTime => Get("選択範囲の時間をコピー", "Copy selection time");
    public static string TooltipSeekViewLeft => Get("画面左端へ", "Go to view left");
    public static string TooltipSeekViewRight => Get("画面右端へ", "Go to view right");
    public static string TooltipLoopPlay => Get("ループ再生 (L)", "Loop play (L)");
    public static string TooltipRestart => Get("やり直し再生 (Alt+Enter)", "Restart playback (Alt+Enter)");
    public static string TooltipPreroll => Get("3秒前から再生 (Ctrl+Space)", "Play from 3s before (Ctrl+Space)");
    public static string TooltipMarkerClick => Get("マーカークリック (Q)", "Marker click (Q)");
    public static string TooltipSilentSkip => TipOptionSilentSkip;
    public static string TooltipAutoLoop => TipLibraryAutoLoop;
    public static string TooltipHeaderStructure => TipOptionLibraryHeaderStructure;
    public static string TooltipAlwaysOnTop => TipOptionAlwaysOnTop;
    public static string TooltipCenterLock => TipOptionCenterLock;
    public static string TooltipForceVideoProxy => Get(
        "プロキシを生成 (Ctrl+Shift+P)",
        "Encode proxy (Ctrl+Shift+P)");
    public static string TooltipCopyVideoProxy => LabelToolbarCopyVideoProxy;
    public static string TooltipWaveformMaximize => LabelLayoutPresetF11;
    public static string TooltipMinimalChrome => LabelLayoutPresetF9;
    public static string TooltipSettings => Get("設定 (Ctrl+Shift+O)", "Settings (Ctrl+Shift+O)");
    public static string TooltipManualHelp => Get("マニュアル", "Manual");
    public static string TooltipFadeAround => Get(
        "シークバー前後をフェード (X)  見えている前だけアウト／後ろだけイン",
        "Fade around seek bar (X)  fade out visible before / fade in visible after");
    public static string TooltipVolume => Get("音量 (Ctrl+L / Ctrl+Shift+V)", "Volume (Ctrl+L / Ctrl+Shift+V)");
    public static string TooltipPitch => Get("ピッチ (P)", "Pitch (P)");
    public static string TooltipTimeStretch => Get("タイムストレッチ (T)", "Time stretch (T)");
    public static string TooltipReverse => Get("リバース (R)", "Reverse (R)");
    public static string TooltipAddMarker => Get("マーカーを追加 (M)", "Add marker (M)");
    public static string TooltipSetLoop => Get("選択をループに (Shift+L)", "Set selection as loop (Shift+L)");
    public static string TooltipSetRegion => Get("選択をリージョンに (Shift+R)", "Set selection as region (Shift+R)");
    public static string TooltipOpen => Get("開く (Ctrl+O)", "Open (Ctrl+O)");
    public static string TooltipNew => Get("新規 (Ctrl+N)", "New (Ctrl+N)");
    public static string TooltipSaveAs => Get("名前を付けて保存 (Ctrl+Shift+S)  複数選択時は保存先フォルダ", "Save As (Ctrl+Shift+S)  pick a folder when several tabs are selected");
    public static string TooltipSpectrogramView => Get("スペクトログラム / 重ね (A)  解除 (Esc / Shift+A)", "Spectrogram / overlay (A)  leave (Esc / Shift+A)");
    public static string TooltipLoudnessView => Get("ラウドネス (Ctrl+L)  解除 (Ctrl+L / Esc)", "Loudness (Ctrl+L)  leave (Ctrl+L / Esc)");
    public static string LabelLoudnessPenToggle => Get("Eキーで切替", "Press E to toggle");
    public static string TooltipLoudnessPen => Get(
        "ペンで描く (E)  離すと音量になる。描いているあいだ元の曲線は残る。取り消しは Ctrl+Z。曲線の右クリックでも切り替え",
        "Draw with the pen (E)  volume changes when you release. The curve stays while you draw. Undo with Ctrl+Z. Also right-click the curve");
    /// <summary>センターロックのトグルトースト。UI 言語に関わらず英語。</summary>
    public static string LabelCenterLock => "Center Lock";
    /// <summary>マーカークリックのトグルトースト。UI 言語に関わらず英語。</summary>
    public static string LabelMarkerClick => "Marker Click";
    public static string TooltipHistory => Get("編集履歴 (U)", "Edit history (U)");
    public static string TooltipLibraryMaximize => LabelLayoutPresetF10;
    public static string TooltipAnalyzerMaximize => LabelLayoutPresetF12;
    public static string TooltipLayerMusic => LabelLayoutPresetF3;
    public static string TooltipColorPanel => Get("色設定 (Ctrl+Shift+C)", "Color settings (Ctrl+Shift+C)");


    public static string LabelWaveformLane(int number) =>
        Get($"Ch{number}", $"Ch{number}");
    public static string StatusInputMonitorFailed => Get(
        "録音を開けません。デバイスと API を確認してください。",
        "Could not open recording. Check the device and API.");

    public static string LabelFadeCurve(int shapeId) => shapeId switch
    {
        0 => Get("Logarithmic (Base 3)", "Logarithmic (Base 3)"),
        1 => Get("Sine (Constant Power Fade In)", "Sine (Constant Power Fade In)"),
        2 => Get("Logarithmic (Base 1.41)", "Logarithmic (Base 1.41)"),
        3 => Get("Inverted S-Curve", "Inverted S-Curve"),
        4 => Get("Linear", "Linear"),
        5 => Get("Constant", "Constant"),
        6 => Get("S-Curve", "S-Curve"),
        7 => Get("Exponential (Base 1.41)", "Exponential (Base 1.41)"),
        8 => Get("Sine (Constant Power Fade Out)", "Sine (Constant Power Fade Out)"),
        9 => Get("Exponential (Base 3)", "Exponential (Base 3)"),
        _ => Get("S-Curve", "S-Curve"),
    };


    public static string LabelFileAssociationPlayerOnly => Get(
        "プレイヤーモードのみ",
        "Player mode only");
    public static string LabelStatusNowPos => "NOW\nPOS";
    public static string LabelStatusSelStart => "SEL\nST";
    public static string LabelStatusSelWidth => "SEL\nWID";
    public static string LabelStatusSelEnd => "SEL\nEND";
    public static string LabelStatusEndPos => "END\nPOS";
    public static string MenuShowTime => Get("時間(_T)", "_Time");
    public static string MenuShowSamples => Get("サンプル数(_S)", "_Samples");
    public static string MenuCopy => Get("コピー(_C)", "_Copy");
    public static string MenuPaste => Get("貼り付け(_P)", "_Paste");
    public static string MenuCopySelectionTime => WaveMenuCopySelectionTime;
    public static string MenuCopySelectionTimeSelected => WaveMenuCopySelectionTimeSelected;
    public static string MenuCopySelectionTimePath => WaveMenuCopySelectionTimePath;
    public static string MenuCopySelectionTimePathSelected => WaveMenuCopySelectionTimePathSelected;

    public static string TabMenuRenameFile => Get("ファイル名を変更(_N)", "Re_name File");
    public static string TabMenuDuplicateFile => WaveMenuDuplicateFile;
    public static string TabMenuDeleteFile => WaveMenuDeleteFile;
    public static string TabMenuCloseThis => Get("このタブを閉じる(_S)", "Close Thi_s Tab");
    public static string TabMenuCloseOthers => Get("このタブ以外を閉じる(_O)", "Close _Other Tabs");
    public static string TabMenuCloseRight => Get("このタブを含め右側を全部閉じる(_R)", "Close This and Tabs to the _Right");
    public static string TabMenuCloseLeft => Get("このタブを含め左側を全部閉じる(_L)", "Close This and Tabs to the _Left");
    public static string TabMenuSelectAll => Get("全部のタブを選択する(_A)", "Select _All Tabs");
    public static string TileSearchLabel => Get("検索", "Find");
    public static string TileSearchSyntaxHint => Get(
        "空白区切り = AND、| = OR（例: bgm loop|se）\nEnter で確定。Alt+Enter でヒット以外を閉じる（未保存は残す。確認なし。フィルターは解除）。 Esc で取消、クリアで解除。",
        "Space = AND, | = OR (e.g. bgm loop|se)\nEnter confirms. Alt+Enter closes tiles that did not match (keeps unsaved; no prompt; clears the filter). Esc cancels, clear the text to remove the filter.");
    public static string TabMenuTileOff => WaveMenuTileOff;
    public static string TabMenuTileHorizontal => WaveMenuTileHorizontal;
    public static string TabMenuTileVertical => WaveMenuTileVertical;
    public static string TabMenuTileGrid => WaveMenuTileGrid;
    public static string TabMenuCopyAllTimes => WaveMenuCopyAllTabTimes;
    public static string TabMenuCopySelectedTimes => WaveMenuCopySelectedTabTimes;
    public static string TabTimeWindowTitle => Get("ファイルの時間", "File times");
    public static string TabTimeColumnFile => Get("ファイル", "File");
    public static string TabTimeColumnTime => Get("時間", "Time");
    public static string TabTimeTotalLabel => Get("合計", "Total");
    public static string LibraryColumnName => Get("ファイル", "File");
    public static string LibraryColumnTitle => Get("タイトル", "Title");
    public static string LibraryColumnArtist => Get("アーティスト", "Artist");
    public static string LibraryColumnAlbumArtist => Get("アルバムアーティスト", "Album artist");
    public static string LibraryColumnAlbum => Get("アルバム", "Album");
    public static string LibraryColumnTrack => Get("トラック", "Track");
    public static string LibraryColumnDisc => Get("ディスク", "Disc");
    public static string LibraryColumnYear => Get("年", "Year");
    public static string LibraryColumnGenre => Get("ジャンル", "Genre");
    public static string LibraryColumnComposer => Get("作曲", "Composer");
    public static string LibraryColumnComment => Get("コメント", "Comment");
    public static string LibraryColumnKind => Get("種類", "Kind");

    /// <summary>ツリー軽量プレビューのフォルダ行 Kind 列。</summary>
    public static string LibraryBrowseKindFolder => Get("フォルダ", "Folder");

    /// <summary>簡易一覧で拡張子のないファイルの種類。</summary>
    public static string LibraryBrowseKindFile => Get("ファイル", "File");
    public static string LibraryColumnDuration => Get("時間", "Time");
    public static string LibraryColumnSampleRate => Get("レート", "Rate");
    public static string LibraryColumnBitDepth => Get("ビット", "Bits");
    public static string LibraryColumnChannels => Get("Ch", "Ch");
    public static string LibraryColumnBitRate => Get("ビットレート", "Bit rate");
    public static string LibraryColumnSize => Get("サイズ", "Size");
    public static string LibraryColumnDate => Get("日付", "Date");
    public static string LibraryColumnFolder => Get("フォルダ", "Folder");
    public static string LibraryColumnParentFolder => Get("親フォルダ", "Parent folder");
    public static string LibraryColumnWaveform => Get("波形表示", "Waveform");
    public static string LibraryColumnJacket => Get("ジャケット", "Jacket");
    public static string LibraryColumnVideoSize => Get("解像度", "Resolution");
    public static string LibraryColumnFrameRate => Get("フレームレート", "Frame rate");
    public static string LibraryColumnVideoCodec => Get("映像コーデック", "Video codec");
    public static string LibraryColumnAudioCodec => Get("音声コーデック", "Audio codec");
    public static string LibraryColumnLoudness => Get("ラウドネス", "Loudness");
    public static string LibraryColumnLabel(LibraryFileColumn column) => column switch
    {
        LibraryFileColumn.Title => LibraryColumnTitle,
        LibraryFileColumn.Artist => LibraryColumnArtist,
        LibraryFileColumn.AlbumArtist => LibraryColumnAlbumArtist,
        LibraryFileColumn.Album => LibraryColumnAlbum,
        LibraryFileColumn.Track => LibraryColumnTrack,
        LibraryFileColumn.Disc => LibraryColumnDisc,
        LibraryFileColumn.Year => LibraryColumnYear,
        LibraryFileColumn.Genre => LibraryColumnGenre,
        LibraryFileColumn.Composer => LibraryColumnComposer,
        LibraryFileColumn.Comment => LibraryColumnComment,
        LibraryFileColumn.Kind => LibraryColumnKind,
        LibraryFileColumn.Duration => LibraryColumnDuration,
        LibraryFileColumn.SampleRate => LibraryColumnSampleRate,
        LibraryFileColumn.BitDepth => LibraryColumnBitDepth,
        LibraryFileColumn.Channels => LibraryColumnChannels,
        LibraryFileColumn.BitRate => LibraryColumnBitRate,
        LibraryFileColumn.Size => LibraryColumnSize,
        LibraryFileColumn.Date => LibraryColumnDate,
        LibraryFileColumn.Folder => LibraryColumnFolder,
        LibraryFileColumn.ParentFolder => LibraryColumnParentFolder,
        LibraryFileColumn.Waveform => LibraryColumnWaveform,
        LibraryFileColumn.Jacket => LibraryColumnJacket,
        LibraryFileColumn.VideoSize => LibraryColumnVideoSize,
        LibraryFileColumn.FrameRate => LibraryColumnFrameRate,
        LibraryFileColumn.VideoCodec => LibraryColumnVideoCodec,
        LibraryFileColumn.AudioCodec => LibraryColumnAudioCodec,
        LibraryFileColumn.Loudness => LibraryColumnLoudness,
        _ => LibraryColumnName,
    };

    /// <summary>設定の列チェック用。見出し <see cref="LibraryColumnLabel"/> とは別（アクセスキー付き）。</summary>
    public static string LibraryColumnCheckLabel(LibraryFileColumn column) => column switch
    {
        LibraryFileColumn.Title => Get("タイトル(_T)", "_Title"),
        LibraryFileColumn.Artist => Get("アーティスト(_A)", "_Artist"),
        LibraryFileColumn.AlbumArtist => Get("アルバムアーティスト(_B)", "Album artist (_B)"),
        LibraryFileColumn.Album => Get("アルバム(_M)", "Albu_m"),
        LibraryFileColumn.Track => Get("トラック(_K)", "Trac_k"),
        LibraryFileColumn.Disc => Get("ディスク(_I)", "D_isc"),
        LibraryFileColumn.Year => Get("年(_Y)", "_Year"),
        LibraryFileColumn.Genre => Get("ジャンル(_G)", "_Genre"),
        LibraryFileColumn.Composer => Get("作曲(_O)", "C_omposer"),
        LibraryFileColumn.Comment => Get("コメント(_C)", "_Comment"),
        LibraryFileColumn.Kind => Get("種類(_D)", "Kin_d"),
        LibraryFileColumn.Duration => Get("時間(_E)", "Tim_e"),
        LibraryFileColumn.SampleRate => Get("レート(_R)", "_Rate"),
        LibraryFileColumn.BitDepth => Get("ビット(_H)", "Bits (_H)"),
        LibraryFileColumn.Channels => Get("Ch (_P)", "Ch (_P)"),
        LibraryFileColumn.BitRate => Get("ビットレート(_Z)", "Bit rate (_Z)"),
        LibraryFileColumn.Size => Get("サイズ(_S)", "_Size"),
        LibraryFileColumn.Date => Get("日付(_Q)", "Date (_Q)"),
        LibraryFileColumn.Folder => Get("フォルダ(_F)", "_Folder"),
        LibraryFileColumn.ParentFolder => Get("親フォルダ(_U)", "Parent folder (_U)"),
        LibraryFileColumn.Waveform => Get("波形表示(_W)", "_Waveform"),
        LibraryFileColumn.Jacket => Get("ジャケット(_J)", "_Jacket"),
        LibraryFileColumn.VideoSize => Get("解像度(_X)", "Resol_ution"),
        LibraryFileColumn.FrameRate => Get("フレームレート(_2)", "Frame rate (_2)"),
        LibraryFileColumn.VideoCodec => Get("映像コーデック(_V)", "_Video codec"),
        LibraryFileColumn.AudioCodec => Get("音声コーデック(_3)", "Audio codec (_3)"),
        LibraryFileColumn.Loudness => Get("ラウドネス(_L)", "_Loudness"),
        _ => Get("ファイル(_N)", "_File"),
    };

    /// <summary>プレイリスト見出し用。長い名前は改行して列幅を抑える。設定チェックは <see cref="LibraryColumnCheckLabel"/>。</summary>
    public static string LibraryColumnHeader(LibraryFileColumn column) => column switch
    {
        LibraryFileColumn.BitRate => Get("ビット\nレート", "Bit\nrate"),
        LibraryFileColumn.FrameRate => Get("フレーム\nレート", "Frame\nrate"),
        LibraryFileColumn.VideoCodec => Get("映像\nコーデック", "Video\ncodec"),
        LibraryFileColumn.AudioCodec => Get("音声\nコーデック", "Audio\ncodec"),
        LibraryFileColumn.AlbumArtist => Get("アルバム\nアーティスト", "Album\nartist"),
        _ => LibraryColumnLabel(column),
    };
    /// <summary>プレイリスト上段のグループラベル。UI 言語に関わらず英語（Auto Next / Random と同じ）。</summary>
    public static string LibraryGroupLabel => "Group";
    public static string LibraryExplorerLabel => Get("ライブラリ", "Library");
    public static string LibraryPlaylistLabel => Get("プレイリスト", "Playlist");

    /// <summary>ツリー簡易表示中のプレイリスト見出し。</summary>
    public static string LibraryPlaylistBrowseLabel => Get(
        "ファイルとフォルダ（表示のみ）",
        "Files and Folders (View Only)");
    public static string LibrarySearchHint => Get("検索", "Find");
    /// <summary>プレイリスト上段チェック。UI 言語に関わらず英語。Alt+Shift+R。</summary>
    public static string LabelLibraryShuffle => "Random";
    /// <summary>プレイリスト上段チェック。UI 言語に関わらず英語。Alt+Shift+P。</summary>
    public static string LabelLibraryAutoPlay => "Auto Play";
    /// <summary>プレイリスト上段のチェック選択モード。UI 言語に関わらず英語。Shift+Space。設定には記憶しない。</summary>
    public static string LabelLibraryCheckSelect => "Check Box";
    /// <summary>プレイリスト上段チェック。UI 言語に関わらず英語。Alt+Shift+N。</summary>
    public static string LabelLibraryAutoPlayNext => "Auto Next";
    /// <summary>ステータスバーの Single Loop。UI 言語に関わらず英語。Alt+Shift+L。</summary>
    public static string LabelLibraryAutoLoop => "Single Loop";
    /// <summary>ヘッダ情報トグルのトースト用。UI 言語に関わらず英語。H。</summary>
    public static string LabelLibraryHeaderStructure => "Header Info";
    /// <summary>Single Loop の動作説明（エディタ＝サンプルループ／プレイヤー＝全長、選択・A-B 優先）。</summary>
    public static string TipLibraryAutoLoop => Get(
        "オン時: エディタではサンプルループがあれば頭（または再生位置）から通し、ループ終端で始点へ無限ループ。プレイヤーではサンプルループを無視し曲末で先頭へ戻す。選択や A-B があるときはそちらを優先。（Alt+Shift+L）",
        "On: in the editor, with a sample loop, play from the head (or playhead) through the intro, then loop S–E forever. In player mode, sample loops are ignored and playback restarts from the start at the end. Selection / A-B take priority. (Alt+Shift+L)");
    public static string TipOptionSilentSkip => Get(
        "Silent Skip（Alt+Shift+S）",
        "Silent Skip (Alt+Shift+S)");
    public static string TipOptionAlwaysOnTop => Get(
        "Always on Top（Alt+Shift+T）",
        "Always on Top (Alt+Shift+T)");
    public static string TipOptionCenterLock => Get(
        "Center Lock（Z）  エディタのみ",
        "Center Lock (Z)  editor only");
    public static string TipOptionMarkerClick => Get(
        "Marker Click（Q）  エディタのみ",
        "Marker Click (Q)  editor only");
    public static string TipOptionLibraryShuffle => Get(
        "Random（Alt+Shift+R）",
        "Random (Alt+Shift+R)");
    public static string TipOptionLibraryAutoPlay => Get(
        "Auto Play（Alt+Shift+P）",
        "Auto Play (Alt+Shift+P)");
    public static string TipOptionLibraryAutoPlayNext => Get(
        "Auto Next（Alt+Shift+N）",
        "Auto Next (Alt+Shift+N)");
    public static string TipOptionLibraryCheckSelect => Get(
        "Check Box（Shift+Space）",
        "Check Box (Shift+Space)");
    public static string TipOptionLibraryHeaderStructure => Get(
        "ヘッダ情報（H）  プレイヤー＝構造＋情報／エディタ＝チャンク＋情報",
        "Header Info (H)  player: structure+info / editor: chunk+info");
    public static string LibraryExplorerDesktop => Get("デスクトップ", "Desktop");
    public static string LibraryExplorerDocuments => Get("ドキュメント", "Documents");
    public static string LibraryExplorerMusic => Get("ミュージック", "Music");
    public static string LibraryExplorerPictures => Get("ピクチャ", "Pictures");
    public static string LibraryExplorerVideos => Get("ビデオ", "Videos");
    public static string LibraryFavoritesLabel => LibraryThisPcLabel;

    public static string LibraryThisPcLabel => Get("このPC", "This PC");

    public static string LibraryThisPcNetwork => Get("ネットワーク", "Network");

    public static string LibraryThisPcNetworkSearching => Get("検索中...", "Searching...");

    public static string LibraryMenuCollapseThisPcPane => Get("このPCを畳む", "Collapse This PC");

    public static string LibraryMenuExpandThisPcPane => Get("このPCを展開", "Expand This PC");

    /// <summary>このPC見出し右端の畳みボタン。</summary>
    public static string LibraryThisPcPaneCollapseButton => Get("閉じる", "Close");

    /// <summary>このPC見出し右端の展開ボタン。</summary>
    public static string LibraryThisPcPaneExpandButton => Get("開く", "Open");
    // 見出し（白いフェード側）と構造診断メッセージは UI 言語。
    public static string LibraryHeaderStructureLabel => Get("ヘッダ構造", "Header Structure");
    public static string LibraryHeaderStructureDetailLabel => Get("情報", "Info");
    public static string WaveStructureFileMissing => Get(
        "ファイルが見つかりません。",
        "File not found.");
    public static string WaveStructureReadFailed(string detail) => Format(
        "読み取りに失敗しました。{0}",
        "Failed to read. {0}",
        detail);
    public static string WaveStructureUnsupported(string kind) => Format(
        "{0} のコンテナ構造は表示しません（WAVE / AIFF のみ）。",
        "Container structure for {0} is not shown (WAVE / AIFF only).",
        kind);
    public static string WaveStructureTooShort => Get(
        "有効なコンテナとしてはファイルが短すぎます。",
        "File is too short for a valid container.");
    public static string WaveStructureBadContainer(string fourCc) => Format(
        "無効なコンテナ ID です: '{0}'",
        "Invalid container id: '{0}'",
        fourCc);
    public static string WaveStructureBadForm(string fourCc) => Format(
        "無効なフォーム種別です: '{0}'",
        "Invalid form type: '{0}'",
        fourCc);
    public static string WaveStructureSizeExceedsFile(long declared, long actual) => Format(
        "宣言サイズ（{0:#,0}）がファイル長（{1:#,0}）を超えています。",
        "Declared size ({0:#,0}) exceeds file length ({1:#,0}).",
        declared,
        actual);
    public static string WaveStructureTrailingBytes(long bytes) => Format(
        "コンテナの後ろに {0:#,0} バイトの余剰があります。",
        "{0:#,0} trailing byte(s) after the container.",
        bytes);
    public static string WaveStructureChunkTruncated(string id, long size, long remaining) => Format(
        "チャンク '{0}' が途切れています（size={1:#,0}, remaining={2:#,0}）。",
        "Chunk '{0}' is truncated (size={1:#,0}, remaining={2:#,0}).",
        id,
        size,
        remaining);
    public static string WaveStructureBadPadding(string id) => Format(
        "チャンク '{0}' のパディング境界が不正です。",
        "Chunk '{0}' has an invalid padding boundary.",
        id);
    public static string WaveStructureListTooSmall => Get(
        "LIST チャンクが小さすぎます。",
        "LIST chunk is too small.");
    public static string WaveStructureListSummary(string listType, int childCount) => Format(
        "LIST 種別: {0}（子 {1}）",
        "LIST type: {0} ({1} child(ren))",
        listType,
        childCount);
    public static string WaveStructureEmptyPayload => Get("（空）", "(empty)");
    public static string WaveStructureFmtTooSmall => Get(
        "fmt チャンクが小さすぎます。",
        "fmt chunk is too small.");
    public static string WaveStructureXmlInvalid => Get(
        "XML として解析できません（生テキストを表示）。",
        "Could not parse as XML (showing raw text).");
    public static string WaveStructureDataTruncated(long total, int shown) =>
        Format(
            "続きあり（先頭 {0:#,0} / {1:#,0} バイトを表示。残りは未読）",
            "More follows (showing first {0:#,0} of {1:#,0} bytes; the rest is not read)",
            shown,
            total);
    public static string WaveStructureSelectNode => Get(
        "ツリーでチャンクを選ぶと内容を表示します。",
        "Select a chunk in the tree to view its contents.");
    public static string WaveHeaderRepairButton => Get("ヘッダを修復", "Repair Header");
    public static string WaveHeaderRepairPrompt => Get(
        "修復しますか？",
        "Repair this header?");
    public static string WaveHeaderRepairPromptMany(int count) => Format(
        "{0} 件を修復しますか？",
        "Repair {0} files?",
        count);
    public static string WaveHeaderRepairAsCopy => Get("別名で修復", "Repair As Copy");
    public static string WaveHeaderRepairOverwrite => Get("上書きで修復", "Repair In Place");
    /// <summary>エディタ用。即時保存せず編集履歴へ載せる。</summary>
    public static string WaveHeaderRepairApplyEdit => Get("修復する", "Repair");
    public static string WaveHeaderRepairEdited => Get(
        "ヘッダを修復しました（未保存）。",
        "Header repaired (unsaved).");
    public static string WaveChunkStripEdited(int chunkKinds) => Format(
        "チャンク（{0} 種）を削除しました（未保存）。",
        "Removed {0} chunk type(s) (unsaved).",
        chunkKinds);
    /// <summary>別名修復のファイル名サフィックス。言語に依らず英語固定。</summary>
    public static string WaveHeaderRepairFileSuffix => "_repaired";
    public static string WaveHeaderRepairWaveOnly => Get(
        "WAVE ファイルだけ修復できます。",
        "Only WAVE files can be repaired.");
    public static string WaveHeaderRepairFailed(string detail) => Format(
        "ヘッダ修復に失敗しました。{0}",
        "Header repair failed. {0}",
        detail);
    public static string WaveHeaderRepairSavedAs(string path) => Format(
        "修復ファイルを保存しました: {0}",
        "Saved repaired file: {0}",
        path);
    public static string WaveHeaderRepairSavedAsMany(int succeeded, int failed) => failed > 0
        ? Format(
            "修復ファイルを {0} 件保存しました（失敗 {1} 件）。",
            "Saved {0} repaired file(s) ({1} failed).",
            succeeded,
            failed)
        : Format(
            "修復ファイルを {0} 件保存しました。",
            "Saved {0} repaired file(s).",
            succeeded);
    public static string WaveHeaderRepairOverwritten => Get(
        "ヘッダを修復して上書き保存しました。",
        "Header repaired and overwritten.");
    public static string WaveHeaderRepairOverwrittenMany(int succeeded, int failed) => failed > 0
        ? Format(
            "{0} 件を上書き修復しました（失敗 {1} 件）。",
            "Repaired {0} file(s) in place ({1} failed).",
            succeeded,
            failed)
        : Format(
            "{0} 件を上書き修復しました。",
            "Repaired {0} file(s) in place.",
            succeeded);
    public static string WaveHeaderRepairNoChange => Get(
        "修復できる箇所はありませんでした。",
        "Nothing needed repairing.");
    public static string WaveChunkDeleteMenu => Get("チャンクを削除(_D)", "_Delete Chunk");
    public static string WaveChunkDeleteMenuMany => Get("選択チャンクを削除(_D)", "_Delete Selected Chunks");
    public static string WaveChannelLayoutEditMenu => Get(
        "チャンネルレイアウトを編集(_L)",
        "Edit Channel _Layout");
    public static string DialogChannelLayoutEditTitle => Get(
        "チャンネルレイアウト",
        "Channel Layout");
    public static string LabelChannelLayoutPreset => Get("プリセット", "Preset");
    public static string LabelChannelLayoutCustom => Get("カスタム", "Custom");
    public static string LabelChannelLayoutUnspecified => Get("未指定", "Unspecified");
    public static string LabelChannelLayoutMask => Get("マスク", "Mask");
    public static string LabelChannelLayoutChannelAssign => Get(
        "チャンネル割り当て",
        "Channel assignment");
    public static string LabelChannelLayoutChannelRow(int index) => Format(
        "{0} 本目",
        "Ch {0}",
        index);
    public static string LabelChannelLayoutTargets => Get("対象ファイル", "Target files");
    public static string ButtonChannelLayoutClear => Get("未指定に戻す(_U)", "_Unspecified");
    public static string LabelChannelLayoutSpeakerUnset => Get("（未選択）", "(unset)");
    public static string WaveChannelLayoutMixedChannelCountWarning => Get(
        "対象ファイルのチャンネル数が揃っていません。先頭ファイルの本数で割り当てます。本数が違うファイルには同じマスクを書けません。",
        "Target files have different channel counts. Assignment uses the first file. Files with another count cannot take the same mask.");
    public static string WaveChannelLayoutOrderNoteWarning => Get(
        "選んだ並びはビット昇順（WAVE/AIFF の標準解釈）と違います。マスクにはスピーカーの集合だけが書かれます。他ソフトは FL→FR→FC などの順で読むことがあります。",
        "This order differs from ascending speaker bits (the WAVE/AIFF default reading order). Only the speaker set is stored in the mask; other apps may read channels as FL→FR→FC and so on.");
    public static string WaveChannelLayoutDuplicateWarning => Get(
        "同じスピーカーを複数のチャンネルに割り当てられません。",
        "Each speaker can be assigned to only one channel.");
    public static string WaveChannelLayoutIncompleteWarning => Get(
        "すべてのチャンネルにスピーカーを選んでください。未指定にする場合は「未指定に戻す」を使います。",
        "Assign a speaker to every channel, or use Unspecified to clear the mask.");
    public static string WaveChannelLayoutNoTargets => Get(
        "WAVE / AIFF の対象ファイルがありません。",
        "No WAVE / AIFF target files.");
    public static string WaveChannelLayoutEdited => Get(
        "チャンネルレイアウトを更新しました（未保存）。",
        "Updated channel layout (unsaved).");
    public static string WaveChannelLayoutDone(int files) => Format(
        "{0} ファイルのチャンネルレイアウトを更新しました。",
        "Updated channel layout on {0} file(s).",
        files);
    public static string WaveChannelLayoutNoChange => Get(
        "チャンネルレイアウトに変更はありませんでした。",
        "Channel layout was already up to date.");
    public static string WaveChannelLayoutSpeakerUpdated => Get(
        "チャンネルマスクは同じでした。スピーカー配置を更新しました。",
        "Channel mask was unchanged. Speaker layout updated.");
    public static string WaveChannelLayoutFailed(string detail) => Format(
        "チャンネルレイアウトの更新に失敗しました。{0}",
        "Channel layout update failed. {0}",
        detail);
    public static string WaveChannelLayoutTargetLine(string name, int channels, int mask) => Format(
        "{0}  ·  {1}ch  ·  {2}",
        "{0}  ·  {1}ch  ·  {2}",
        name,
        channels,
        mask == 0 ? LabelChannelLayoutUnspecified : $"0x{mask:X8}");
    public static string WaveChunkStripUnsupported => Get(
        "WAVE / AIFF 以外はチャンク削除できません。",
        "Chunk deletion is only supported for WAVE / AIFF.");
    public static string WaveChunkStripTruncated => Get(
        "チャンク境界が壊れているため削除できません。先にヘッダ修復を試してください。",
        "Chunk boundaries are damaged. Try header repair first.");
    public static string WaveChunkStripMissingEssential => Get(
        "必須チャンクが残らないため削除できません。",
        "Deletion would remove essential chunks.");
    public static string WaveChunkStripFailed(string detail) => Format(
        "チャンク削除に失敗しました。{0}",
        "Chunk deletion failed. {0}",
        detail);
    public static string WaveChunkStripDone(int files, int chunkKinds) => Format(
        "{0} ファイルからチャンク（{1} 種）を削除しました。",
        "Removed {1} chunk type(s) from {0} file(s).",
        files,
        chunkKinds);
    public static string WaveChunkStripNoChange => Get(
        "削除対象のチャンクは見つかりませんでした。",
        "No matching chunks were found to delete.");
    public static string WaveChunkDeleteForbiddenOnly => Get(
        "選択されたチャンクは削除できません（再生に必須）。",
        "The selected chunk(s) cannot be deleted (required for playback).");
    public static string WaveChunkDeleteForbiddenSkipped(string list) => Format(
        "次の必須チャンクは削除対象から除外します:\n{0}",
        "These required chunks will be skipped:\n{0}",
        list);
    public static string WaveChunkConfirmDeleteRemovable(string list) => Format(
        "次のチャンクを削除しますか？\n\n{0}",
        "Delete these chunks?\n\n{0}",
        list);
    public static string WaveChunkConfirmDeleteCaution(string list) => Format(
        "次のチャンクを削除すると制作メタ等が失われます。削除しますか？\n\n{0}",
        "Deleting these chunks removes production metadata. Continue?\n\n{0}",
        list);
    public static string WaveChunkConfirmDeleteProtected(string list) => Format(
        "次のチャンクはマーカー／リージョン／サンプルループ／チャンネルレイアウトです。削除しますか？\n\n{0}",
        "These chunks are markers, regions, sample loops, or channel layouts. Delete them?\n\n{0}",
        list);
    public static string WaveChunkConfirmDeleteMixed(string list) => Format(
        "次のチャンクを削除しますか？\n\n{0}",
        "Delete the following chunks?\n\n{0}",
        list);
    /// <summary>fact 削除時の追記。17bit 超／非 PCM の保存で書き戻されることがある。</summary>
    public static string WaveChunkDeleteFactMayReturn => Get(
        "注意: fact は保存時（17 bit 超または非 PCM の WAVE）に再び書き込まれることがあります。",
        "Note: fact may be written again on save for WAVE files over 16-bit or non-PCM.");
    public static string WaveChunkDescBlankFourCc => Get(
        "空または不正な FourCC（****）。チャンク削除では扱えないので、ヘッダ修復を使ってください。",
        "Blank or invalid FourCC (****). Chunk delete cannot handle this; use header repair.");
    public static string WaveChunkDescCue => Get(
        "キューポイント（マーカー位置）。",
        "Cue points (marker positions).");
    public static string WaveChunkDescLabl => Get("キューのラベル文字列。", "Cue point labels.");
    public static string WaveChunkDescNote => Get("キューのノート文字列。", "Cue point notes.");
    public static string WaveChunkDescLtxt => Get("キュー区間のラベル付きテキスト。", "Labeled text spanning a cue range.");
    public static string WaveChunkDescR64m => Get("RF64 用マーカー。", "RF64 markers.");
    public static string WaveChunkDescRegn => Get("リージョンテーブル。", "Region table.");
    public static string WaveChunkDescSmpl => Get("サンプラーのループ点など。", "Sampler loop points and related data.");
    public static string WaveChunkDescInstWav => Get("WAV インストゥルメント情報。", "WAV instrument data.");
    public static string WaveChunkDescAcid => Get("ACID ループ（テンポ・拍子など）。", "ACID loop tempo/meter metadata.");
    public static string WaveChunkDescStrc => Get("ACID 系スライス／トランジェント。", "ACID-style slice/transient markers.");
    public static string WaveChunkDescMark => Get("AIFF マーカー。", "AIFF markers.");
    public static string WaveChunkDescInstAiff => Get("AIFF インストゥルメント／ループ。", "AIFF instrument/loop data.");
    public static string WaveChunkDescBasc => Get("Apple Loops メタ。", "Apple Loops metadata.");
    public static string WaveChunkDescTrns => Get("Apple Loops のトランスポーズ関連。", "Apple Loops transpose-related data.");
    public static string WaveChunkDescChna => Get(
        "ADM のトラック↔チャンネル対応。",
        "ADM track-to-channel mapping.");
    public static string WaveChunkDescChan => Get(
        "AIFF のチャンネル／スピーカーレイアウト。",
        "AIFF channel/speaker layout.");
    public static string WaveChunkDescPlst => Get("キューのプレイリスト。", "Cue playlist.");
    public static string WaveChunkDescAdtl => Get("キュー注釈リスト。", "Associated data list for cues.");
    public static string WaveChunkDescBext => Get(
        "Broadcast Wave 拡張（タイムコード・作成者など）。",
        "Broadcast Wave extension (timecode, originator, etc.).");
    public static string WaveChunkDescIxml => Get(
        "制作メタ XML（シーン／テイク等）。",
        "Production metadata XML (scene/take, etc.).");
    public static string WaveChunkDescTcod => Get("開始タイムコード。", "Start timecode.");
    public static string WaveChunkDescFact => Get(
        "サンプル長など（非 PCM で重要）。",
        "Sample count and related info (important for non-PCM).");
    public static string WaveChunkDescList => Get(
        "LIST コンテナ（INFO／adtl 等。中身次第）。",
        "LIST container (INFO/adtl/etc.; depends on contents).");
    public static string WaveChunkDescAesd => Get("AES チャンネルステータス。", "AES channel status.");
    public static string WaveChunkDescMidi => Get("埋め込み MIDI データ。", "Embedded MIDI data.");
    public static string WaveChunkDescSaxl => Get("AIFF-C 圧縮シーク補助。", "AIFF-C compression seek assist.");
    public static string WaveChunkDescAxml => Get("ADM 等の XML メタ。", "ADM or other XML metadata.");
    public static string WaveChunkDescCart => Get("放送カートメタ。", "Broadcast cart metadata.");
    public static string WaveChunkDescPmx => Get("Adobe XMP メタ。", "Adobe XMP metadata.");
    public static string WaveChunkDescLevl => Get("ピークエンベロープ概要。", "Peak-envelope overview.");
    public static string WaveChunkDescCset => Get("文字セット情報。", "Character set information.");
    public static string WaveChunkDescProtectedGeneric(string id) => Format(
        "{0}: マーカー／リージョン／ループ／チャンネルレイアウト系。",
        "{0}: marker/region/loop/channel-layout related.",
        id);
    public static string WaveChunkDescCautionGeneric(string id) => Format(
        "{0}: 制作メタまたは補助情報。削除すると失われます。",
        "{0}: production or auxiliary metadata that will be lost if deleted.",
        id);
    public static string WaveChunkDescRemovableGeneric(string id) => Format(
        "{0}: パディング／タグ／ベンダー固有などで、再生には不要。",
        "{0}: padding/tag/vendor data not required for playback.",
        id);
    public static string WaveChunkDescForbiddenGeneric(string id) => Format(
        "{0}: 再生に必須のため削除できません。",
        "{0}: required for playback and cannot be deleted.",
        id);
    public static string LibraryMenuAddToFavorites => Get("お気に入りへ追加", "Add to Favorites");
    public static string LibraryMenuAddAsExplorerRoot => Get("ツリーのルートに登録", "Register as Tree Root");
    public static string LibraryMenuRemoveExplorerRoot => Get("ツリーのルートから外す", "Remove Tree Root");
    public static string LibraryMenuRefreshExplorer => Get("ツリーを再読み込み", "Refresh Tree");
    public static string LibraryMenuRebuildCatalog => Get("ライブラリを再構築", "Rebuild Library");
    public static string LibraryMenuReplacePlaylist => Get("プレイリストをクリアして追加", "Clear Playlist and Add");
    public static string LibraryMenuReplacePlaylistRecursive => Get("配下を含めてクリアして追加", "Clear Playlist and Add Subfolders");
    public static string LibraryMenuExpandSubtree => Get("配下をすべて展開", "Expand All Subfolders");
    public static string LibraryMenuCollapseSubtree => Get("配下を折りたたむ", "Collapse Subfolders");
    public static string LibraryMenuMoveRootUp => Get("ルートを上へ", "Move Root Up");
    public static string LibraryMenuMoveRootDown => Get("ルートを下へ", "Move Root Down");
    public static string LibraryMenuPreviousTrack => Get("前の曲", "Previous Track");
    public static string LibraryMenuNextTrack => Get("次の曲", "Next Track");
    public static string LibraryMenuRestartTrack => Get("頭から再生", "Restart Track");
    public static string LibraryMenuAutoPlay => Get("追加時に自動再生", "Auto Play on Add");
    public static string LibraryMenuRemoveFromFavorites => Get("お気に入りから削除", "Remove from Favorites");
    public static string LibraryMenuClearFromPlaylist => Get("プレイリストからクリア", "Clear from Playlist");
    // ウィンドウ／波形メニューとトップカテゴリ名を共有（WaveMenuCat*）。子項目は InputGestureText。
    public static string LibraryMenuCatPlaylist => WaveMenuCatPlaylist;
    public static string LibraryMenuCatEdit => WaveMenuCatEdit;
    public static string LibraryMenuCatAudio => WaveMenuCatAudio;
    public static string LibraryMenuCatFormat => WaveMenuCatFormat;
    public static string LibraryMenuCatExport => WaveMenuCatExport;
    public static string LibraryMenuCatTree => Get("ツリー(_T)", "_Tree");
    public static string LibraryMenuCatOther => WaveMenuCatOther;
    public static string LibraryMenuMatchLoudness => Get("ラウドネスを揃える", "Match Loudness");
    public static string LibraryMenuMatchLoudnessSelected => Get(
        "選択したファイルのラウドネスを揃える",
        "Match Loudness of Selected Files");
    public static string LibraryMenuCopy => Get("コピー", "Copy");
    public static string LibraryMenuCut => Get("切り取り", "Cut");
    public static string LibraryMenuPaste => Get("貼り付け", "Paste");
    public static string LibraryMenuNewFolder => Get("新しいフォルダ", "New Folder");
    public static string LibraryMenuRename => Get("名前の変更", "Rename");
    public static string LibraryMenuDelete => Get("削除", "Delete");
    public static string LibraryMenuColor => Get("カラー(_C)", "_Color");
    public static string LibraryMenuColorAutomatic => Get("自動に戻す", "Use automatic");
    public static string LibraryMenuCopyFileName => Get("ファイル名をコピー", "Copy File Name");
    public static string LibraryMenuCopyFilePath => Get("フルパスをコピー", "Copy Full Path");
    public static string LibraryMenuCopyGoogleDriveLink => Get("Google Drive のリンクをコピー", "Copy Google Drive Link");
    public static string LibraryMenuCopyGoogleDriveLinkPath => Get("Google Drive のリンクをフルパスでコピー", "Copy Google Drive Link with Full Path");
    public static string LibraryMenuOpenInExplorer => Get("エクスプローラーで開く", "Open in Explorer");
    /// <summary>グループなし。ラベル "Group" と同様、UI 言語に関わらず英語。</summary>
    public static string LibraryGroupNone => "None";
    /// <summary>グループ項目は列名と同じ表記（<see cref="LibraryColumnLabel"/>）。</summary>
    public static string LibraryGroupTitle => LibraryColumnTitle;
    public static string LibraryGroupArtist => LibraryColumnArtist;
    public static string LibraryGroupAlbum => LibraryColumnAlbum;
    public static string LibraryGroupGenre => LibraryColumnGenre;
    public static string LibraryGroupYear => LibraryColumnYear;
    public static string LibraryGroupKind => LibraryColumnKind;
    public static string LibraryGroupSampleRate => LibraryColumnSampleRate;
    public static string LibraryGroupBitDepth => LibraryColumnBitDepth;
    public static string LibraryGroupChannels => LibraryColumnChannels;
    public static string LibraryGroupFolder => LibraryColumnParentFolder;
    public static string LibraryGroupColor => Get("カラー", "Color");
    public static string LibraryGroupUntitled => Get("(未保存)", "(Untitled)");
    public static string LibraryGroupBlank => Get("(なし)", "(None)");
    public static string LibraryJacketMark => "✓";
    public static string FormatBitRate(int kbps) =>
        kbps <= 0 ? string.Empty : $"{kbps} kbps";

    /// <summary>Integrated（表示は LKFS。LUFS と同値）。未計測は空。</summary>
    public static string FormatIntegratedLufs(float? lufs)
    {
        if (lufs is not float value)
        {
            return string.Empty;
        }

        if (!float.IsFinite(value))
        {
            return "--.- " + LabelLufs;
        }

        return value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
            + " "
            + LabelLufs;
    }

    /// <summary>
    /// プレイリスト Loudness 列の幅予約用。未計測行は空文字のため、計測後の実測値より狭くならない代表。
    /// </summary>
    public static IEnumerable<string> LoudnessColumnWidthSamples()
    {
        yield return FormatIntegratedLufs(-99.9f);
        yield return FormatIntegratedLufs(float.NegativeInfinity);
    }

    /// <summary>動画の総ビットレート。内部は kbps のまま、表示は Mbps。</summary>
    public static string FormatVideoBitRate(int kbps)
    {
        if (kbps <= 0)
        {
            return string.Empty;
        }

        var mbps = kbps / 1000d;
        if (Math.Abs(mbps - Math.Round(mbps)) < 0.0005)
        {
            return $"{(int)Math.Round(mbps)} Mbps";
        }

        return $"{mbps.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} Mbps";
    }

    public static string FormatVideoSize(int width, int height) =>
        width > 0 && height > 0 ? $"{width}x{height}" : string.Empty;

    public static string FormatFrameRate(double framesPerSecond)
    {
        if (framesPerSecond <= 0)
        {
            return string.Empty;
        }

        // 23.976 / 29.97 / 59.94 など一般的な値は小数、整数 fps は整数表記。
        var rounded = Math.Round(framesPerSecond, 3);
        if (Math.Abs(rounded - Math.Round(rounded)) < 0.0005)
        {
            return $"{(int)Math.Round(rounded)} fps";
        }

        return $"{rounded.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} fps";
    }
    public static string TabTimeCopy => Get("コピー", "Copy");
    public static string TabTimeSaveCsv => Get("CSV", "CSV");
    public static string TabTimeSavePdf => Get("PDF", "PDF");
    public static string TabTimeSaveCsvTitle => Get("CSV として保存", "Save CSV");
    public static string TabTimeSavePdfTitle => Get("PDF として保存", "Save PDF");
    public static string TabTimeFileNameCsv => Get("ファイルの時間.csv", "FileTimes.csv");
    public static string TabTimeFileNamePdf => Get("ファイルの時間.pdf", "FileTimes.pdf");
    public static string TabMenuCloseAll => Get("すべてのタブを閉じる(_A)", "Close _All Tabs");

    /// <summary>通常メニュー用。A は全選択、W は Wave 書き出しと重ならないよう X。</summary>
    public static string TabMenuCloseAllNormal => Get("すべてのタブを閉じる(_X)", "Close All Tabs (_X)");
    public static string TabMenuPasteToAll => Get("編集データを全てにペーストする(_V)", "Paste Copied Edits to All Tabs (_V)");
    public static string TabMenuCloseSelected => Get("選択したタブを閉じる(_A)", "Close Selected Tabs (_A)");
    public static string TabMenuPasteToSelected => Get("選択したタブにペーストする(_V)", "Paste Copied Edits to Selected Tabs (_V)");
    /// <summary>アクセスキーは B が「タブのまま(B)」と重なるため J のまま。</summary>
    public static string TabMenuMergeSelected => WaveMenuMergeTabs;
    /// <summary>波形メニューの Wave 書き出し(_W) に合わせる。ファイル名コピー(_E) と重ならない。</summary>
    public static string TabMenuExportWave => Get("Wave として保存(_W)", "Save as _Wave");
    public static string TabMenuExportMp3 => Get("MP3 として保存(_M)", "Save as _MP3");
    public static string TabMenuExportWaveSelected => Get("選択したタブを Wave として保存(_W)", "Save Selected Tabs as _Wave");
    public static string TabMenuExportMp3Selected => WaveMenuExportMp3Selected;
    public static string TabMenuExportWaveAll => Get("選択したファイルを Wave として保存(_W)", "Save Selected Files as _Wave");
    public static string TabMenuExportMp3All => Get("選択したファイルを MP3 として保存(_M)", "Save Selected Files as _MP3");
    /// <summary>選択時間コピー(_K) と重ならないよう H（波形メニューのマーカーセパレートと同じ）。</summary>
    public static string TabMenuExportWaveByMarkers => Get(
        "マーカーでセパレートして書き出す(_H)",
        "Export Wave Separated by Markers (_H)");
    public static string TabMenuExportWaveByMarkersSelected => Get(
        "選択したタブをマーカーでセパレートして書き出す(_H)",
        "Export Selected Tabs Separated by Markers (_H)");
    public static string TabMenuExportWaveByMarkersAll => Get(
        "選択ファイルをマーカーでセパレートして書き出す(_H)",
        "Export Selected Files Separated by Markers (_H)");
    public static string TabMenuExportWaveByRegions => Get(
        "リージョンでセパレートして書き出す(_G)",
        "Export Wave Separated by Re_gions");
    public static string TabMenuExportWaveByRegionsSelected => Get(
        "選択したタブをリージョンでセパレートして書き出す(_G)",
        "Export Selected Tabs Separated by Re_gions");
    public static string TabMenuExportWaveByRegionsAll => Get(
        "選択ファイルをリージョンでセパレートして書き出す(_G)",
        "Export Selected Files Separated by Re_gions");
    public static string TabMenuExportByChannels => Get(
        "チャンネルごとに書き出す(_C)",
        "Export by _Channel");
    public static string TabMenuExportByChannelsSelected => WaveMenuExportByChannelsSelected;
    public static string TabMenuExportByChannelsAll => Get(
        "選択ファイルをチャンネルごとに書き出す(_C)",
        "Export Selected Files by _Channel");

    public static string EditHistoryTitle => Get("編集履歴", "Edit history");
    public static string EditHistoryOrigin => Get("初期状態", "Original");
    public static string OverlayClose => Get("Close", "Close");
    public static string EditHistoryHint => Get(
        "↑↓ 移動　Enter／X／外側クリック 確定　Esc キャンセル\nCtrl+クリック／Shift+↑↓ 選択　Ctrl+C コピー　Ctrl+V 別ファイルへ適用\n右下ドラッグでサイズ変更（次回も記憶）",
        "↑↓ move   Enter / X / click outside apply   Esc cancel\nCtrl+click / Shift+↑↓ select   Ctrl+C copy   Ctrl+V apply to file\nDrag bottom-right to resize (remembered)");

    public static string EditHistoryNotCopyable => Get(
        "この操作は別ファイルへ適用できません",
        "This step cannot be applied to another file");

    public static string EditHistoryCopyEmpty => Get(
        "コピーできる操作がありません",
        "Nothing to copy");

    public static string EditHistoryPasteEmpty => Get(
        "コピーされた履歴がありません",
        "No copied history");

    public static string EditHistoryCopied(int count) => Get(
        $"{count} 件コピーしました（別ファイルで Ctrl+V。履歴を開かなくても可）",
        $"Copied {count} step(s). Press Ctrl+V in another file (no need to open its history)");

    public static string EditHistoryPasteSkippedAll => Get(
        "コピーした履歴はこのファイルに適用できませんでした",
        "None of the copied history steps could be applied to this file");

    public static string TabBatchEditSkippedAll => Get(
        "選択したファイルには適用できませんでした",
        "The edit could not be applied to any of the selected files");

    public static string EditHistoryPasted(int applied, int total) => applied == total
        ? Get($"{applied} 件適用しました", $"Applied {applied} step(s)")
        : Get(
            $"{applied} / {total} 件適用しました（適用できないものはスキップ）",
            $"Applied {applied} of {total} step(s); inapplicable ones skipped");

    public static string EditHistoryName(string name) => name switch
    {
        _ when name == EditHistoryOrigin || name == "初期状態" || name == "Original" => EditHistoryOrigin,
        "Fade In" => Get("フェードイン", "Fade In"),
        "Fade Out" => Get("フェードアウト", "Fade Out"),
        "Fade Around Playhead" => Get("シークバー前後フェード", "Fade Around Seek Bar"),
        "Normalize" => Get("ノーマライズ", "Normalize"),
        "Normalize Per Region" => Get("リージョン毎にノーマライズ", "Normalize per Region"),
        "Volume" => Get("音量", "Volume"),
        "Bake Inserts" => Get("インサート・バウンス", "Bounce Inserts"),
        "Bounce Inserts" => Get("インサート・バウンス", "Bounce Inserts"),
        "Pen" => Get("ペン", "Pen"),
        "Pitch Shift" => Get("ピッチ", "Pitch Shift"),
        "Time Stretch" => Get("タイムストレッチ", "Time Stretch"),
        "Reverse" => Get("リバース", "Reverse"),
        "Delete" => Get("削除", "Delete"),
        "Trim" => Get("トリム", "Trim"),
        "Silence" => Get("無音化", "Silence"),
        "Delete Silence" => Get("無音検出（削除）", "Detect Silence (Delete)"),
        "Insert Silence" => Get("無音を挿入", "Insert Silence"),
        "Detect Silence" => Get("無音検出（リージョン付加）", "Detect Silence (Add Regions)"),
        "Detect Silence Markers" => Get("無音検出（マーカー付与）", "Detect Silence (Add Markers)"),
        "Detect Hit Points" => Get("無音検出（ヒットポイント）", "Detect Silence (Hit Points)"),
        "Paste" => Get("ペースト", "Paste"),
        "Record" => Get("録音", "Record"),
        "Add Marker" => Get("マーカー追加", "Add Marker"),
        "Marker Comment" => Get("マーカーコメント", "Marker Comment"),
        "Region Name" => Get("リージョン名", "Region Name"),
        "Delete Markers" => Get("マーカー削除", "Delete Markers"),
        "Move Marker" => Get("マーカー移動", "Move Marker"),
        "Move Markers" => Get("マーカー移動", "Move Markers"),
        "Set Sample Loop" => Get("サンプルループ", "Set Sample Loop"),
        "Loop Mix" => Get("ループミックス", "Loop Mix"),
        "Set Region" => Get("リージョン", "Set Region"),
        "Move Timeline" => Get("移動", "Move Timeline"),
        "Convert Sample Rate" => Get("サンプリングレート", "Convert Sample Rate"),
        "Convert Bit Depth" => Get("ビット深度", "Convert Bit Depth"),
        "Convert Channels" => Get("チャンネル数", "Convert Channels"),
        "Repair Header" => Get("ヘッダ修復", "Repair Header"),
        "Delete Chunks" => Get("チャンク削除", "Delete Chunks"),
        "Channel Layout" => Get("チャンネルレイアウト", "Channel Layout"),
        _ => name,
    };

    public static string LabelFadeCurveShort(int shapeId) => shapeId switch
    {
        0 => Get("対数3", "Log 3"),
        1 => Get("Sine", "Sine"),
        2 => Get("対数1.41", "Log 1.41"),
        3 => Get("逆S字", "Inv S"),
        4 => Get("直線", "Linear"),
        5 => Get("一定", "Constant"),
        6 => Get("S字", "S-curve"),
        7 => Get("指数1.41", "Exp 1.41"),
        8 => Get("Sine", "Sine"),
        9 => Get("指数3", "Exp 3"),
        _ => Get("S字", "S-curve"),
    };

    public static string FormatTimecode(long frame, int sampleRate)
    {
        var rate = Math.Max(1, sampleRate);
        return FormatDuration(frame / (double)rate);
    }

    public static string EditHistoryRange(string verb, int sampleRate, long startFrame, long endFrame, string? extra = null)
    {
        var range = $"{FormatTimecode(startFrame, sampleRate)}–{FormatTimecode(endFrame, sampleRate)}";
        return string.IsNullOrEmpty(extra) ? $"{verb}  {range}" : $"{verb}  {range}  {extra}";
    }

    public static string EditHistoryPoint(string verb, int sampleRate, long frame, string? extra = null)
    {
        var at = FormatTimecode(frame, sampleRate);
        return string.IsNullOrEmpty(extra) ? $"{verb}  {at}" : $"{verb}  {at}  {extra}";
    }

    public static string EditHistoryQuote(string? text)
    {
        text = (text ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (text.Length == 0)
        {
            return Get("（空）", "(empty)");
        }

        const int max = 18;
        return text.Length > max ? text[..max] + "…" : text;
    }

    public static string EditHistoryMarkers(
        string name,
        IReadOnlyList<MarkerSnapshot> before,
        IReadOnlyList<MarkerSnapshot> after,
        int sampleRate)
    {
        var verb = EditHistoryName(name);
        var beforeFrames = before.Select(marker => marker.Frame).ToHashSet();
        var afterFrames = after.Select(marker => marker.Frame).ToHashSet();
        var removed = before.Where(marker => !afterFrames.Contains(marker.Frame)).ToArray();
        var added = after.Where(marker => !beforeFrames.Contains(marker.Frame)).ToArray();
        if (removed.Length > 0 && added.Length == 0)
        {
            return FormatMarkerTimes(verb, removed, sampleRate);
        }

        if (removed.Length == added.Length && removed.Length > 0)
        {
            Array.Sort(removed, static (left, right) => left.Frame.CompareTo(right.Frame));
            Array.Sort(added, static (left, right) => left.Frame.CompareTo(right.Frame));
            if (removed.Length <= 3)
            {
                var pairs = new string[removed.Length];
                for (var i = 0; i < removed.Length; i++)
                {
                    pairs[i] = FormatShift(removed[i].Frame, added[i].Frame, sampleRate);
                }

                var text = $"{verb}  {string.Join(", ", pairs)}";
                if (removed.Length == 1 && removed[0].Comment.Length > 0)
                {
                    return $"{text}  {EditHistoryQuote(removed[0].Comment)}";
                }

                return text;
            }

            return $"{verb}  {CountLabel(removed.Length)}";
        }

        if (removed.Length > 0)
        {
            return $"{verb}  {CountLabel(removed.Length)}";
        }

        return verb;
    }

    public static string EditHistoryTimelineMove(
        IReadOnlyList<MarkerSnapshot> markersBefore,
        IReadOnlyList<MarkerSnapshot> markersAfter,
        IReadOnlyList<WaveRegion> regionsBefore,
        IReadOnlyList<WaveRegion> regionsAfter,
        WaveSelection loopBefore,
        WaveSelection loopAfter,
        int sampleRate)
    {
        var parts = new List<string>(3);
        if (!markersBefore.Select(marker => marker.Frame).SequenceEqual(markersAfter.Select(marker => marker.Frame)))
        {
            var name = markersBefore.Count == 1 && markersAfter.Count == 1 ? "Move Marker" : "Move Markers";
            parts.Add(EditHistoryMarkers(name, markersBefore, markersAfter, sampleRate));
        }

        if (TryFormatLoopMove(loopBefore, loopAfter, sampleRate, out var loop))
        {
            parts.Add(loop);
        }

        if (TryFormatRegionMoves(
            regionsBefore.Select(region => region.Range).ToArray(),
            regionsAfter.Select(region => region.Range).ToArray(),
            sampleRate,
            out var regions))
        {
            parts.Add(regions);
        }

        return parts.Count == 0 ? EditHistoryName("Move Timeline") : string.Join("  ", parts);
    }

    private static bool TryFormatLoopMove(
        WaveSelection before,
        WaveSelection after,
        int sampleRate,
        out string text)
    {
        text = string.Empty;
        if (before == after)
        {
            return false;
        }

        if (before.IsEmpty || after.IsEmpty)
        {
            text = after.IsEmpty
                ? EditHistoryName("Set Sample Loop") + Get("  解除", "  cleared")
                : EditHistoryRange(EditHistoryName("Set Sample Loop"), sampleRate, after.StartFrame, after.EndFrame);
            return true;
        }

        var startChanged = before.StartFrame != after.StartFrame;
        var endChanged = before.EndFrame != after.EndFrame;
        if (startChanged && endChanged)
        {
            text = Get("ループ移動  ", "Loop move  ") + $"{FormatRange(before, sampleRate)}→{FormatRange(after, sampleRate)}";
            return true;
        }

        text = startChanged
            ? Get("ループ開始  ", "Loop start  ") + FormatShift(before.StartFrame, after.StartFrame, sampleRate)
            : Get("ループ終了  ", "Loop end  ") + FormatShift(before.EndFrame, after.EndFrame, sampleRate);
        return true;
    }

    private static bool TryFormatRegionMoves(
        IReadOnlyList<WaveSelection> before,
        IReadOnlyList<WaveSelection> after,
        int sampleRate,
        out string text)
    {
        text = string.Empty;
        var gone = before.Where(range => !after.Contains(range)).ToArray();
        var come = after.Where(range => !before.Contains(range)).ToArray();
        if (gone.Length == 0 && come.Length == 0)
        {
            return false;
        }

        if (gone.Length == 1 && come.Length == 1)
        {
            text = FormatOneRegionMove(gone[0], come[0], sampleRate);
            return true;
        }

        if (gone.Length == come.Length && gone.Length is > 0 and <= 2)
        {
            Array.Sort(gone, CompareRanges);
            Array.Sort(come, CompareRanges);
            var pairs = new string[gone.Length];
            for (var i = 0; i < gone.Length; i++)
            {
                pairs[i] = $"{FormatRange(gone[i], sampleRate)}→{FormatRange(come[i], sampleRate)}";
            }

            text = Get("リージョン移動  ", "Region move  ") + string.Join(", ", pairs);
            return true;
        }

        text = Get("リージョン移動  ", "Region move  ") + CountLabel(Math.Max(gone.Length, come.Length));
        return true;
    }

    private static string FormatOneRegionMove(WaveSelection before, WaveSelection after, int sampleRate)
    {
        var startChanged = before.StartFrame != after.StartFrame;
        var endChanged = before.EndFrame != after.EndFrame;
        if (startChanged && !endChanged)
        {
            return Get("リージョン開始  ", "Region start  ") + FormatShift(before.StartFrame, after.StartFrame, sampleRate);
        }

        if (endChanged && !startChanged)
        {
            return Get("リージョン終了  ", "Region end  ") + FormatShift(before.EndFrame, after.EndFrame, sampleRate);
        }

        return Get("リージョン移動  ", "Region move  ") + $"{FormatRange(before, sampleRate)}→{FormatRange(after, sampleRate)}";
    }

    private static int CompareRanges(WaveSelection left, WaveSelection right)
    {
        var byStart = left.StartFrame.CompareTo(right.StartFrame);
        return byStart != 0 ? byStart : left.EndFrame.CompareTo(right.EndFrame);
    }

    private static string FormatRange(WaveSelection range, int sampleRate) =>
        $"{FormatTimecode(range.StartFrame, sampleRate)}–{FormatTimecode(range.EndFrame, sampleRate)}";

    private static string FormatShift(long fromFrame, long toFrame, int sampleRate) =>
        $"{FormatTimecode(fromFrame, sampleRate)}→{FormatTimecode(toFrame, sampleRate)}";

    private static string FormatMarkerTimes(string verb, IReadOnlyList<MarkerSnapshot> markers, int sampleRate)
    {
        if (markers.Count == 0)
        {
            return verb;
        }

        if (markers.Count <= 3)
        {
            var times = string.Join(", ", markers.Select(marker => FormatTimecode(marker.Frame, sampleRate)));
            return $"{verb}  {times}";
        }

        return $"{verb}  {CountLabel(markers.Count)}";
    }

    private static string CountLabel(int count) => Format("{0}個", "{0}", count);

    public static string FormatSampleRate(int hertz)
    {
        var kilo = hertz / 1000d;
        var rounded = Math.Round(kilo, 3);
        return Math.Abs(rounded - Math.Round(rounded)) < 1e-6
            ? $"{(int)Math.Round(rounded)}kHz"
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{rounded:0.###}kHz");
    }

    public static string FormatBitDepth(int bits) => $"{Math.Max(0, bits)}bit";

    public static string FormatChannels(int channels) => $"{Math.Max(0, channels)}ch";

    /// <summary>ステータスバー用。挿入プラグインの getLatencySamples 合計を ms 表示。</summary>
    public static string FormatPluginLatency(int frames, int sampleRate)
    {
        var rate = Math.Max(1, sampleRate);
        var ms = Math.Max(0, frames) * 1000.0 / rate;
        var rounded = Math.Round(ms, 1, MidpointRounding.AwayFromZero);
        var value = rounded.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
            + LabelMs;
        return "Latency " + value;
    }

    public static string FormatFileBytes(long bytes)
    {
        if (bytes < 0)
        {
            bytes = 0;
        }

        var mega = bytes / 1_000_000d;
        var mebi = bytes / (1024d * 1024d);
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{mega:0.00} MB ({mebi:0.00} MiB / {bytes:N0} B)");
    }

    public static string FormatFileBytesCompact(long bytes)
    {
        if (bytes < 0)
        {
            bytes = 0;
        }

        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (bytes < 1000)
        {
            return string.Create(culture, $"{bytes} B");
        }

        if (bytes < 1_000_000)
        {
            return string.Create(culture, $"{bytes / 1000d:0.0} KB");
        }

        return string.Create(culture, $"{bytes / 1_000_000d:0.00} MB");
    }

    public static string FormatFileDate(DateTime? value)
    {
        if (value is not { } date || date == DateTime.MinValue)
        {
            return string.Empty;
        }

        return date.ToString("yyyy/MM/dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    }

    public static string FormatDuration(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0)
        {
            return "00:00.000";
        }

        var minutes = (int)(seconds / 60d);
        var rest = seconds - minutes * 60d;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{minutes:00}:{rest:00.000}");
    }

    /// <summary>
    /// 動画オーバーレイ用。分：秒はそのまま、小数点以下だけをその秒内のフレーム番号にする（既定 30 fps）。
    /// </summary>
    public static string FormatDurationWithFrames(double seconds, double framesPerSecond = 30)
    {
        if (double.IsNaN(seconds) || seconds < 0)
        {
            return FormatDurationWithFrames(0, framesPerSecond);
        }

        var fps = framesPerSecond > 0 && !double.IsNaN(framesPerSecond) && !double.IsInfinity(framesPerSecond)
            ? framesPerSecond
            : 30;
        var fpsInt = Math.Max(1, (int)Math.Round(fps));
        var total = seconds;
        var minutes = (int)(total / 60d);
        var sec = total - minutes * 60d;
        var wholeSec = (int)sec;
        var frac = sec - wholeSec;
        var frame = (int)Math.Floor(frac * fps + 1e-9);
        if (frame >= fpsInt)
        {
            frame = 0;
            wholeSec++;
            if (wholeSec >= 60)
            {
                wholeSec = 0;
                minutes++;
            }
        }

        var digits = fpsInt >= 100 ? 3 : 2;
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        return string.Create(
            culture,
            $"{minutes:00}:{wholeSec:00}.{frame.ToString($"D{digits}", culture)}");
    }

    /// <summary>サンプル位置を動画オーバーレイ用タイムコードへ（MM:SS.ff。小数点以下は 30fps 換算のフレーム）。</summary>
    public static string FormatTimecodeWithFrames(long frame, int sampleRate, double framesPerSecond = 30)
    {
        var rate = Math.Max(1, sampleRate);
        return FormatDurationWithFrames(Math.Max(0, frame) / (double)rate, framesPerSecond);
    }

    public static string FormatStatusTime(long frame, int sampleRate, bool asSamples)
    {
        frame = Math.Max(0, frame);
        if (asSamples)
        {
            return frame.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return FormatTimecode(frame, sampleRate);
    }

    public static bool TryParseSampleCount(string? text, out long samples)
    {
        samples = 0;
        var compact = (text ?? string.Empty).Trim().Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);
        if (compact.Length == 0)
        {
            return false;
        }

        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (long.TryParse(compact, System.Globalization.NumberStyles.Integer, culture, out samples)
            && samples >= 0)
        {
            return true;
        }

        var parts = compact.Split(',');
        if (parts.Length < 2
            || parts[0].Length is < 1 or > 3
            || !parts[0].All(char.IsDigit))
        {
            return false;
        }

        for (var i = 1; i < parts.Length; i++)
        {
            if (parts[i].Length != 3 || !parts[i].All(char.IsDigit))
            {
                return false;
            }
        }

        return long.TryParse(string.Concat(parts), System.Globalization.NumberStyles.Integer, culture, out samples)
            && samples >= 0;
    }

    public static bool TryParseStatusTime(string? text, int sampleRate, bool preferSamples, out long frame)
    {
        frame = 0;
        var rate = Math.Max(1, sampleRate);
        if (preferSamples)
        {
            if (TryParseSampleCount(text, out frame))
            {
                return true;
            }

            if (TryParseDuration(text, out var sampleSeconds))
            {
                frame = (long)Math.Round(sampleSeconds * rate);
                return frame >= 0;
            }

            return false;
        }

        if (TryParseDuration(text, out var seconds))
        {
            frame = (long)Math.Round(seconds * rate);
            return frame >= 0;
        }

        return TryParseSampleCount(text, out frame);
    }

    public static bool TryParseDuration(string? text, out double seconds)
    {
        seconds = 0;
        text = (text ?? string.Empty).Trim().Replace(',', '.');
        if (text.Length == 0)
        {
            return false;
        }

        var parts = text.Split(':');
        if (parts.Length is < 1 or > 3)
        {
            return false;
        }

        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (parts.Length == 1)
        {
            return double.TryParse(parts[0], System.Globalization.NumberStyles.Float, culture, out seconds)
                && seconds >= 0
                && !double.IsInfinity(seconds);
        }

        if (!int.TryParse(parts[0], System.Globalization.NumberStyles.Integer, culture, out var major)
            || major < 0)
        {
            return false;
        }

        if (parts.Length == 2)
        {
            if (!double.TryParse(parts[1], System.Globalization.NumberStyles.Float, culture, out var rest)
                || rest < 0
                || rest >= 60)
            {
                return false;
            }

            seconds = major * 60d + rest;
            return !double.IsInfinity(seconds);
        }

        if (!int.TryParse(parts[1], System.Globalization.NumberStyles.Integer, culture, out var minutes)
            || minutes < 0
            || minutes >= 60
            || !double.TryParse(parts[2], System.Globalization.NumberStyles.Float, culture, out var frac)
            || frac < 0
            || frac >= 60)
        {
            return false;
        }

        seconds = major * 3600d + minutes * 60d + frac;
        return !double.IsInfinity(seconds);
    }
}
