using System.Text.Json.Serialization;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.Editing;
using MgaSonicAnvil.Wwise;

namespace MgaSonicAnvil.Config;

internal sealed class AppSettings
{
    /// <summary>現行の設定ファイル世代。一致しないファイルは破棄して作り直す。</summary>
    public const int CurrentGeneration = 1;

    /// <summary>このファイルの世代。欠けている／古い値はレガシーとみなす。</summary>
    public int SettingsGeneration { get; set; }

    public string AudioApi { get; set; } = "WaveOut";

    public string AudioDeviceId { get; set; } = string.Empty;

    /// <summary>アクティブなスピーカー定義の写し。</summary>
    public string RecordLayout { get; set; } = "Stereo";

    /// <summary>アクティブなスピーカー定義の写し。</summary>
    public string PlaybackLayout { get; set; } = string.Empty;

    public string RecordDeviceId { get; set; } = string.Empty;

    public int[] RecordInputMap { get; set; } = [];

    public int[] PlaybackOutputMap { get; set; } = [];

    public int[] FileChannelMap { get; set; } = [];

    public SpeakerPreset[] SpeakerPresets { get; set; } = [];

    public string ActiveSpeakerPresetId { get; set; } = string.Empty;

    /// <summary>有効にするスピーカー定義。空は Stereo のみ。</summary>
    public string[] VisibleSpeakerPresetIds { get; set; } = [];

    /// <summary>
    /// アクティブファイルの本数／チャンネルマスクに合わせてスピーカー定義を選ぶ。既定オフ。
    /// マスクが有効な配置（カスタム含む）に一致すれば本数より優先する。
    /// </summary>
    public bool AutoSpeakerSelect { get; set; }

    /// <summary>新規録音などの既定サンプリングレート。既定 48000。</summary>
    public int DefaultSampleRate { get; set; } = DefaultAudioFormat.SampleRate;

    /// <summary>新規録音などの既定ビット深度。既定 24。</summary>
    public int DefaultBitsPerSample { get; set; } = DefaultAudioFormat.BitsPerSample;

    /// <summary>新規ファイルなどの既定チャンネル配置。既定 Stereo。</summary>
    public string DefaultChannelLayout { get; set; } = DefaultAudioFormat.ChannelLayoutId;

    /// <summary>新規ダイアログで前回選んだレート。0 は既定フォーマット。</summary>
    public int LastNewSampleRate { get; set; }

    /// <summary>新規ダイアログで前回選んだビット深度。0 は既定フォーマット。</summary>
    public int LastNewBitsPerSample { get; set; }

    /// <summary>新規ダイアログで前回選んだ配置。空は既定フォーマット。</summary>
    public string LastNewChannelLayout { get; set; } = string.Empty;

    public string DefaultFadeInCurve { get; set; } = nameof(FadeShape.SCurve);

    public string DefaultFadeOutCurve { get; set; } = nameof(FadeShape.SCurve);

    /// <summary>レベルメーター列の幅。0 以下は既定（最小幅）。</summary>
    public double MeterColumnWidth { get; set; }

    public int Mp3BitRate { get; set; } = Mp3Encode.DefaultWindowsBitRateKbps;

    /// <summary>ユーザー用意の lame.exe。空または無効なら Windows で MP3 出力。</summary>
    public string LameExePath { get; set; } = string.Empty;

    /// <summary>lame に渡すオプション。入出力パスは含めない。空欄は既定（-V2 --noreplaygain）。</summary>
    public string LameOptions { get; set; } = Mp3Encode.DefaultLameOptions;

    /// <summary>同時処理数（書き出し・破壊編集の並列）。0 は Auto（コア数の 1/4）。上限はコア数の 1/2。</summary>
    public int ExportParallelism { get; set; }

    /// <summary>「開く」で最後に選んだフォルダ。書き出し先とは別。</summary>
    public string LastOpenFolder { get; set; } = string.Empty;

    /// <summary>保存／書き出しで最後に選んだフォルダ。開くとは別。</summary>
    public string LastExportFolder { get; set; } = string.Empty;

    /// <summary>バウンスの保存ダイアログで最後に選んだファイル。フォルダが残っていれば次回の初期位置。</summary>
    public string LastBouncePath { get; set; } = string.Empty;

    /// <summary>ラウドネスメーターのターゲット（LKFS）。既定 -24。</summary>
    public double LoudnessTargetLufs { get; set; } = LoudnessMeterEngine.DefaultTargetLufs;

    /// <summary>ノーマライズの揃える指標。<see cref="NormalizeMode"/> の数値。</summary>
    public int NormalizeMode { get; set; }

    /// <summary>ノーマライズの Peak ターゲット（dBFS）。既定 −0.1。</summary>
    public double NormalizeTargetPeakDb { get; set; } = Audio.NormalizeAnalyzer.DefaultPeakTargetDb;

    /// <summary>ノーマライズの RMS ターゲット（dBFS）。既定 −20。</summary>
    public double NormalizeTargetRmsDb { get; set; } = Audio.NormalizeAnalyzer.DefaultRmsTargetDb;

    /// <summary>ノーマライズの Integrated ターゲット（LKFS）。既定はメーターと同じ −24。</summary>
    public double NormalizeTargetLufs { get; set; } = LoudnessMeterEngine.DefaultTargetLufs;

    /// <summary>最後に選んだノーマライズ・プリセット Id。空は未選択。</summary>
    public string ActiveNormalizePresetId { get; set; } = string.Empty;

    /// <summary>ノーマライズの名前付きプリセット。</summary>
    public NormalizePreset[] NormalizePresets { get; set; } = [];

    /// <summary>最後に選んだチャンネル変換プリセット Id。空は未選択。</summary>
    public string ActiveChannelConvertPresetId { get; set; } = string.Empty;

    /// <summary>チャンネル変換のユーザー・プリセット（システム分は含めない）。</summary>
    public ChannelConvertPreset[] ChannelConvertPresets { get; set; } = [];

    /// <summary>
    /// サンプルレート変換で波形をリサンプルせず、ヘッダのレートだけ変える。
    /// true だとピッチ／再生速度がレート比どおり変わる。
    /// </summary>
    public bool SampleRateHeaderOnly { get; set; }

    /// <summary>モニター DIM の減衰（dB）。既定 -15。</summary>
    public double MonitorDimDb { get; set; } = PlaybackSampleProvider.DefaultMonitorDimDb;

    /// <summary>モニターローカット（ローシェルフ −20 dB 固定）のカットオフ（Hz）。既定 120。範囲 20〜500。</summary>
    public double MonitorLowCutHz { get; set; } = PlaybackSampleProvider.DefaultMonitorLowCutHz;

    /// <summary>壁紙画像のフルパス。空は壁紙なし。</summary>
    public string WallpaperPath { get; set; } = string.Empty;

    /// <summary>壁紙の不透明度。0 で透明、1 で不透明。既定は 20%。</summary>
    public const double WallpaperOpacityDefault = 0.20;

    public double WallpaperOpacity { get; set; } = WallpaperOpacityDefault;

    /// <summary>動的背景色（ジャケットウォッシュ）のドリフト／回転アニメ。既定オフ。</summary>
    public bool EnableBackgroundAnimation { get; set; }

    /// <summary>背景色アニメの速度（％）。100（既定）が最遅。大きいほど速い。</summary>
    public const int BackgroundAnimationSpeedPercentDefault = 100;
    public const int BackgroundAnimationSpeedPercentMin = BackgroundAnimationSpeedPercentDefault;
    public const int BackgroundAnimationSpeedPercentMax = 400;

    public int BackgroundAnimationSpeedPercent { get; set; } = BackgroundAnimationSpeedPercentDefault;

    /// <summary>ボタンや入力欄など、アプリ全体の角丸（dip）。既定 5。範囲 0〜16。</summary>
    public const double ControlCornerRadiusDefault = 5;

    public const double ControlCornerRadiusMin = 0;

    public const double ControlCornerRadiusMax = 16;

    public double ControlCornerRadius { get; set; } = ControlCornerRadiusDefault;

    public bool AlwaysOnTop { get; set; }

    /// <summary>ウィンドウ上部のメニューバーを出す。既定オン。波形右クリックと同じ内容。</summary>
    public bool ShowMainMenuBar { get; set; } = true;

