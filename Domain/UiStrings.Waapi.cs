namespace MgaSonicAnvil.Domain;

internal static partial class UiStrings
{
    public static string WaapiTitle => Get("WAAPI", "WAAPI");
    public static string WaapiBadgeConnect => Get("CONNECT", "CONNECT");
    public static string WaapiBadgeDisconnect => Get("DISCONNECT", "DISCONNECT");
    public static string PlaylistBusyEnumerate => Get("ファイルリスト取得中", "Listing files");
    public static string PlaylistBusyEnumerateProgress(int loaded, int total) =>
        total <= 0
            ? PlaylistBusyEnumerate
            : Format(
                $"ファイルリスト取得中 {loaded}/{total}",
                $"Listing files {loaded}/{total}",
                loaded,
                total);
    public static string PlaylistBusyEnumerateFinalize => Get("プレイリスト整理中", "Organizing playlist");
    public static string PlaylistBusyWaveform => Get("波形描画中", "Drawing waveforms");
    public static string PlaylistBusyLoudness => Get("ラウドネス取得中", "Measuring loudness");
    public static string LabelWwise => Get("Wwise", "Wwise");
    public static string LabelWwisePrefetchLength => Get("Prefetch Length", "Prefetch Length");
    public static string LabelWwiseLookAheadTime => Get("Look-ahead Time", "Look-ahead Time");
    public static string LabelFileNameColorMarkers => Get("ファイル名の色", "Filename colors");
    public static string HintFileNameColorMarkers => Get(
        "ファイル名に文字列が含まれると、先頭に縦の色マーカーを付けます。上から見て最初に一致した色を使います。色は Wwise と同じ 28 色です。",
        "A vertical color marker is shown at the start of a filename when it contains the text. The first match from the top wins. The 28 colors match Wwise.");
    public static string ButtonFileNameColorMarkerAdd => Get("追加", "Add");
    public static string ButtonFileNameColorMarkerRemove => Get("削除", "Remove");
    public static string ButtonFileNameColorMarkerUp => Get("▲", "▲");
    public static string ButtonFileNameColorMarkerDown => Get("▼", "▼");
    public static string ErrorWwisePrefetchLengthRange => Get(
        "Prefetch Length は 0 から 10000 の ms で入力してください。",
        "Enter a Prefetch Length between 0 and 10000 ms.");
    public static string ErrorWwiseLookAheadTimeRange => Get(
        "Look-ahead Time は 0 から 10000 の ms で入力してください。",
        "Enter a Look-ahead Time between 0 and 10000 ms.");
    public static string LabelUnnamedProject => Get("(無名)", "(unnamed)");
    public static string LabelAutoActive => Get("Auto Active", "Auto Active");
    public static string LabelPlayMinusE => Get("Play -E", "Play -E");
    public static string TipOptionAutoActive => Get(
        "Auto Active（Alt+Shift+A）",
        "Auto Active (Alt+Shift+A)");
    public static string TipOptionPlayMinusE => Get(
        "Play -E（Alt+Shift+E）",
        "Play -E (Alt+Shift+E)");
    public static string ButtonExport => Get("EXPORT", "EXPORT");

    public static string StatusChecking => Get("確認中", "Checking");
    public static string StatusDisconnected => Get("未接続", "Disconnected");
    public static string StatusNoneSelected => Get("（未選択）", "(none selected)");
    public static string StatusNoProject => Get("(プロジェクトなし)", "(no project)");

    public static string KeepTargetOnLabel => Get("- Keep Target -", "- Keep Target -");
    public static string KeepTargetOffLabel => Get("- Not Keep Target -", "- Not Keep Target -");

    public static string PreflightWaapiOff => Get(
        "WAAPI がオフです。レベルメーター上の WAAPI をオンにすると接続します。",
        "WAAPI is off. Turn on WAAPI above the level meter to connect.");
    public static string SelectOutputFolderTitle => Get("書き出し先フォルダを選択", "Select export folder");
    public static string ErrSelectFolderFailed(string message) => Format(
        "フォルダを選べませんでした: {0}",
        "Could not choose a folder: {0}",
        message);