    /// <summary>
    /// メニューバー項目列の横位置。Left / Center / Right。既定は左（従来どおり）。
    /// </summary>
    public string MainMenuBarAlign { get; set; } = nameof(LayoutMainMenuBarAlign.Left);

    /// <summary>メニュー直下のトランスポートツールバー領域を出す。既定オン。</summary>
    public bool ShowTransportToolbar { get; set; } = true;

    /// <summary>ツールバーアイコンの拡大（％）。100 未満は 100。上限 200（2 倍）。既定はいまのサイズ。</summary>
    public int TransportToolbarIconScalePercent { get; set; } =
        TransportToolbarIconScale.DefaultPercent;

    public LayoutMainMenuBarAlign ResolvedMainMenuBarAlign() =>
        MainMenuBarAlign?.Trim().ToLowerInvariant() switch
        {
            "center" => LayoutMainMenuBarAlign.Center,
            "right" => LayoutMainMenuBarAlign.Right,
            _ => LayoutMainMenuBarAlign.Left,
        };

    public void ApplyMainMenuBarAlign(LayoutMainMenuBarAlign align) =>
        MainMenuBarAlign = align switch
        {
            LayoutMainMenuBarAlign.Center => "Center",
            LayoutMainMenuBarAlign.Right => "Right",
            _ => "Left",
        };

    /// <summary>
    /// ツールバーで隠すコマンド名（<c>TransportCommand</c> の名前）。空は全表示（既定）。
    /// <see cref="TransportToolbarLayout"/> があるときはそこから同期する互換フィールド。
    /// </summary>
    public string[] HiddenTransportToolbarCommands { get; set; } = [];

    /// <summary>
    /// ツールバーに出すコマンド名と <c>|</c>（セパレータ）。空は全表示（既定）。
    /// 並びは常にカタログのカテゴリ順（おまかせ配置）。Hidden が空のときは Layout も空で覚える。
    /// </summary>
    public string[] TransportToolbarLayout { get; set; } = [];

    /// <summary>F3 Layer Music Checker レイアウトプリセット。</summary>
    public WindowLayoutPreset? LayoutPresetF3 { get; set; }

    /// <summary>F9 レイアウトプリセット。欠落時は <see cref="WindowLayoutPreset.CreateDefault"/>。</summary>
    public WindowLayoutPreset? LayoutPresetF9 { get; set; }

    /// <summary>F10 レイアウトプリセット。</summary>
    public WindowLayoutPreset? LayoutPresetF10 { get; set; }

    /// <summary>F11 レイアウトプリセット。</summary>
    public WindowLayoutPreset? LayoutPresetF11 { get; set; }

    /// <summary>F12 レイアウトプリセット。</summary>
    public WindowLayoutPreset? LayoutPresetF12 { get; set; }

    /// <summary>F3 チェッカーのフェード秒（1〜30）。</summary>
    public int LayerMusicFadeSeconds { get; set; } = 10;

    /// <summary>再生で MP3／M4A の encoder delay／padding を飛ばす。既定オン。</summary>
    public bool GaplessPlayback { get; set; } = true;

    /// <summary>
    /// プレイヤーで Enter（クリアして追加）したとき先頭を再生するか。既定オン。
    /// </summary>
    public bool LibraryAutoPlay { get; set; } = true;

    /// <summary>プレイリストの Random。既定オフ。モードを行き来しても設定に残す。</summary>
    public bool LibraryShuffle { get; set; }

    /// <summary>プレイリストの Auto Next。既定オフ。モードを行き来しても設定に残す。</summary>
    public bool LibraryAutoPlayNext { get; set; }

    /// <summary>プレイリストの Single Loop。既定オフ。モードを行き来しても設定に残す。Auto Next より優先。</summary>
    public bool LibraryAutoLoop { get; set; }

    /// <summary>プレイヤーのヘッダ情報（構造＋情報）。既定オフ。</summary>
    public bool LibraryShowHeaderStructure { get; set; }

    /// <summary>
    /// エディタのヘッダ情報（チャンクリスト。タイムコードと編集履歴のあいだ）。既定オン。
    /// プレイヤー側 <see cref="LibraryShowHeaderStructure"/> とは別記憶。
    /// </summary>
    public bool EditorShowHeaderStructure { get; set; } = true;

    /// <summary>プレイリストに PDF を載せる。既定オン。プレイヤー専用。</summary>
    public bool LibraryShowPlaylistPdf { get; set; } = true;

    /// <summary>プレイリストに MOV を載せる。既定オフ。プレイヤー専用。</summary>
    public bool LibraryShowPlaylistMov { get; set; }

    /// <summary>プレイリストに MP4 を載せる。既定オフ。プレイヤー専用。</summary>
    public bool LibraryShowPlaylistMp4 { get; set; }

    /// <summary>プレイリストに AVI を載せる。既定オフ。プレイヤー専用。</summary>
    public bool LibraryShowPlaylistAvi { get; set; }

    /// <summary>プレイリストに MKV を載せる。既定オフ。プレイヤー専用。</summary>
    public bool LibraryShowPlaylistMkv { get; set; }

    /// <summary>プレイリストに WebM を載せる。既定オフ。プレイヤー専用。</summary>
    public bool LibraryShowPlaylistWebm { get; set; }

    /// <summary>プレイリストに MPG / MPEG を載せる。既定オフ。プレイヤー専用。</summary>
    public bool LibraryShowPlaylistMpg { get; set; }

    /// <summary>動画引数起動ウィンドウの中心 X（DIP）。HasPosition のときだけ使う。</summary>
    public int VideoLaunchWindowX { get; set; }

    /// <summary>動画引数起動ウィンドウの中心 Y（DIP）。HasPosition のときだけ使う。</summary>
    public int VideoLaunchWindowY { get; set; }

    /// <summary>動画引数起動の中心位置を覚えたか。サイズは都度動画の原寸。</summary>
    public bool VideoLaunchWindowHasPosition { get; set; }

    /// <summary>
    /// 動画本再生と動画ミニ（F8／引数起動）で共通の A（波形・アナライザ。オフで簡易シークバー）。
    /// 既定オン。ユーザーが変えたあとは <see cref="VideoChromeChosen"/> とともにこの値を使う。
    /// </summary>
    public bool VideoLaunchHud { get; set; } = true;

    /// <summary>
    /// 動画本再生と動画ミニ（F8／引数起動）で共通の T（タイムコード・ファイル名）。
    /// 既定オン。ユーザーが変えたあとは <see cref="VideoChromeChosen"/> とともにこの値を使う。
    /// </summary>
    public bool VideoLaunchTimecode { get; set; } = true;

    /// <summary>ユーザーが A／T を変えたことがある。無いときは既定（両方オン）を使う。</summary>
    public bool VideoChromeChosen { get; set; }

    /// <summary>ユーザー用意の ffmpeg.exe。空または無効ならプロキシは作らない。</summary>
    public string FfmpegExePath { get; set; } = string.Empty;

    /// <summary>オンなら本再生でもプロキシを自動生成しない。既定オフ。</summary>
    public bool VideoProxyDisableAutoEncode { get; set; }

    /// <summary>各動画プロキシを未使用のまま残す日数。1 / 7 / 14 / 30。既定 7。</summary>
    public int VideoProxyRetentionDays { get; set; } = VideoProxy.DefaultRetentionDays;

    /// <summary>再生で無音区間を飛ばす。既定オフ。</summary>
    public bool SilentSkip { get; set; }

    /// <summary>Silent Skip の無音しきい値（dBFS）。無音検出とは独立。既定 -60。</summary>
    public double SilentSkipThresholdDb { get; set; } = global::MgaSonicAnvil.Audio.SilentSkip.DefaultThresholdDb;

    /// <summary>無音検出ダイアログで冒頭＆末尾のみを選ぶ。既定オフ（全体）。</summary>
    public bool SilenceDetectEdgesOnly { get; set; }

    /// <summary>
    /// 無音検出の動作。0=無音削除、1=リージョン付加、2=マーカー付与。既定 0。
    /// </summary>
    public int SilenceDetectAction { get; set; }

    /// <summary>無音検出のオープンスレッショルド（Silent Skip とは独立）。既定 -5。以降はユーザー設定を引き継ぐ。</summary>
    public double SilenceDetectOpenThresholdDb { get; set; } =
        global::MgaSonicAnvil.Audio.SilenceDetectOptions.DefaultOpenThresholdDb;

    /// <summary>無音検出のクローズスレッショルド（Silent Skip とは独立）。既定 -5。以降はユーザー設定を引き継ぐ。</summary>
    public double SilenceDetectCloseThresholdDb { get; set; } =
        global::MgaSonicAnvil.Audio.SilenceDetectOptions.DefaultOpenThresholdDb;

    /// <summary>オープン／クローズをリンク。既定オン。</summary>
    public bool SilenceDetectLinkThresholds { get; set; } = true;

    /// <summary>次のゲートまでの最小時間 (ms)。既定 1000。</summary>
    public int SilenceDetectMinGateMs { get; set; } = global::MgaSonicAnvil.Audio.SilenceDetectOptions.DefaultMinGateMs;

    /// <summary>クローズまでの最小時間 (ms)。既定 100。</summary>
    public int SilenceDetectMinCloseMs { get; set; } = global::MgaSonicAnvil.Audio.SilenceDetectOptions.DefaultMinCloseMs;

    /// <summary>プリロール (ms)。既定 0。</summary>
    public int SilenceDetectPreRollMs { get; set; }

    /// <summary>ポストロール (ms)。既定 0。</summary>
    public int SilenceDetectPostRollMs { get; set; }

    /// <summary>無音削除時のフェードイン (ms)。設定のプチノイズ防止とは独立。既定 20。</summary>
    public int SilenceDetectFadeInMs { get; set; } = global::MgaSonicAnvil.Audio.SilenceDetectOptions.DefaultFadeMs;

    /// <summary>無音削除時のフェードアウト (ms)。設定のプチノイズ防止とは独立。既定 20。</summary>
    public int SilenceDetectFadeOutMs { get; set; } = global::MgaSonicAnvil.Audio.SilenceDetectOptions.DefaultFadeMs;

    /// <summary>ヒット検出の立ち上がり比率（%）。谷→ピークの最小上昇。既定 20。</summary>
    public int SilenceDetectHitRisePercent { get; set; } =
        global::MgaSonicAnvil.Audio.SilenceDetectOptions.DefaultHitRisePercent;

    /// <summary>無音・ヒット検出ウィンドウの位置。未保存なら false。</summary>
    public bool SilenceDetectHasPlacement { get; set; }

    public int SilenceDetectX { get; set; }

    public int SilenceDetectY { get; set; }

    public int SilenceDetectWidth { get; set; }

    public int SilenceDetectHeight { get; set; }

    /// <summary>ピッチカーブ編集ウィンドウの位置。未保存なら false。</summary>
    public bool PitchCurveHasPlacement { get; set; }

    public int PitchCurveX { get; set; }

    public int PitchCurveY { get; set; }

    public int PitchCurveWidth { get; set; }

    public int PitchCurveHeight { get; set; }

    /// <summary>ピッチカーブ既定の補間形状。</summary>
    public string PitchCurveDefaultShape { get; set; } = "Linear";

    /// <summary>ピッチカーブで音階スナップ（鍵盤表示）を使う。</summary>
    public bool PitchCurveSnapToScale { get; set; }

    /// <summary>ピッチカーブでタイムストレッチしない（長さが変わる）。規定は false。</summary>
    public bool PitchCurveNoTimeStretch { get; set; }

    /// <summary>ピッチカーブプレビューを軽量演算にする。規定は false。OK 本適用には使わない。</summary>
    public bool PitchCurveLightweightMode { get; set; }

    /// <summary>音量カーブ既定の補間形状。</summary>
    public string VolumeCurveDefaultShape { get; set; } = "Linear";

    public global::MgaSonicAnvil.Audio.SilenceDetectOptions ResolvedSilenceDetectOptions(bool edgesOnly) =>
        new global::MgaSonicAnvil.Audio.SilenceDetectOptions(
            SilenceDetectOpenThresholdDb,
            SilenceDetectCloseThresholdDb,
            SilenceDetectLinkThresholds,
            SilenceDetectMinGateMs,
            SilenceDetectMinCloseMs,
            SilenceDetectPreRollMs,
            SilenceDetectPostRollMs,
            edgesOnly,
            SilenceDetectFadeInMs,
            SilenceDetectFadeOutMs,
            SilenceDetectHitRisePercent).Normalized();

    public void RememberSilenceDetectOptions(global::MgaSonicAnvil.Audio.SilenceDetectOptions options)
    {
        options = options.Normalized();
        SilenceDetectOpenThresholdDb = options.OpenThresholdDb;
        SilenceDetectCloseThresholdDb = options.CloseThresholdDb;
        SilenceDetectLinkThresholds = options.LinkThresholds;
        SilenceDetectMinGateMs = options.MinGateMs;
        SilenceDetectMinCloseMs = options.MinCloseMs;
        SilenceDetectPreRollMs = options.PreRollMs;
        SilenceDetectPostRollMs = options.PostRollMs;
        SilenceDetectEdgesOnly = options.EdgesOnly;
        SilenceDetectFadeInMs = options.FadeInMs;
        SilenceDetectFadeOutMs = options.FadeOutMs;
        SilenceDetectHitRisePercent = options.HitRisePercent;
    }

    /// <summary>録音 Silent Skip で、しきい値を下回った時点から挿入する無音の時間（ms）。再生には使わない。既定 500。</summary>
    public int SilentSkipRecordPadMs { get; set; } = global::MgaSonicAnvil.Audio.SilentSkip.DefaultRecordPadMs;

    /// <summary>Silent Skip 録音の停止時、pad で区切られた可聴だけにリージョンを付ける。既定オフ。</summary>
    public bool SilentSkipRecordAddRegion { get; set; }

    /// <summary>継ぎ目のプチノイズ防止フェード（ms）。既定 20。</summary>
    public int ClickGuardFadeMs { get; set; } = global::MgaSonicAnvil.Audio.ClickGuard.DefaultFadeMilliseconds;

    public int WindowX { get; set; }

    public int WindowY { get; set; }

    public int WindowWidth { get; set; }

    public int WindowHeight { get; set; }

    /// <summary>Normal / Maximized。空または不明なら通常表示。</summary>
    public string WindowState { get; set; } = string.Empty;

    /// <summary>F10 プレイヤーのウィンドウ。未保存なら幅 0。</summary>
    public int PlayerWindowX { get; set; }

    public int PlayerWindowY { get; set; }

    public int PlayerWindowWidth { get; set; }

    public int PlayerWindowHeight { get; set; }

    /// <summary>Normal / Maximized。空または不明なら通常表示。</summary>
    public string PlayerWindowState { get; set; } = string.Empty;

    /// <summary>F11 レイアウトの非全画面ウィンドウ。未保存なら幅 0。</summary>
    public int WaveformWindowX { get; set; }

    public int WaveformWindowY { get; set; }

    public int WaveformWindowWidth { get; set; }

    public int WaveformWindowHeight { get; set; }

    /// <summary>Normal / Maximized。空または不明なら通常表示。</summary>
    public string WaveformWindowState { get; set; } = string.Empty;

    /// <summary>F12 レイアウトの非全画面ウィンドウ（トグル全画面オフ時）。未保存なら幅 0。</summary>
    public int AnalyzerWindowX { get; set; }

    public int AnalyzerWindowY { get; set; }

    public int AnalyzerWindowWidth { get; set; }

    public int AnalyzerWindowHeight { get; set; }

    /// <summary>Normal / Maximized。空または不明なら通常表示。</summary>
    public string AnalyzerWindowState { get; set; } = string.Empty;

    /// <summary>F11 全画面にしたモニター枠。未保存なら幅 0。</summary>
    public int WaveformFullscreenX { get; set; }

    public int WaveformFullscreenY { get; set; }

    public int WaveformFullscreenWidth { get; set; }

    public int WaveformFullscreenHeight { get; set; }

    /// <summary>F12 全画面にしたモニター枠。未保存なら幅 0。</summary>
    public int AnalyzerFullscreenX { get; set; }

    public int AnalyzerFullscreenY { get; set; }

    public int AnalyzerFullscreenWidth { get; set; }

    public int AnalyzerFullscreenHeight { get; set; }

    /// <summary>F9 ミニマムプレイヤーのウィンドウ。未保存なら幅 0。</summary>
    public int MinimalPlayerWindowX { get; set; }

    public int MinimalPlayerWindowY { get; set; }

    public int MinimalPlayerWindowWidth { get; set; }

    public int MinimalPlayerWindowHeight { get; set; }