    public static string ErrEmptyWaapiResponse => Get("WAAPI 応答が空です。", "The WAAPI response was empty.");
    public static string LogWaapiTimeout => Get("WAAPI が応答しません（タイムアウト）。", "WAAPI did not respond (timeout).");
    public static string LogWaapiConnectFailed => Get("WAAPI に接続できません。", "Could not connect to WAAPI.");
    public static string LogKeepTargetMemoryEmpty => Get("Keep Target のパスが空です。", "The Keep Target path is empty.");
    public static string LogKeepTargetOtherProject => Get(
        "Keep Target は別プロジェクトのパスです。",
        "Keep Target points at another project.");
    public static string LogKeepTargetReselectOk(string path) => Format(
        "Keep Target を再選択しました: {0}",
        "Reselected Keep Target: {0}",
        path);
    public static string LogKeepTargetObjectMissing(string path) => Format(
        "Keep Target のオブジェクトがありません: {0}",
        "Keep Target object is missing: {0}",
        path);
    public static string LogKeepTargetReselectFailed(string message) => Format(
        "Keep Target の再選択に失敗: {0}",
        "Failed to reselect Keep Target: {0}",
        message);

    public static string LogWwiseProjectPathMissing => Get(
        "Wwise プロジェクトのファイルパスが不明なため開けません。Wwise でプロジェクトを開いた状態で一度接続してください。",
        "Cannot open the Wwise project because its file path is unknown. Connect once with the project open in Wwise.");

    public static string LogWwiseProjectFileMissing(string path) => Format(
        "Wwise プロジェクトファイルが見つかりません: {0}",
        "Wwise project file not found: {0}",
        path);

    public static string LogWwiseProjectBroughtToFront(string projectName) => Format(
        "Wwise を前面に表示しました: {0}",
        "Brought Wwise to the front: {0}",
        projectName);

    public static string LogWwiseBroughtToFront => Get(
        "Wwise を前面にしました。",
        "Brought Wwise to the foreground.");

    public static string LogWwiseBringToFrontFailed(string detail) => Format(
        "Wwise の前面化に失敗しました: {0}",
        "Failed to bring Wwise to the foreground: {0}",
        detail);

    public static string LogWwiseProjectOpened(string projectName) => Format(
        "Wwise プロジェクトを開きました: {0}",
        "Opened Wwise project: {0}",
        projectName);

    public static string LogWwiseProjectOpenRequestFailed(string detail) => Format(
        "Wwise への WAAPI 呼び出しに失敗しました（起動済みのため二重起動は行いません）: {0}",
        "WAAPI call to Wwise failed (skipped launching another instance because Wwise is already running): {0}",
        detail);

    public static string LogWwiseProjectShellOpen(string projectName) => Format(
        "Wwise プロジェクトを起動しました: {0}",
        "Launched Wwise project: {0}",
        projectName);

    public static string LogWwiseProjectOpenFailed(string message) => Format(
        "Wwise プロジェクトを開けませんでした: {0}",
        "Failed to open Wwise project: {0}",
        message);