    /// <summary>Normal / Maximized。空または不明なら通常表示。</summary>
    public string MinimalPlayerWindowState { get; set; } = string.Empty;

    /// <summary>設定ウィンドウの位置。未保存なら false。</summary>
    public bool SettingsWindowHasPosition { get; set; }

    public int SettingsWindowX { get; set; }

    public int SettingsWindowY { get; set; }

    /// <summary>閉じたときの幅。開くときは使わず、内容から自動で決める。</summary>
    public int SettingsWindowWidth { get; set; }

    /// <summary>閉じたときの高さ。次回復元する。</summary>
    public int SettingsWindowHeight { get; set; }

    /// <summary>編集履歴オーバーレイの幅。0 なら既定。</summary>
    public int EditHistoryOverlayWidth { get; set; }

    /// <summary>編集履歴オーバーレイの高さ。0 なら既定。</summary>
    public int EditHistoryOverlayHeight { get; set; }

    /// <summary>色設定ウィンドウの位置。未保存なら false（初回はアプリ中央）。</summary>
    public bool ColorPanelHasPosition { get; set; }

    public int ColorPanelX { get; set; }

    public int ColorPanelY { get; set; }

    public int ColorPanelWidth { get; set; }

    public int ColorPanelHeight { get; set; }

    /// <summary>フェード調整ツールウィンドウの位置。未保存なら false。</summary>
    public bool FadeToolWindowHasPosition { get; set; }

    public int FadeToolWindowX { get; set; }

    public int FadeToolWindowY { get; set; }

    public int FadeToolWindowWidth { get; set; }

    public int FadeToolWindowHeight { get; set; }

    /// <summary>フェード調整ツールで始点／終点を 28 サンプル格子に揃える。既定はオフ。</summary>
    public bool FadeToolAlignLoopEndsToTwentyEight { get; set; }

    /// <summary>フェード調整ツールのクロスフェード表示。既定はオン。最終値を記憶する。</summary>
    public bool FadeToolShowXfadePreview { get; set; } = true;

    /// <summary>フェード調整ツールの「ループ前後を削除」。既定はオフ。最終値を記憶する。</summary>
    public bool FadeToolTruncateOutside { get; set; }

    /// <summary>フェード調整ツールの「ループ後を削除」。既定はオフ。最終値を記憶する。</summary>
    public bool FadeToolDeleteAfterLoop { get; set; }

    public string UiLanguage { get; set; } = "auto";

    /// <summary>配色。auto / dark / light。既定は OS に従う。</summary>
    public string UiTheme { get; set; } = "auto";

    /// <summary>スペクトログラムの色調。blue（既定）/ red。空・不明も青系。</summary>
    public string SpectrogramColorPalette { get; set; } = "blue";

    /// <summary>アプリ表示の追加拡大（％）。100 未満は 100。上限 200。</summary>
    public int UiScalePercent { get; set; } = UiScale.DefaultPercent;

    /// <summary>ステータスバーの時間をサンプル数で表示。</summary>
    public bool StatusShowSamples { get; set; }

    /// <summary>ループ調整ウィンドウの時間をサンプル数で表示。ステータスバーとは別。</summary>
    public bool CrossfadeShowSamples { get; set; }

    /// <summary>「今は開かない」にしたリモート版。同じ版では再通知しない。</summary>
    public string SkippedUpdateVersion { get; set; } = string.Empty;

    /// <summary>最後に開いた／保存したファイル。開くダイアログの予備フォルダに使う。</summary>
    public string LastDocumentPath { get; set; } = string.Empty;

    /// <summary>終了時に開いていたタブ。</summary>
    public OpenDocumentSnapshot[] OpenDocuments { get; set; } = [];

    /// <summary>以前の版が残した閉じたタブ。起動時に空にする。Ctrl+Shift+T は今の起動のメモリだけ。</summary>
    public OpenDocumentSnapshot[] ClosedDocuments { get; set; } = [];

    public int ActiveDocumentIndex { get; set; }

    /// <summary>旧単一列設定。読み取り互換のみ。新フィールドへ移したら空にする。</summary>
    public string[] LibraryListColumns { get; set; } = [];

    /// <summary>WAVE / AIFF 向け列。空は既定（ファイル／レート／ビット／Ch／時間／日付／親フォルダ／波形表示）。</summary>
    public string[] LibraryListColumnsWave { get; set; } = [];

    /// <summary>MP3 / M4A 向け列。空は既定（ファイル／タイトル／アルバム／…／親フォルダ。波形表示はオフ）。</summary>
    public string[] LibraryListColumnsMp3 { get; set; } = [];

    /// <summary>動画向け列。空は既定（ファイル／解像度／fps／ビットレート／映像コーデック／レート／ビット／Ch／音声コーデック／時間／日付／親フォルダ／波形）。</summary>
    public string[] LibraryListColumnsVideo { get; set; } = [];

    /// <summary>
    /// 混在プレイリスト向け列。空は Wave / MP3 / Video 設定の和集合。
    /// Wave / MP3 / Video を変えるとクリアする。設定 UI には出さない。
    /// </summary>
    public string[] LibraryListColumnsMixed { get; set; } = [];

    /// <summary>WAVE / AIFF 向けプレイリスト波形列の幅。S / M / L。空または不正は L。</summary>
    public string LibraryPlaylistWaveformSizeWave { get; set; } = "L";

    /// <summary>MP3 / M4A 向けプレイリスト波形列の幅。S / M / L。空または不正は L。</summary>
    public string LibraryPlaylistWaveformSizeMp3 { get; set; } = "L";

    /// <summary>F10 リストのグループ。空は親フォルダ。</summary>
    public string LibraryListGroup { get; set; } = string.Empty;

    /// <summary>プレイリストのソート列。空はアルバム。None はソート無し。</summary>
    public string LibraryListSortColumn { get; set; } = string.Empty;

    /// <summary>プレイリストのソート方向。空は昇順。列が空のときも昇順。</summary>
    public string LibraryListSortDirection { get; set; } = string.Empty;

    /// <summary>F10 左のフォルダツリー。空はマイミュージック（ルート解決後）。</summary>
    public string LibraryExplorerPath { get; set; } = string.Empty;

    /// <summary>F10 ツリーで展開していたフォルダ。無いものは起動時に落とす。</summary>
    public string[] LibraryExplorerExpanded { get; set; } = [];

    /// <summary>F10 このPCツリーで展開していたフォルダ。無いものは起動時に落とす。</summary>
    public string[] LibraryThisPcExpanded { get; set; } = [];

    /// <summary>F10 ツリーのルート。空はマイミュージックのみ。</summary>
    public string[] LibraryExplorerRoots { get; set; } = [];

    /// <summary>
    /// 旧 F10 お気に入り（移行用）。起動時に <see cref="LibraryExplorerRoots"/> へマージして空にする。
    /// </summary>
    public string[] LibraryFavorites { get; set; } = [];

    /// <summary>VST3 検索フォルダ。空ならスキャナ既定。</summary>
    public string[] Vst3SearchPaths { get; set; } = [];

    /// <summary>
    /// Cubase / Nuendo の vst3plugins.xml をスキャン列挙の合流と種別取得に使うか。
    /// 既定オフ（無い環境と同じ経路で確認できるようにする）。他マシン配布用ではない。
    /// </summary>
    public bool Vst3UseSteinbergHostCache { get; set; }

    /// <summary>
    /// VST インサート選択ツリーの手繰り方。<c>vendor</c>（メーカー）／<c>category</c>（種別）。空は vendor。
    /// </summary>
    public string VstInsertPickerGroupBy { get; set; } = "vendor";

    /// <summary>
    /// 永続化した「スロット番号＋プラグイン＋パラメータ」（最大 8。空要素は未設定）。
    /// タブを閉じても、別波形を新規オープンしたとき同じスロットに同じプラグイン／パラメータが有効になる。
    /// </summary>
    public VstInsertSlotSnapshot[] DefaultVstInserts { get; set; } = [];

    /// <summary>
    /// インサート 1–8 の組を名前付きで覚えるプリセット一覧。
    /// </summary>
    public VstInsertChainPreset[] VstInsertChainPresets { get; set; } = [];

    /// <summary>F10 左のフォルダツリー幅。0 以下は既定。</summary>
    public double LibraryExplorerWidth { get; set; }

    /// <summary>F10 このPCの高さ比（ツリーとの合計に対するこのPC側）。0 以下は半分。</summary>
    public double LibraryFavoritesSplit { get; set; }

    /// <summary>
    /// F10 このPCペイン（エクスプローラーエリア）を畳んでいるか。
    /// 既定は false＝開いた状態。ユーザーが畳む／開いたあとはその状態を覚える。
    /// 高さ比 <see cref="LibraryFavoritesSplit"/> とは別（旧く 0＝畳みと兼用していたのを分離）。
    /// </summary>
    public bool LibraryThisPcPaneCollapsed { get; set; }

    /// <summary>終了時のタイル表示。off / vertical / horizontal / grid。タブが 2 未満なら起動時は無視。</summary>
    public string WaveformTileArrange { get; set; } = string.Empty;

    /// <summary>
    /// 複数ファイルを開いたあとの並べ方。空／off はタブのまま（手動タイル）。
    /// vertical / horizontal / grid で読み込み後にタイルする。
    /// </summary>
    public string MultiFileArrange { get; set; } = string.Empty;

    /// <summary>
    /// ファイル無しで起動したときのレイアウト。f9–f12（既定 F12）。
    /// 旧値 editor／player／compact／waveform／analyzers も読む。引数起動には使わない。
    /// </summary>
    public string LaunchMode { get; set; } = string.Empty;

    public bool WaapiKeepTarget { get; set; }

    public string WaapiKeptTargetPath { get; set; } = string.Empty;

    public string WaapiKeptTargetProjectFilePath { get; set; } = string.Empty;

    public bool WaapiAutoActive { get; set; } = true;

    /// <summary>Play -E（Wwise Play post-exit）。既定オフ。</summary>
    public bool WaapiPlayPostExit { get; set; }

    /// <summary>WAAPI エリアの表示。既定オフ。</summary>
    public bool WaapiPanelVisible { get; set; }

    public string WaapiLastProjectName { get; set; } = string.Empty;

    public string WaapiLastProjectFilePath { get; set; } = string.Empty;

    public string WaapiOutputDirectory { get; set; } = string.Empty;

    /// <summary>Wwise EXPORT の Prefetch Length（ms）。先頭 Segment（Zero Latency）に書く。既定 500。</summary>
    public int WwisePrefetchLengthMs { get; set; } = WwiseTrackTiming.DefaultPrefetchLengthMs;

    /// <summary>Wwise EXPORT の Look-ahead Time（ms）。2 本目以降に書く。既定 500。</summary>
    public int WwiseLookAheadTimeMs { get; set; } = WwiseTrackTiming.DefaultLookAheadTimeMs;

    /// <summary>ファイル名の頭に付ける色。空はマーカーなし。件数の上限は無い。</summary>
    public FileNameColorRule[] FileNameColorRules { get; set; } = [];

    /// <summary>右クリックでファイルに直接付けた色。ファイル名ルールより優先する。</summary>
    public FileNameColorAssignment[] FileNameColorAssignments { get; set; } = [];

    /// <summary>旧版の一括色。テーマ別へ移したあと使わない。</summary>
    public Dictionary<string, string>? Colors { get; set; }

    /// <summary>ライト配色の上書き。#RRGGBB。無いキーは既定。</summary>
    public Dictionary<string, string>? ColorsLight { get; set; }

    /// <summary>ダーク配色の上書き。#RRGGBB。無いキーは既定。</summary>
    public Dictionary<string, string>? ColorsDark { get; set; }

    public AudioOutputSettings ToAudioOutputSettings() =>
        ResolvedSpeaker().ToAudioOutputSettings();

    public void ApplyAudioOutput(AudioOutputSettings settings)
    {
        var speaker = ResolvedSpeaker();
        speaker.ApplyAudioOutput(settings);
        MirrorActiveSpeaker();
    }

    public double ResolvedLoudnessTargetLufs() =>
        LoudnessMeterEngine.ClampTargetLufs(LoudnessTargetLufs);

    public Domain.NormalizeMode ResolvedNormalizeMode() =>
        NormalizeMode switch
        {
            (int)Domain.NormalizeMode.Rms => Domain.NormalizeMode.Rms,
            (int)Domain.NormalizeMode.Loudness => Domain.NormalizeMode.Loudness,
            _ => Domain.NormalizeMode.Peak,
        };

    public double ResolvedNormalizeTargetPeakDb() =>
        Audio.NormalizeAnalyzer.SnapLevelDb(NormalizeTargetPeakDb);

    public double ResolvedNormalizeTargetRmsDb() =>
        Audio.NormalizeAnalyzer.SnapLevelDb(NormalizeTargetRmsDb);

    public double ResolvedNormalizeTargetLufs() =>
        Audio.NormalizeAnalyzer.SnapLufs(
            double.IsFinite(NormalizeTargetLufs)
                ? NormalizeTargetLufs
                : LoudnessMeterEngine.DefaultTargetLufs);

    public void ApplyNormalizeTargets(
        Domain.NormalizeMode mode,
        double targetPeakDb,
        double targetRmsDb,
        double targetLufs,
        string? activePresetId = null)
    {
        NormalizeMode = (int)mode;
        NormalizeTargetPeakDb = Audio.NormalizeAnalyzer.SnapLevelDb(targetPeakDb);
        NormalizeTargetRmsDb = Audio.NormalizeAnalyzer.SnapLevelDb(targetRmsDb);
        NormalizeTargetLufs = Audio.NormalizeAnalyzer.SnapLufs(targetLufs);
        if (activePresetId is not null)
        {
            ActiveNormalizePresetId = activePresetId;
        }
    }

    /// <summary>ノーマライズダイアログの直前状態を設定へ書いてディスクへ残す。</summary>
    public void SaveNormalizeDialogState(
        Domain.NormalizeMode mode,
        double targetPeakDb,
        double targetRmsDb,
        double targetLufs,
        string? activePresetId = null)
    {
        ApplyNormalizeTargets(mode, targetPeakDb, targetRmsDb, targetLufs, activePresetId);
        AppStorage.Save();
    }

    public void ApplyChannelConvertPresetId(string? activePresetId)
    {
        if (activePresetId is not null)
        {
            ActiveChannelConvertPresetId = activePresetId;
        }
    }

    public void SaveChannelConvertDialogState(string? activePresetId = null)
    {
        ApplyChannelConvertPresetId(activePresetId);
        AppStorage.Save();
    }

    public void ApplySampleRateDialogState(bool headerOnly)
    {
        SampleRateHeaderOnly = headerOnly;
    }

    public void SaveSampleRateDialogState(bool headerOnly)
    {
        ApplySampleRateDialogState(headerOnly);
        AppStorage.Save();
    }

    public double ResolvedMonitorDimDb() =>
        PlaybackSampleProvider.ClampMonitorDimDb(MonitorDimDb);

    public double ResolvedMonitorLowCutHz() =>
        PlaybackSampleProvider.ClampMonitorLowCutHz(MonitorLowCutHz);

    public double ResolvedSilentSkipThresholdDb() =>
        global::MgaSonicAnvil.Audio.SilentSkip.ClampThresholdDb(SilentSkipThresholdDb);

    public int ResolvedSilentSkipRecordPadMs() =>
        global::MgaSonicAnvil.Audio.SilentSkip.ClampRecordPadMs(SilentSkipRecordPadMs);

    public int ResolvedClickGuardFadeMs() =>
        global::MgaSonicAnvil.Audio.ClickGuard.ClampFadeMs(ClickGuardFadeMs);

    public int ResolvedVideoProxyRetentionDays() =>
        VideoProxy.ClampRetentionDays(VideoProxyRetentionDays);

    public int ResolvedWwisePrefetchLengthMs() =>
        WwiseTrackTiming.ClampPrefetchLengthMs(WwisePrefetchLengthMs);

    public int ResolvedWwiseLookAheadTimeMs() =>
        WwiseTrackTiming.ClampLookAheadTimeMs(WwiseLookAheadTimeMs);

    public void ApplyFileNameColorRules(IEnumerable<FileNameColorRule>? rules) =>
        FileNameColorRules = global::MgaSonicAnvil.Config.FileNameColorRules.Normalize(rules);

    public SpeakerPreset ResolvedSpeaker()
    {
        EnsureSpeakerPresets();
        return FindSpeaker(ActiveSpeakerPresetId) ?? SpeakerPresets[0];
    }