    public static string PreflightNoDocument => Get("開いている波形がありません。", "No wave is open.");
    public static string PreflightNoParts => Get("書き出せる区間がありません。", "There is no range to export.");
    public static string PreflightNoOutputDir => Get("書き出し先フォルダがありません。", "No export folder is set.");
    public static string PreflightBadOutputPath(string message) => Format(
        "書き出し先が不正です: {0}",
        "The export path is invalid: {0}",
        message);
    public static string PreflightOutputMissing => Get(
        "書き出し先フォルダが見つかりません。",
        "The export folder was not found.");
    public static string PreflightWaapiDisconnected => Get(
        "WAAPI に接続していません。Wwise Authoring を起動してください。",
        "Not connected to WAAPI. Start Wwise Authoring.");
    public static string PreflightKeepTargetNoPath => Get(
        "Keep Target がオンですが、作成先パスがありません。",
        "Keep Target is on, but no destination path is set.");
    public static string PreflightNoSelection => Get(
        "Wwise で作成先オブジェクトを選択してください。",
        "Select a destination object in Wwise.");
    public static string PreflightNoProjectPath => Get(
        "接続中プロジェクトの .wproj パスを取得できません。",
        "Could not get the connected project's .wproj path.");
    public static string PreflightNoProjectRoot => Get(
        "プロジェクトフォルダを解決できません。",
        "Could not resolve the project folder.");
    public static string PreflightOriginalsResolveFailed(string message) => Format(
        "Originals を解決できません: {0}",
        "Could not resolve Originals: {0}",
        message);
    public static string PreflightNotUnderOriginals => Get(
        "書き出し先は接続中プロジェクトの Originals 配下である必要があります。",
        "The export folder must be under Originals of the connected project.");
    public static string PreflightOk => Get("EXPORT できます。", "Ready to EXPORT.");
    public static string PreflightOkKeepTarget(string path) => Format(
        "EXPORT できます（Keep Target: {0}）。",
        "Ready to EXPORT (Keep Target: {0}).",
        path);

    public static string DialogExportTitle => Get("EXPORT", "EXPORT");
    public static string DialogExportFailed(string reason) => reason;
    public static string DialogExportSucceeded(string path) => Format(
        "Wwise へ書き出しました。\n{0}",
        "Exported to Wwise.\n{0}",
        path);
    public static string DialogLayerExportSucceeded(string containerPath, string stateGroupPath) => Format(
        "Wwise へ書き出しました。\n{0}\nState Group: {1}",
        "Exported to Wwise.\n{0}\nState Group: {1}",
        containerPath,
        stateGroupPath);
    public static string ConfirmLayerMusicExportMode => Get(
        "レイヤーの切替方法を選んでください。\n\nスイッチ：State ごとに 1 レイヤーだけ鳴らします（A=1本目、B=2本目…）。\n重ねる：State に応じて上乗せして鳴らします（A=1本目、B=1+2本目…）。",
        "Choose how layers switch in Wwise.\n\nSwitch: plays one layer per State (A = lane 1, B = lane 2, ...).\nAdditive: stacks layers cumulatively (A = lane 1, B = lanes 1+2, ...).");
    public static string ButtonLayerExportSwitch => Get("スイッチ(_S)", "_Switch");
    public static string ButtonLayerExportAdditive => Get("重ねる(_A)", "_Additive");