    public string[] ResolvedVisibleSpeakerIds()
    {
        EnsureSpeakerPresets();
        return SpeakerPreset.NormalizeVisibleIds(VisibleSpeakerPresetIds, SpeakerPresets);
    }

    public void ApplyVisibleSpeakerIds(IEnumerable<string> ids)
    {
        EnsureSpeakerPresets();
        VisibleSpeakerPresetIds = SpeakerPreset.NormalizeVisibleIds(ids, SpeakerPresets);
    }

    public SpeakerPreset[] MenuSpeakers()
    {
        EnsureSpeakerPresets();
        return SpeakerPreset.FilterMenu(SpeakerPresets, ResolvedVisibleSpeakerIds(), ActiveSpeakerPresetId);
    }

    public ChannelLayout ResolvedRecordLayout() => ResolvedSpeaker().ToLayout();

    public ChannelLayout ResolvedPlaybackLayout() => ResolvedSpeaker().ToLayout();

    public int[] ResolvedRecordInputMap() => ResolvedSpeaker().RecordInputMap ?? [];

    public int[] ResolvedPlaybackOutputMap() => ResolvedSpeaker().PlaybackOutputMap ?? [];

    public int[] ResolvedFileChannelMap() => ResolvedSpeaker().FileChannelMap ?? [];

    public string ResolvedRecordDeviceId()
    {
        var output = ToAudioOutputSettings();
        return AudioCaptureFactory.ResolveRecordDeviceId(output.Api, output.DeviceId);
    }

    public SpeakerPreset? FindSpeaker(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || SpeakerPresets is not { Length: > 0 })
        {
            return null;
        }

        foreach (var preset in SpeakerPresets)
        {
            if (preset.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            {
                return preset;
            }
        }

        return null;
    }

    public void ReplaceSpeakerPresets(IEnumerable<SpeakerPreset> presets, string? activeId)
    {
        var saved = presets as SpeakerPreset[] ?? presets.ToArray();
        ActiveSpeakerPresetId = activeId ?? string.Empty;
        SpeakerPresets = SpeakerPreset.MergeCatalog(saved);
        ActiveSpeakerPresetId = SpeakerPreset.ResolveActiveId(SpeakerPresets, ActiveSpeakerPresetId, saved);
        MirrorActiveSpeaker();
    }

    public static AppSettings CreateDefault()
    {
        var settings = new AppSettings { SettingsGeneration = CurrentGeneration };
        settings.EnsureSpeakerPresets();
        settings.EnsureLayoutPresets();
        return settings;
    }

    /// <summary>カタログを正本にし、保存済みのデバイスとマップを載せる。</summary>
    public void EnsureSpeakerPresets()
    {
        var saved = SpeakerPresets is { Length: > 0 } ? SpeakerPresets : SpeakerPreset.CreateCatalog();
        SpeakerPresets = SpeakerPreset.MergeCatalog(saved);
        if (FindSpeaker(ActiveSpeakerPresetId) is null)
        {
            ActiveSpeakerPresetId = SpeakerPreset.ResolveActiveId(
                SpeakerPresets,
                ActiveSpeakerPresetId,
                saved);
        }

        if (FindSpeaker(ActiveSpeakerPresetId) is null)
        {
            ActiveSpeakerPresetId = SpeakerPreset.DefaultId;
        }

        MirrorActiveSpeaker();
    }

    private void MirrorActiveSpeaker()
    {
        var speaker = FindSpeaker(ActiveSpeakerPresetId) ?? (SpeakerPresets is { Length: > 0 } ? SpeakerPresets[0] : null);
        if (speaker is null)
        {
            return;
        }

        AudioApi = speaker.AudioApi ?? "WaveOut";
        AudioDeviceId = speaker.AudioDeviceId ?? string.Empty;
        RecordInputMap = [.. speaker.RecordInputMap ?? []];
        PlaybackOutputMap = [.. speaker.PlaybackOutputMap ?? []];
        FileChannelMap = [.. speaker.FileChannelMap ?? []];
        RecordLayout = speaker.Id;
        PlaybackLayout = speaker.Id;
    }

    public int ResolvedDefaultSampleRate() => DefaultAudioFormat.ClampSampleRate(DefaultSampleRate);

    public int ResolvedDefaultBitsPerSample() => DefaultAudioFormat.ClampBitDepth(DefaultBitsPerSample);

    public ChannelLayout ResolvedDefaultChannelLayout() =>
        ResolveAudioFormatSpec(DefaultSampleRate, DefaultBitsPerSample, DefaultChannelLayout).Layout;

    public DefaultAudioFormat.Spec ResolvedDefaultAudioFormat() =>
        ResolveAudioFormatSpec(DefaultSampleRate, DefaultBitsPerSample, DefaultChannelLayout);

    public DefaultAudioFormat.Spec ResolvedLastNewAudioFormat() =>
        ResolveAudioFormatSpec(
            LastNewSampleRate == 0 ? DefaultSampleRate : LastNewSampleRate,
            LastNewBitsPerSample == 0 ? DefaultBitsPerSample : LastNewBitsPerSample,
            string.IsNullOrWhiteSpace(LastNewChannelLayout) ? DefaultChannelLayout : LastNewChannelLayout);

    public DefaultAudioFormat.Spec ResolveAudioFormatSpec(
        int sampleRate,
        int bitsPerSample,
        string? channelLayoutId)
    {
        EnsureSpeakerPresets();
        var visible = ResolvedVisibleSpeakerIds();
        if (FindSpeaker(channelLayoutId) is { } preset
            && visible.Contains(preset.Id, StringComparer.OrdinalIgnoreCase))
        {
            return new(
                DefaultAudioFormat.ClampSampleRate(sampleRate),
                DefaultAudioFormat.ClampBitDepth(bitsPerSample),
                preset.ToLayout());
        }

        return DefaultAudioFormat.Resolve(sampleRate, bitsPerSample, channelLayoutId, visible);
    }

    public void RememberNewAudioFormat(DefaultAudioFormat.Spec format)
    {
        LastNewSampleRate = format.SampleRate;
        LastNewBitsPerSample = format.BitsPerSample;
        LastNewChannelLayout = format.Layout.Id;
    }

    public WindowLayoutSlot ResolvedLaunchMode() => AppLaunchModes.Parse(LaunchMode);

    public WindowLayoutPreset ResolvedLayoutPreset(WindowLayoutSlot slot)
    {
        var stored = slot switch
        {
            WindowLayoutSlot.F3 => LayoutPresetF3,
            WindowLayoutSlot.F9 => LayoutPresetF9,
            WindowLayoutSlot.F10 => LayoutPresetF10,
            WindowLayoutSlot.F11 => LayoutPresetF11,
            _ => LayoutPresetF12,
        };
        if (stored is null)
        {
            return WindowLayoutPreset.CreateDefault(slot);
        }

        // 旧ファイルで欠落した文字列／新規項目は既定に寄せる（Clone して破壊しない）。
        var copy = stored.Clone();
        var defaults = WindowLayoutPreset.CreateDefault(slot);
        if (string.IsNullOrWhiteSpace(copy.FullscreenMode))
        {
            copy.FullscreenMode = defaults.FullscreenMode;
        }

        if (string.IsNullOrWhiteSpace(copy.AnalyzerDock))
        {
            copy.AnalyzerDock = "Bottom";
        }

        if (string.IsNullOrWhiteSpace(copy.TransportToolbarDock))
        {
            copy.TransportToolbarDock = defaults.TransportToolbarDock;
        }

        if (string.IsNullOrWhiteSpace(copy.TransportToolbarAlign))
        {
            copy.TransportToolbarAlign = defaults.TransportToolbarAlign;
        }

        copy.ShowStatusBar ??= defaults.ShowStatusBar;
        // ライブラリ列は設定に出さないため、常にスロット既定へ寄せる。
        copy.ShowLibraryAndFavorites = defaults.ShowLibraryAndFavorites;
        // F3 は設定画面にプリセット編集を持たないため、旧 settings.json の "Off" が残っていても既定トグルを使う。
        if (slot == WindowLayoutSlot.F3)
        {
            copy.FullscreenMode = defaults.FullscreenMode;
            copy.FullscreenToggleStartsOn = defaults.FullscreenToggleStartsOn;
        }

        return copy;
    }

    public void ApplyLayoutPreset(WindowLayoutSlot slot, WindowLayoutPreset preset)
    {
        var copy = preset.Clone();
        copy.ShowLibraryAndFavorites = WindowLayoutPreset.CreateDefault(slot).ShowLibraryAndFavorites;

        switch (slot)
        {
            case WindowLayoutSlot.F3:
                LayoutPresetF3 = copy;
                break;
            case WindowLayoutSlot.F9:
                LayoutPresetF9 = copy;
                break;
            case WindowLayoutSlot.F10:
                LayoutPresetF10 = copy;
                break;
            case WindowLayoutSlot.F11:
                LayoutPresetF11 = copy;
                break;
            default:
                LayoutPresetF12 = copy;
                break;
        }
    }

    public void EnsureLayoutPresets()
    {
        LayoutPresetF3 ??= WindowLayoutPreset.CreateDefault(WindowLayoutSlot.F3);
        LayoutPresetF9 ??= WindowLayoutPreset.CreateDefault(WindowLayoutSlot.F9);
        LayoutPresetF10 ??= WindowLayoutPreset.CreateDefault(WindowLayoutSlot.F10);
        LayoutPresetF11 ??= WindowLayoutPreset.CreateDefault(WindowLayoutSlot.F11);
        LayoutPresetF12 ??= WindowLayoutPreset.CreateDefault(WindowLayoutSlot.F12);
    }

    public const int LayerMusicFadeSecondsMin = 1;
    public const int LayerMusicFadeSecondsMax = 60;

    public int ResolvedLayerMusicFadeSeconds() =>
        Math.Clamp(LayerMusicFadeSeconds, LayerMusicFadeSecondsMin, LayerMusicFadeSecondsMax);

    public void ApplyLayerMusicFadeSeconds(int seconds) =>
        LayerMusicFadeSeconds = Math.Clamp(
            seconds,
            LayerMusicFadeSecondsMin,
            LayerMusicFadeSecondsMax);

    public string ResolvedWallpaperPath() =>
        string.IsNullOrWhiteSpace(WallpaperPath) ? string.Empty : WallpaperPath.Trim();

    public double ResolvedWallpaperOpacity() => ClampWallpaperOpacity(WallpaperOpacity);

    public int ResolvedBackgroundAnimationSpeedPercent() =>
        ClampBackgroundAnimationSpeedPercent(BackgroundAnimationSpeedPercent);

    /// <summary>1.0 が既定速度。大きいほど速い。</summary>
    public double ResolvedBackgroundAnimationSpeed() =>
        ResolvedBackgroundAnimationSpeedPercent() / 100d;

    /// <summary>基準秒数を速度で割る（速いほど短く）。</summary>
    public double ScaleBackgroundAnimationSeconds(double baseSeconds) =>
        baseSeconds / Math.Max(0.01, ResolvedBackgroundAnimationSpeed());

    public static int ClampBackgroundAnimationSpeedPercent(int percent) =>
        Math.Clamp(percent, BackgroundAnimationSpeedPercentMin, BackgroundAnimationSpeedPercentMax);

    public static string FormatBackgroundAnimationSpeedPercent(int percent) =>
        ClampBackgroundAnimationSpeedPercent(percent)
            .ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>速度（%）を 5 刻みで動かし、範囲に収める。</summary>
    public static int NudgeBackgroundAnimationSpeedPercent(int currentPercent, int direction)
    {
        var current = ClampBackgroundAnimationSpeedPercent(currentPercent);
        if (direction == 0)
        {
            return current;
        }

        const int step = 5;
        return ClampBackgroundAnimationSpeedPercent(current + (direction > 0 ? step : -step));
    }

    public double ResolvedControlCornerRadius() => ClampControlCornerRadius(ControlCornerRadius);

    public static double ClampControlCornerRadius(double radius) =>
        double.IsFinite(radius)
            ? Math.Clamp(radius, ControlCornerRadiusMin, ControlCornerRadiusMax)
            : ControlCornerRadiusDefault;