    public static string ErrMusicClipNotFound(string trackPath) => Format(
        "Music Track 配下の MusicClip が見つかりません（{0}）。",
        "No MusicClip was found under the Music Track ({0}).",
        trackPath);
    public static string ErrMusicClipAmbiguous(string trackPath, int count) => Format(
        "Music Track 配下の MusicClip が {1} 件あり特定できません（{0}）。",
        "Found {1} MusicClips under the Music Track and could not pick one ({0}).",
        trackPath,
        count);
    public static string ErrWorkUnitPathUnknown => Get(
        "作成先の WWU ファイルパスを取得できませんでした。",
        "Could not get the destination WWU file path.");
    public static string ErrProjectPathUnknown => Get(
        "プロジェクト（.wproj）のパスを取得できなかったため WWU を編集できません。",
        "Could not get the project (.wproj) path, so the WWU cannot be edited.");
    public static string ErrProjectCloseTimeout => Get(
        "Wwise プロジェクトのクローズ完了を確認できませんでした。WWU 直接編集を中止します。",
        "Could not confirm that the Wwise project finished closing. Direct WWU editing is aborted.");
    public static string ErrPlayAtClipXmlMissing(string clipId, string wwuPath) => Format(
        "WWU 内に MusicClip {0} が見つかりません（{1}）。プロジェクトの保存に失敗している可能性があります。",
        "MusicClip {0} was not found in the WWU ({1}). The project may have failed to save.",
        clipId,
        wwuPath);
    public static string ErrPlayAtVerifyFailed(string clipId, double expected, double? actual) => Format(
        "PlayAt の検証に失敗しました（clip={0} 期待値={1:0.###}ms 実値={2}）。",
        "PlayAt verification failed (clip={0} expected={1:0.###}ms actual={2}).",
        clipId,
        expected,
        actual is null ? Get("(なし)", "(none)") : actual.Value.ToString("0.###") + "ms");
    public static string ErrPlaylistAnyToAnyRuleMissing(string containerName, string wwuPath) => Format(
        "WWU 内に Music Playlist Container {0} の既定トランジションルール（Any to Any）が見つかりません（{1}）。",
        "The default transition rule (Any to Any) for Music Playlist Container {0} was not found in the WWU ({1}).",
        containerName,
        wwuPath);
    public static string ErrPostExitVerifyFailed(string containerName, bool expected, bool actual) => Format(
        "Play post-exit の検証に失敗しました（{0} 期待値={1} 実値={2}）。",
        "Play post-exit verification failed ({0} expected={1} actual={2}).",
        containerName,
        expected,
        actual);
    public static string ErrGroupStateFallbackNameExhausted(string desired) => Format(
        "State Group のフォールバック名（{0}）を割り当てられませんでした。",
        "Could not allocate a fallback State Group name ({0}).",
        desired);
    public static string ErrGroupStateMissing(string stateGroupPath, string stateName) => Format(
        "State Group 内に State {1} が見つかりません（{0}）。",
        "State {1} was not found under State Group ({0}).",
        stateGroupPath,
        stateName);
    public static string ErrGroupStateWorkUnitNotFound(string stateGroupPath) => Format(
        "State Group の WWU ファイルパスを取得できませんでした（{0}）。",
        "Could not get the WWU file path for State Group ({0}).",
        stateGroupPath);
    public static string ErrGroupStateTrackWorkUnitNotFound(string trackPath) => Format(
        "Music Track の WWU ファイルパスを取得できませんでした（{0}）。",
        "Could not get the WWU file path for Music Track ({0}).",
        trackPath);
    public static string ErrGroupStateXmlMissing(string stateGroupName, string wwuPath) => Format(
        "WWU 内に StateGroup {0} が見つかりません（{1}）。",
        "StateGroup {0} was not found in the WWU ({1}).",
        stateGroupName,
        wwuPath);
    public static string ErrGroupStateTransitionVerifyFailed(string stateGroupName, int actual) => Format(
        "StateGroup {0} の TransitionList クリア検証に失敗しました（残存ルール数={1}）。",
        "Failed to verify TransitionList cleanup for StateGroup {0} (remaining rules={1}).",
        stateGroupName,
        actual);
    public static string ErrGroupStateTrackXmlMissing(string trackName, string trackId, string wwuPath) => Format(
        "WWU 内に MusicTrack {0}（{1}）が見つかりません（{2}）。",
        "MusicTrack {0} ({1}) was not found in the WWU ({2}).",
        trackName,
        trackId,
        wwuPath);
    public static string ErrGroupStateVolumeVerifyFailed(string trackName, string stateName, double expected, string actual) => Format(
        "MusicTrack {0} の State {1} Volume 検証に失敗しました（期待値={2:0.###}dB 実値={3}）。",
        "State Volume verification failed for MusicTrack {0} state {1} (expected={2:0.###}dB actual={3}).",
        trackName,
        stateName,
        expected,
        actual);
    public static string ErrGroupStateMusicSyncTypeVerifyFailed(string trackName, string stateGroupName, int expected, int? actual) => Format(
        "MusicTrack {0} の StateGroup {1} MusicSyncType 検証に失敗しました（期待値={2} 実値={3}）。",
        "MusicSyncType verification failed for MusicTrack {0} StateGroup {1} (expected={2} actual={3}).",
        trackName,
        stateGroupName,
        expected,
        actual?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? Get("(なし)", "(none)"));
}