    public static string FormatControlCornerRadius(double radius) =>
        ClampControlCornerRadius(radius).ToString("0.#", System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>角丸を 1 刻みで動かし、範囲に収める。</summary>
    public static double NudgeControlCornerRadius(double current, int direction)
    {
        var value = ClampControlCornerRadius(current);
        if (direction == 0)
        {
            return value;
        }

        return ClampControlCornerRadius(value + (direction > 0 ? 1 : -1));
    }

    public static double ClampWallpaperOpacity(double opacity) =>
        double.IsFinite(opacity) ? Math.Clamp(opacity, 0, 1) : WallpaperOpacityDefault;

    public static string FormatWallpaperOpacityPercent(double opacity) =>
        Math.Round(ClampWallpaperOpacity(opacity) * 100d).ToString("0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>不透明度（%）を 1 刻みで動かし、0〜100 に収める。</summary>
    public static int NudgeWallpaperOpacityPercent(int currentPercent, int direction)
    {
        var current = Math.Clamp(currentPercent, 0, 100);
        if (direction == 0)
        {
            return current;
        }

        return Math.Clamp(current + (direction > 0 ? 1 : -1), 0, 100);
    }

    public int ResolvedUiScalePercent() => UiScale.ClampPercent(UiScalePercent);

    public double ResolvedUiScale() => UiScale.FactorFrom(UiScalePercent);

    public int ResolvedTransportToolbarIconScalePercent() =>
        TransportToolbarIconScale.ClampPercent(TransportToolbarIconScalePercent);

    public double ResolvedTransportToolbarIconScale() =>
        TransportToolbarIconScale.FactorFrom(TransportToolbarIconScalePercent);

    public SpectrogramColorPalette ResolvedSpectrogramColorPalette() =>
        SpectrogramColorPalettes.Parse(SpectrogramColorPalette);

    public void ApplySpectrogramColorPalette(SpectrogramColorPalette palette) =>
        SpectrogramColorPalette = SpectrogramColorPalettes.Format(palette);

    public FadeShape ResolvedFadeInCurve() => FadeCurves.ParseStored(DefaultFadeInCurve);

    public FadeShape ResolvedFadeOutCurve() => FadeCurves.ParseStored(DefaultFadeOutCurve);

    public void ApplyDefaultFades(FadeShape fadeIn, FadeShape fadeOut)
    {
        DefaultFadeInCurve = fadeIn.ToString();
        DefaultFadeOutCurve = fadeOut.ToString();
    }

    public Mp3EncodeOptions ToMp3EncodeOptions() =>
        new(Mp3BitRate, LameExePath ?? string.Empty, Mp3Encode.ResolveLameOptions(LameOptions));

    public Mp3SpeakerMix ToMp3SpeakerMix() =>
        new(ResolvedSpeaker().Channels, ResolvedFileChannelMap());

    public LibraryFileColumn[] ResolvedLibraryListColumnsWave()
    {
        MigrateLegacyLibraryListColumns();
        return LibraryColumnFilter.ResolveWave(LibraryListColumnsWave);
    }

    public LibraryFileColumn[] ResolvedLibraryListColumnsMp3()
    {
        MigrateLegacyLibraryListColumns();
        return LibraryColumnFilter.ResolveMp3(LibraryListColumnsMp3);
    }

    public LibraryFileColumn[] ResolvedLibraryListColumnsVideo()
    {
        MigrateLegacyLibraryListColumns();
        return LibraryColumnFilter.ResolveVideo(LibraryListColumnsVideo);
    }

    public LibraryFileColumn[] ResolvedLibraryListColumnsMixed()
    {
        MigrateLegacyLibraryListColumns();
        return LibraryColumnFilter.ResolveMixed(
            LibraryListColumnsMixed,
            ResolvedLibraryListColumnsWave(),
            ResolvedLibraryListColumnsMp3(),
            ResolvedLibraryListColumnsVideo());
    }

    public void ApplyLibraryListColumnsWave(IEnumerable<LibraryFileColumn> columns)
    {
        MigrateLegacyLibraryListColumns();
        LibraryListColumnsWave = LibraryColumnFilter.Serialize(columns, LibraryColumnFilter.WaveDefaults);
        LibraryListColumnsMixed = [];
        LibraryListColumns = [];
    }

    public void ApplyLibraryListColumnsMp3(IEnumerable<LibraryFileColumn> columns)
    {
        MigrateLegacyLibraryListColumns();
        LibraryListColumnsMp3 = LibraryColumnFilter.Serialize(columns, LibraryColumnFilter.Mp3Defaults);
        LibraryListColumnsMixed = [];
        LibraryListColumns = [];
    }

    /// <summary>Wave / MP3 / Video を更新し、混在のユーザー記憶を捨てて和集合へ戻す。</summary>
    public void ApplyLibraryListColumnPresets(
        IEnumerable<LibraryFileColumn> waveColumns,
        IEnumerable<LibraryFileColumn> mp3Columns,
        IEnumerable<LibraryFileColumn> videoColumns)
    {
        LibraryListColumnsWave = LibraryColumnFilter.Serialize(waveColumns, LibraryColumnFilter.WaveDefaults);
        LibraryListColumnsMp3 = LibraryColumnFilter.Serialize(mp3Columns, LibraryColumnFilter.Mp3Defaults);
        LibraryListColumnsVideo = LibraryColumnFilter.Serialize(videoColumns, LibraryColumnFilter.VideoDefaults);
        LibraryListColumnsMixed = [];
        LibraryListColumns = [];
    }

    public void ApplyLibraryListColumnPresets(
        IEnumerable<LibraryFileColumn> waveColumns,
        IEnumerable<LibraryFileColumn> mp3Columns,
        IEnumerable<LibraryFileColumn> videoColumns,
        IEnumerable<LibraryFileColumn> mixedColumns)
    {
        LibraryListColumnsWave = LibraryColumnFilter.Serialize(waveColumns, LibraryColumnFilter.WaveDefaults);
        LibraryListColumnsMp3 = LibraryColumnFilter.Serialize(mp3Columns, LibraryColumnFilter.Mp3Defaults);
        LibraryListColumnsVideo = LibraryColumnFilter.Serialize(videoColumns, LibraryColumnFilter.VideoDefaults);
        LibraryListColumnsMixed = LibraryColumnFilter.Serialize(
            mixedColumns,
            LibraryColumnFilter.MixedDefaults);
        LibraryListColumns = [];
    }

    private void MigrateLegacyLibraryListColumns()
    {
        if (LibraryListColumnsWave.Length > 0
            || LibraryListColumnsMp3.Length > 0
            || LibraryListColumnsVideo.Length > 0)
        {
            return;
        }

        if (LibraryListColumns.Length == 0)
        {
            return;
        }

        if (LibraryColumnFilter.IsLegacyDefaultStored(LibraryListColumns))
        {
            LibraryListColumns = [];
            return;
        }

        LibraryListColumnsWave = LibraryListColumns;
        LibraryListColumnsMp3 = LibraryListColumns;
        LibraryListColumns = [];
    }

    public LibraryPlaylistWaveformSize ResolvedLibraryPlaylistWaveformSizeWave() =>
        LibraryPlaylistWaveformSizes.Parse(LibraryPlaylistWaveformSizeWave, LibraryPlaylistWaveformSize.L);

    public LibraryPlaylistWaveformSize ResolvedLibraryPlaylistWaveformSizeMp3() =>
        LibraryPlaylistWaveformSizes.Parse(LibraryPlaylistWaveformSizeMp3, LibraryPlaylistWaveformSize.L);

    public void ApplyLibraryPlaylistWaveformSizeWave(LibraryPlaylistWaveformSize size) =>
        LibraryPlaylistWaveformSizeWave = LibraryPlaylistWaveformSizes.Format(size);

    public void ApplyLibraryPlaylistWaveformSizeMp3(LibraryPlaylistWaveformSize size) =>
        LibraryPlaylistWaveformSizeMp3 = LibraryPlaylistWaveformSizes.Format(size);

    public LibraryFileGroup ResolvedLibraryListGroup() =>
        LibraryFileList.ParseGroup(LibraryListGroup);

    public void ApplyLibraryListGroup(LibraryFileGroup group) =>
        LibraryListGroup = LibraryFileList.SerializeGroup(group);

    public LibraryPlaylistSort ResolvedLibraryListSort()
    {
        if (string.IsNullOrWhiteSpace(LibraryListSortColumn))
        {
            return new LibraryPlaylistSort(LibraryFileColumn.Album, LibrarySortDirection.Ascending);
        }

        if (string.Equals(LibraryListSortColumn, "None", StringComparison.OrdinalIgnoreCase))
        {
            return new LibraryPlaylistSort(null, LibrarySortDirection.Ascending);
        }

        var column = Enum.TryParse(LibraryListSortColumn, ignoreCase: true, out LibraryFileColumn parsed)
            ? parsed
            : LibraryFileColumn.Album;
        var direction = string.Equals(
            LibraryListSortDirection,
            nameof(LibrarySortDirection.Descending),
            StringComparison.OrdinalIgnoreCase)
            ? LibrarySortDirection.Descending
            : LibrarySortDirection.Ascending;
        return new LibraryPlaylistSort(column, direction);
    }

    public void ApplyLibraryListSort(LibraryPlaylistSort sort)
    {
        if (sort.Column is not LibraryFileColumn column)
        {
            LibraryListSortColumn = "None";
            LibraryListSortDirection = string.Empty;
            return;
        }

        if (column == LibraryFileColumn.Album && sort.Direction == LibrarySortDirection.Ascending)
        {
            LibraryListSortColumn = string.Empty;
            LibraryListSortDirection = string.Empty;
            return;
        }

        LibraryListSortColumn = column.ToString();
        LibraryListSortDirection = sort.Direction.ToString();
    }

    public string ResolvedLibraryExplorerPath() =>
        LibraryExplorerPaths.Resolve(LibraryExplorerPath);

    public void ApplyLibraryExplorerPath(string path) =>
        LibraryExplorerPath = LibraryExplorerPaths.Resolve(path);

    public string[] ResolvedLibraryExplorerRoots() =>
        LibraryExplorerPaths.ResolveRoots(LibraryExplorerRoots);

    public void ApplyLibraryExplorerRoots(IEnumerable<string> roots) =>
        LibraryExplorerRoots = LibraryExplorerPaths.SerializeRoots(roots);

    public string[] ResolvedLibraryExplorerExpanded() =>
        LibraryExplorerPaths.ResolveExpanded(LibraryExplorerExpanded);

    public void ApplyLibraryExplorerExpanded(IEnumerable<string> paths) =>
        LibraryExplorerExpanded = LibraryExplorerPaths.SerializeExpanded(paths);

    public string[] ResolvedLibraryThisPcExpanded() =>
        LibraryThisPcPaths.ResolveExpanded(LibraryThisPcExpanded);

    public void ApplyLibraryThisPcExpanded(IEnumerable<string> paths) =>
        LibraryThisPcExpanded = LibraryThisPcPaths.SerializeExpanded(paths);

    public string[] ResolvedLibraryFavoritePaths() =>
        LibraryFavoritePaths.Resolve(LibraryFavorites);

    public void ApplyLibraryFavoritePaths(IEnumerable<string> paths) =>
        LibraryFavorites = LibraryFavoritePaths.Serialize(paths);

    public string[] ResolvedVst3SearchPaths() =>
        Vst3SearchPathList.Resolve(Vst3SearchPaths);

    public void ApplyVst3SearchPaths(IEnumerable<string> paths) =>
        Vst3SearchPaths = Vst3SearchPathList.Resolve(paths);
}

[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(WindowLayoutPreset))]
[JsonSerializable(typeof(SpeakerPreset))]
[JsonSerializable(typeof(SpeakerPreset[]))]
[JsonSerializable(typeof(FileNameColorRule))]
[JsonSerializable(typeof(FileNameColorRule[]))]
[JsonSerializable(typeof(FileNameColorAssignment))]
[JsonSerializable(typeof(FileNameColorAssignment[]))]
[JsonSerializable(typeof(OpenDocumentSnapshot))]
[JsonSerializable(typeof(OpenDocumentSnapshot[]))]
[JsonSerializable(typeof(VstInsertSlotSnapshot))]
[JsonSerializable(typeof(VstInsertSlotSnapshot[]))]
[JsonSerializable(typeof(VstInsertChainPreset))]
[JsonSerializable(typeof(VstInsertChainPreset[]))]
[JsonSerializable(typeof(NormalizePreset))]
[JsonSerializable(typeof(NormalizePreset[]))]
[JsonSerializable(typeof(ChannelConvertPreset))]
[JsonSerializable(typeof(ChannelConvertPreset[]))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal partial class AppSettingsJsonContext : JsonSerializerContext;
