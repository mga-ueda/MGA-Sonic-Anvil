using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

/// <summary>F10 上段。左フォルダツリー、中央リスト、右ヘッダ構造。ジャケットは背面のぼかしだけ。</summary>
internal sealed partial class LibraryBrowserView : UserControl
{
    /// <summary>色抽出用の縮小長辺。ピクセル数はごく少ない。</summary>
    internal const int GlowSampleEdge = 12;
    internal const double GlowDriftScaleFrom = 1.08;
    internal const double GlowDriftScaleTo = 1.22;
    internal const double GlowDriftX = 72;
    internal const double GlowDriftY = 52;
    internal const double GlowDriftScaleSeconds = 11;
    internal const double GlowDriftXSeconds = 9;
    internal const double GlowDriftYSeconds = 13;
    internal const int GlowDriftFrameRate = 16;
    /// <summary>
    /// 全画面ウォッシュのキャッシュ解像度。1 だとクロスフェードのたびに巨大ビットマップを作り直す。
    /// 上げると階調の帯が減るが、ピクセル数は二乗で増える。
    /// </summary>
    internal const double GlowCacheRenderAtScale = 0.5;
    /// <summary>
    /// ウォッシュのレイアウト寸法。ウィンドウサイズには追従させない。
    /// 追従すると BitmapCache がモード切替（F11／F12 → F10／F9）のたびに全面を描き直す。
    /// </summary>
    internal const double GlowCacheWidth = 1600;
    internal const double GlowCacheHeight = 900;
    internal const double GlowCrossfadeSeconds = 1;
    internal const int GlowCrossfadeFrameRate = 30;
    internal const int GlowWashTurnSteps = 4;
    internal const double GlowWashTurnSeconds = 20;
    internal const double GlowWashTurnFadeSeconds = 10;
    /// <summary>フルウィンドウの Scale 1.22 とドリフトが端を空けない余白。</summary>
    private const double GlowDriftBleed = 240;
    /// <summary>ツリーとプレイリストで揃える文字サイズ。</summary>
    internal const double LibraryListFontSize = 11;
    /// <summary>セル左右 Margin。</summary>
    internal const double LibraryColumnCellPadX = 8;
    /// <summary>ツリー／お気に入り／プレイリストの選択塗り。ジャケットを透かす。</summary>
    internal static byte LibrarySelectionFillAlpha =>
        PlayerChrome.Get("PlayerSelectionFillBrush", UiTheme.Dark).A;
    /// <summary>同マウスオーバー塗り。選択より濃く、行が判る明るさ。</summary>
    internal static byte LibraryHoverFillAlpha => PlayerChrome.Get("PlayerHoverFillBrush").A;
    /// <summary>列見出し左右 Padding。</summary>
    internal const double LibraryColumnHeaderPadX = 8;
    /// <summary>ソート中の見出しの ▼▲（余白込み）。</summary>
    internal const double LibraryColumnSortPad =
        LibrarySortHeader.MarksGap + ((LibrarySortHeader.MarkMargin + LibrarySortHeader.MarkWidth) * 2);
    internal const double PaneFocusLineHeight = 36;
    internal static byte PaneFocusLineAlpha =>
        PlayerChrome.Get("PlayerPaneFocusLineBrush", UiTheme.Dark).A;

    /// <summary>ペインフォーカスの白いグラデ帯。左上・右上だけ既定の GUI 角丸。</summary>
    internal static CornerRadius PaneFocusTopCorners(double? radius = null) =>
        SelectionBandCorners.Of(SelectionBandEdge.First, radius ?? DesignMetrics.ControlCornerRadius);
    internal const string PlaylistRowBandName = "PlaylistRowBand";

    /// <summary>ツリー子のインデント。選択帯をルート左端へ揃える基準。</summary>
    internal const double TreeChildIndent = 16;
    internal static Color FallbackWashNavy => PlayerChrome.Get("PlayerFallbackWashNavyBrush");
    internal static Color FallbackWashBlue => PlayerChrome.Get("PlayerFallbackWashBlueBrush");
    internal static Color FallbackWashCyan => PlayerChrome.Get("PlayerFallbackWashCyanBrush");
    private static Brush[]? _fallbackWashTurns;
    /// <summary>ジャケット／グロー用デコードの長辺上限。APIC 原寸展開を避ける。</summary>
    private const int ArtworkDecodeMaxEdge = 512;

    /// <summary>グループ枠用。表示サイズに近い長辺に抑え、スクロール中のデコードを軽くする。</summary>
    private const int GroupJacketDecodeMaxEdge = 128;

    private readonly Grid _host = new();
    private readonly Grid _glowHost = new();
    private readonly Border _glowFrom = CreateGlowWashLayer();
    private readonly Border _glowTo = CreateGlowWashLayer();
    private readonly ScaleTransform _glowScale = new(GlowDriftScaleFrom, GlowDriftScaleFrom);
    private readonly TranslateTransform _glowTranslate = new();
    private bool _glowDriftRunning;
    private bool _glowDriftUsesWave;
    private int _glowDriftStartCount;
    private readonly DispatcherTimer _washTurnTimer = new()
    {
        Interval = TimeSpan.FromSeconds(GlowWashTurnSeconds),
    };
    private Brush[] _washTurns = [];
    private int _washTurn;
    private readonly Border _veil = new();
    private readonly Grid _waveGlow = new();
    /// <summary>固定寸法のウォッシュを窓いっぱいに置く。Canvas の要求サイズは 0 なので窓を押し広げない。</summary>
    private readonly Canvas _waveGlowCanvas = new()
    {
        IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
    };
    private readonly Border _waveGlowFrom = CreateGlowWashLayer();
    private readonly Border _waveGlowTo = CreateGlowWashLayer();
    private readonly Border _waveVeil = new();
    /// <summary>
    /// ドリフトするウォッシュの上。比率を保って中央で画面を覆う。タイルにはしない。
    /// </summary>
    private readonly Image _wallpaper = new()
    {
        Stretch = Stretch.UniformToFill,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
        IsHitTestVisible = false,
        Opacity = 0,
        Visibility = Visibility.Collapsed,
        SnapsToDevicePixels = false,
        UseLayoutRounding = false,
    };
    private Brush? _glowWash;
    private readonly ScaleTransform _waveGlowScale = new(GlowDriftScaleFrom, GlowDriftScaleFrom);
    private readonly TranslateTransform _waveGlowTranslate = new();
    private readonly ScaleTransform _waveGlowCover = new(1, 1);
    private Grid? _waveGlowHost;
    private bool _extendGlow;
    private readonly Grid _root = new();
    private readonly ColumnDefinition _treeColumn = new();
    private readonly ColumnDefinition _treeSplitterColumn = new();
    private readonly ColumnDefinition _structureSplitterColumn = new();
    private readonly ColumnDefinition _structureColumn = new();
    private readonly ColumnDefinition _structureTreeColumn = new();
    private readonly ColumnDefinition _structureDetailColumn = new();
    private Grid? _structureBody;
    private readonly RowDefinition _explorerTreeRow = new() { Height = new GridLength(1, GridUnitType.Star) };
    private readonly RowDefinition _favoritesRow = new() { Height = new GridLength(1, GridUnitType.Star) };
    private readonly LibraryHoverSplitter _favoritesSplitter = new();
    private readonly LibraryHoverSplitter _explorerSplitter = new();
    private readonly LibraryHoverSplitter _structureSplitter = new();
    private bool _sidePanesVisible = true;
    private double _sidePanesRememberedWidth;
    /// <summary>ヘッダ情報（構造＋詳細）列の表示。既定オフ。設定に覚える。</summary>
    private bool _headerStructureVisible;
    private readonly TreeView _folderTree = new();
    private readonly TreeView _thisPcTree = new();
    private readonly TextBlock _explorerLabel = new();
    private readonly TextBlock _favoritesLabel = new();
    private readonly MonitorLatchButton _thisPcPaneToggleButton =
        MonitorLatchButton.CreateOption(UiStrings.LibraryThisPcPaneCollapseButton);
    private readonly Grid _thisPcHeader = new();
    private readonly Border _treeFocusLine = CreatePaneFocusLine();
    private readonly Border _favoritesFocusLine = CreatePaneFocusLine();
    private readonly Border _listFocusLine = CreatePaneFocusLine();
    private readonly Border _structureFocusLine = CreatePaneFocusLine();
    private readonly Border _structureDetailFocusLine = CreatePaneFocusLine();
    private readonly Border _playlistBusyEnumerateBadge = CreatePlaylistBusyBadge();
    private readonly Border _playlistBusyWaveformBadge = CreatePlaylistBusyBadge();
    private readonly Border _playlistBusyLoudnessBadge = CreatePlaylistBusyBadge();
    private SolidColorBrush? _playlistBusyEnumerateBack;
    private SolidColorBrush? _playlistBusyWaveformBack;
    private SolidColorBrush? _playlistBusyLoudnessBack;
    private int _playlistBusyEnumerateFadeTicket;
    private int _playlistBusyWaveformFadeTicket;
    private int _playlistBusyLoudnessFadeTicket;
    private const double PlaylistBusyBlinkSeconds = 0.55;
    private const double PlaylistBusyFadeOutSeconds = 0.4;
    private readonly TextBlock _structureLabel = new();
    private readonly TextBlock _structureDetailLabel = new();
    private readonly TreeView _structureTree = new();
    /// <summary>ツリー＋修復パネルを包む。余白クリックはここに届く（StackPanel 内 TreeView は内容高さのみ）。</summary>
    private ScrollViewer? _structureTreeScroll;
    private readonly TextBox _structureDetailBox = new();
    private readonly TreeView _structureXmlTree = new();
    private readonly TextBlock _structureDetailMeta = new();
    private readonly Border _structureErrorBanner = new();
    private readonly TextBlock _structureErrorText = new();
    private readonly StackPanel _structureRepairPanel = new();
    private readonly RoundedButton _structureRepairAskButton = new();
    private readonly StackPanel _structureRepairConfirmPanel = new();
    private readonly TextBlock _structureRepairPrompt = new();
    private readonly RoundedButton _structureRepairAsCopyButton = new();
    private readonly RoundedButton _structureRepairOverwriteButton = new();
    private bool _structureRepairConfirming;
    /// <summary>選択中のうちヘッダ修復対象の WAVE パス（単一／複数）。</summary>
    private IReadOnlyList<string> _structureRepairPaths = Array.Empty<string>();
    private FrameworkElement? _structurePaneHost;
    private string? _structureLoadedPath;
    private WaveStructureDocument? _structureDocument;
    /// <summary>直近に選んだチャンク経路（SelectionKey）。別ファイルでも同チャンクを開く。H で隠すと忘れる。</summary>
    private string[]? _structureRememberedChunkPath;
    /// <summary>見つからず1行目へ退避するとき、記憶を上書きしない。</summary>
    private bool _structureSuppressRemember;
    /// <summary>
    /// プレイリスト↔ヘッダ構造スプリッターのユーザー幅。
    /// 表示中だけ覚え、H で隠す／プレイヤー退出で捨てる。
    /// </summary>
    private double? _structureUserWidth;
    /// <summary>
    /// 自動レイアウトで達した構造ペイン幅の高水位。内容が狭くなっても勝手には下げない。
    /// H トグル／プレイヤー退出で忘れる。
    /// </summary>
    private double _structureAutoHeldWidth;
    /// <summary>和集合チャンク→プレイリスト選択のとき、ヘッダ構造の再構築を抑止する。</summary>
    private bool _suppressHeaderStructureRefresh;
    /// <summary>↑↓ 等の押し込み中／複数選択の和集合はヘッダ解析を保留し、落ち着いてから読む。</summary>
    private bool _headerStructureRefreshDeferred;
    private int _headerStructureRefreshDeferTicket;
    /// <summary>和集合の裏スレッド構築。世代が進んだら結果を捨てる。</summary>
    private int _structureUnionBuildTicket;
    private string? _structureUnionPendingKey;
    /// <summary>全選択など複数選択後、和集合解析まで待つ時間。</summary>
    private static readonly TimeSpan HeaderStructureSettleDelay = TimeSpan.FromMilliseconds(150);
    /// <summary>情報表示に必要な幅の高水位。ノード切替で狭くなっても勝手には下げない。H トグルで忘れる。</summary>
    private double _structureDetailHeldWidth;
    /// <summary>ヘッダ構造ツリー列に必要な幅の高水位。展開が戻っても勝手には下げない。H トグルで忘れる。</summary>
    private double _structureTreeHeldWidth;
    /// <summary>ヘッダ構造ツリーの複数選択（コピー用マーク）。Ctrl+A／Shift範囲／Ctrl個別。</summary>
    private readonly HashSet<TreeViewItem> _structureMultiSelected = [];
    private TreeViewItem? _structureSelectionAnchor;
    private bool _structureRangeBusy;
    /// <summary>ヘッダ構造のナビキー押し中はチャンク選択副作用（詳細／和集合→プレイリスト）を保留する。</summary>
    private bool _structureChunkApplyDeferred;
    private int _structureChunkApplyTicket;
    /// <summary>フォルダツリー＋見出し。ルート登録ドロップの当たり判定用。</summary>
    private FrameworkElement? _explorerDropHost;
    private readonly HashSet<TreeViewItem> _treeMultiSelected = [];
    private readonly HashSet<string> _cutPaths = new(StringComparer.OrdinalIgnoreCase);
    private TreeViewItem? _treeSelectionAnchor;
    private TreeViewItem? _explorerCaret;
    private LibraryFileRow? _playlistCaretRow;
    /// <summary>F4。プレイリストのみ。オンのとき行頭にチェックボックスを出し、操作対象はチェック行。ツリーには出さない。</summary>
    private bool _checkSelectMode;
    private DataGridTemplateColumn? _checkColumn;
    private string[] _explorerRoots = LibraryExplorerPaths.ResolveRoots(null);
    private readonly HashSet<string> _explorerExpanded = new(StringComparer.OrdinalIgnoreCase);
    private bool _treeExpansionBusy;
    private bool _explorerSuppressBringIntoView;
    private readonly ComboBox _groupCombo = new();
    private readonly TextBlock _playlistLabel = new();
    private readonly TextBlock _groupLabel = new();
    private readonly TextBox _explorerSearchBox = new();
    private readonly TextBlock _explorerSearchHint = new();
    private readonly TextBox _playlistSearchBox = new();
    private readonly TextBlock _playlistSearchHint = new();
    private readonly MonitorLatchButton _shuffleLatch = MonitorLatchButton.CreateOption(UiStrings.LabelLibraryShuffle);
    private readonly MonitorLatchButton _autoPlayLatch = MonitorLatchButton.CreateOption(UiStrings.LabelLibraryAutoPlay);
    private readonly MonitorLatchButton _autoPlayNextLatch = MonitorLatchButton.CreateOption(UiStrings.LabelLibraryAutoPlayNext);
    private readonly MonitorLatchButton _checkSelectLatch = MonitorLatchButton.CreateOption(UiStrings.LabelLibraryCheckSelect);
    private readonly LibraryPlaylistShuffle _shuffle = new();
    private bool _shuffleEnabled;
    private bool _shuffleBusy;
    private bool _autoPlayEnabled = true;
    private bool _autoPlayBusy;
    private bool _autoPlayNextEnabled;
    private bool _autoPlayNextBusy;
    private bool _checkSelectBusy;
    private bool _autoLoopEnabled;
    private readonly List<string[]> _playlistSearchGroups = [];
    private readonly List<string[]> _explorerSearchGroups = [];
    private string _explorerSearchCommitted = string.Empty;
    private string _playlistSearchCommitted = string.Empty;
    private int _explorerFocusTicket;
    private int _listFocusTicket;

    /// <summary>
    /// Enter 登録でプレイリストへ移したあと。ツリーの選択項目がフォーカスを取り戻しても戻さない。
    /// 名前変更・削除・F5 の <see cref="FocusExplorer"/> と、ツリーのクリックで外す。
    /// </summary>
    private bool _holdPlaylistFocus;

    private bool _playlistFocusReclaimQueued;

    private bool _playlistFocusReclaiming;

    private int _playlistFocusReclaimCount;

    private DispatcherTimer? _playlistFocusHoldTimer;

    /// <summary>行の組み直しでツリーへ戻されても、この回数まではプレイリストへ戻す。</summary>
    private const int PlaylistFocusReclaimLimit = 48;

    /// <summary>
    /// 左カラム（ライブラリツリー／このPC）で最後にアクティブだったペイン。
    /// プレイリストからの Ctrl+← で戻す先。既定はツリー。
    /// </summary>
    private LibraryPane _lastSideNavPane = LibraryPane.Explorer;

    /// <summary>
    /// いまキーボードフォーカスがある左ナビ（ツリー／このPC）。無しは null。
    /// 獲得時だけ <see cref="SideNavFocusGained"/> を上げる判定に使う。
    /// </summary>
    private LibraryPane? _focusedSideNavPane;
    private HashSet<string>? _explorerVisibleFolders;
    private Dictionary<string, string[]>? _explorerTagTexts;
    /// <summary>トーストに出す打ち込み中の文字。トースト消去と同時に捨てる。</summary>
    private string _explorerTypeahead = "";
    /// <summary>黄背景と ↑↓ 渡り歩き用。Esc まで残す。</summary>
    private string _explorerTypeaheadWalk = "";
    private string _explorerTypeaheadIgnoreText = "";
    private readonly AcrylicToastHost _transferToast = new();
    private readonly AcrylicToastHost _explorerTypeaheadToast = new();
    private readonly HashSet<TreeViewItem> _explorerTypeaheadHighlighted = [];
    private DispatcherTimer? _explorerTypeaheadToastIdleTimer;
    private readonly StackPanel _playlistGroupHost = new() { Orientation = Orientation.Horizontal };
    private readonly DataGrid _grid = new();
    private readonly LibraryVisualStage _visualStage = new();

    /// <summary>B で固定した PDF ページ。静止の背面レイヤー（ドリフトやウォッシュ加工なし）。</summary>
    private readonly Grid _pinnedPdfHost = new()
    {
        Background = Brushes.Black,
        ClipToBounds = true,
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };

    private readonly Image _pinnedPdfImage = new()
    {
        Stretch = Stretch.Uniform,
        IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private readonly Border _pinnedPdfDim = new()
    {
        Background = Brushes.Black,
        Opacity = LibraryVisualStage.StoppedDimOpacity,
        IsHitTestVisible = false,
    };

    private bool _pdfBackgroundPinned;
    private string? _playlistVisualSourcePath;
    private DataGridColumn _groupSpacer = null!;
    private bool _gridScrollHooked;

    /// <summary>
    /// ScrollViewer より手前の ScrollContentPresenter に RequestBringIntoView を付けたか。
    /// DataGrid 側だと ScrollViewer が先に縦オフセットを動かしてしまい、抑止が間に合わない。
    /// </summary>
    private bool _playlistBringIntoViewHooked;
    private readonly Dictionary<LibraryFileColumn, DataGridColumn> _columns = [];
    private readonly Dictionary<LibraryFileColumn, LibrarySortHeader> _sortHeaders = [];
    private CancellationTokenSource? _playlistWaveCts;
    private int _playlistWaveGeneration;
    private Task? _playlistWaveTask;
    private bool _playlistEnumerateBusy;
    private bool _playlistWaveBusy;
    private CancellationTokenSource? _playlistLoudnessCts;
    private int _playlistLoudnessGeneration;
    private Task? _playlistLoudnessTask;
    private bool _playlistLoudnessBusy;
    private LibraryPlaylistWaveformSize _playlistWaveSizeWave = LibraryPlaylistWaveformSize.L;
    private LibraryPlaylistWaveformSize _playlistWaveSizeMp3 = LibraryPlaylistWaveformSize.L;
    private int _defaultSampleRate = DefaultAudioFormat.SampleRate;
    private int _defaultBitsPerSample = DefaultAudioFormat.BitsPerSample;
    private int _defaultChannels = ChannelLayout.Stereo.Channels;
    private ContextMenu? _columnHeaderMenu;
    private int _sortChromeTicket;
    private LibraryFileColumn[] _waveColumns = [.. LibraryColumnFilter.WaveDefaults];
    private LibraryFileColumn[] _mp3Columns = [.. LibraryColumnFilter.Mp3Defaults];
    private LibraryFileColumn[] _videoColumns = [.. LibraryColumnFilter.VideoDefaults];
    private LibraryFileColumn[] _mixedColumns =
        LibraryColumnFilter.Union(
            LibraryColumnFilter.WaveDefaults,
            LibraryColumnFilter.Mp3Defaults,
            LibraryColumnFilter.VideoDefaults);
    private bool _mixedColumnsCustomized;
    private LibraryFileColumn[] _visibleColumns = [.. LibraryColumnFilter.WaveDefaults];
    private bool _columnOrderBusy;
    private int _columnOrderCommitGate;
    private bool _columnChromeFadingOut;
    private int _columnChromeFadeTicket;
    private HashSet<LibraryFileColumn>? _fadingColumnSnapshot;
    private LibraryPlaylistColumnKind _playlistColumnKind = LibraryPlaylistColumnKind.Mixed;
    private bool _syncing;
    private int _syncGeneration;
    private int _playlistSelectionNotifyDepth;
    private bool _playlistSelectionNotifyPending;
    private int _playlistScrollRevealSelectionStamp = int.MinValue;
    private bool _deferActivate;
    /// <summary>
    /// <see cref="CompletePlaylistMoveDefer"/> で <see cref="SessionActivated"/> を起こすか。
    /// ラウドネス列だけの差し替えでは false（再生中の曲頭やり直しを防ぐ）。
    /// </summary>
    private bool _playlistDeferNotifyActivate = true;
    /// <summary>
    /// <see cref="ApplyMoveSelectionFile"/> が延ばした <see cref="_deferActivate"/> の世代。
    /// ScrollIntoView 後の仮想化が SelectedItem を寄せるあいだシアンを守る。
    /// </summary>
    private int _playlistMoveDeferGeneration;

    /// <summary>ナビキー押し続け中、RevealTemporarily を一度だけ出す。</summary>
    private bool _playlistNavRevealArmed;
    /// <summary>
    /// 非選択の連続 Append で <see cref="_deferActivate"/> をネストしたときの深さ。
    /// 各件が「追加前の値」へ戻すと、内側の Idle が true を残してクリック不能になる。
    /// </summary>
    private int _appendActivateDeferDepth;
    private bool _appendActivateDeferRestore;
    private bool _restoreListFocus;
    private int _restoreListFocusGeneration;
    /// <summary>
    /// <see cref="EnsureRowVisible"/> の遅延スクロール調整用。
    /// 選択移動のたびに進め、古い Loaded コールバックが上方向へ巻き戻すのを捨てる。
    /// </summary>
    private int _playlistEnsureVisibleGeneration;

    /// <summary>
    /// Alt+↑／↓ などユーザーがビューポートを動かした世代。
    /// 行差し替えの遅延復元が、その後のスクロールを打ち消さないようにする。
    /// </summary>
    private int _playlistViewportGeneration;

    /// <summary>
    /// 選択を変えずにビューポートだけ動かしたあと true。
    /// RequestBringIntoView／グループ見出し補正が選択行へ引き戻すのを止める。
    /// </summary>
    private bool _playlistViewportBrowse;

    /// <summary>
    /// Alt+↑／↓ で狙った VerticalOffset。
    /// ScrollUnit.Item＋グループ化のレイアウトが view 件数を変えて戻すので、張り直す。
    /// </summary>
    private double? _playlistPinnedOffset;

    private int _playlistRepinGeneration;

    /// <summary>Render／Loaded／ContextIdle の Repin が既に並んでいるとき true。</summary>
    private bool _playlistRepinQueued;

    /// <summary>Idle の最終 Repin 後に pin を外す（Alt 離し後の引き戻し嵐を止める）。</summary>
    private bool _playlistRepinReleasePinWhenIdle;

    /// <summary>
    /// Alt+↑／↓ 押し続け中。sticky 更新と Reveal の再入場を抑え、キー離しで Flush する。
    /// </summary>
    private bool _playlistAltScrollChromeActive;

    /// <summary>同一 Alt スクロールジェスチャで RevealTemporarily を一度だけ出す。</summary>
    private bool _playlistAltScrollRevealArmed;

    /// <summary>キーリピート分を1フレームにまとめるための差分。</summary>
    private int _playlistAltScrollPendingDelta;

    private bool _playlistAltScrollApplyQueued;
    private int _playlistAltScrollFlushGeneration;
    private bool _playlistGroupViewportDirty;
    private int _playlistStickyFlushGeneration;
    private long _playlistLastScrollTickMs;
    /// <summary>連続 ScrollChanged 回数。1回だけなら即 sticky、連打時は静止後。</summary>
    private int _playlistScrollBurstCount;
    private DispatcherTimer? _playlistStickyFlushTimer;
    private int _playlistStickyFlushTimerGen;
    /// <summary>Sticky 一括更新中のヘッダ／横オフセット。ジャケット毎の再計測を避ける。</summary>
    private double? _stickyViewportTopCache;
    private double? _stickyHorizontalOffsetCache;
    /// <summary>連打スクロール中は反射を消し、顔だけにして合成を軽くする。</summary>
    private bool _playlistJacketLiteChrome;
    private bool _playlistEndPadApplied;
    private bool _playlistEndPadRetryQueued;
    /// <summary>Page 押し中に SelectedItem／ScrollIntoView を端折った。キー離しで確定する。</summary>
    private bool _playlistMoveLiteScrollPending;

    /// <summary>
    /// Page ジェスチャ中。キー状態だけだと Flush 時点で離していて lite を取りこぼす。
    /// </summary>
    private bool _playlistPageNavLiteArmed;

    /// <summary>
    /// SelectedItem 同期時の RequestBringIntoView を握る。
    /// Page lite 確定で遠くへ飛ぶときの ScrollIntoView 嵐を止める。
    /// </summary>
    private bool _suppressPlaylistBringIntoView;

    /// <summary>
    /// Finalize 中の ScrollChanged で sticky Queue を起こさず dirty だけ立てる。
    /// </summary>
    private bool _playlistSuppressGroupViewportQueue;

    /// <summary>
    /// Page lite 中のスクロール先。
    /// 可視端への移動では据え置き、ページ送り時は新選択が見える位置へ。
    /// </summary>
    private int _playlistLiteScrollTargetFileIndex = -1;
    private double? _playlistLiteScrollTargetOffset;
    private bool _playlistLiteScrollChaseQueued;
    private int _playlistLiteScrollChaseGeneration;
    private bool _playlistLiteScrollCatchUp;
    private const int PlaylistLiteScrollChaseStep = 12;

    /// <summary>自前の ScrollToVerticalOffset 中。ScrollChanged からの再スケジュールを避ける。</summary>
    private int _playlistScrollIntentDepth;

    /// <summary>
    /// ItemsSource 再構築直後は仮想化コンテナの座標が信用できないので、
    /// 次の <see cref="EnsureRowVisible"/> は必ず ScrollIntoView する。
    /// </summary>
    private bool _playlistForceEnsureVisible;

    private LibraryFileColumn? _sortColumn = LibraryFileColumn.Album;

    /// <summary>列見出しのソートが付いているときだけ true。</summary>
    public bool PlaylistSortActive => _sortColumn is not null;

    /// <summary>現行の列ソート（大量追加の早期再生判定用）。</summary>
    public LibraryFileColumn? CurrentSortColumn => _sortColumn;

    /// <summary>現行のグループ（大量追加の早期再生判定用）。</summary>
    public LibraryFileGroup CurrentGroup => _group;

    private LibrarySortDirection _sortDirection = LibrarySortDirection.Ascending;
    private LibraryFileGroup _group = LibraryFileGroup.Folder;
    private IReadOnlyList<LibraryFileRow> _rows = [];
    private ObservableCollection<LibraryFileRow> _items = [];
    private readonly Dictionary<string, BitmapSource?> _groupJackets = new(StringComparer.Ordinal);
    /// <summary>Document.Artwork の参照同一性でデコード結果を再利用する。</summary>
    private readonly Dictionary<byte[], BitmapSource?> _groupJacketDecodeByBytes =
        new(ByteArrayRefComparer.Instance);

    private sealed class ByteArrayRefComparer : IEqualityComparer<byte[]>
    {
        public static readonly ByteArrayRefComparer Instance = new();

        public bool Equals(byte[]? x, byte[]? y) => ReferenceEquals(x, y);

        public int GetHashCode(byte[] obj) =>
            System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }
    private bool _groupJacketsInvalidateQueued;
    private bool _groupArtworkNotifyDeferred;
    private bool _fitColumnsQueued;
    private int _anchorIndex;
    /// <summary>直前の範囲選択キャレット（ファイル行インデックス）。差分更新用。無効は -1。</summary>
    private int _playlistRangeCaretIndex = -1;
    private List<LibraryFileRow>? _playlistFilesSnapshot;
    private int _playlistFilesSnapshotGeneration = -1;
    private ScrollViewer? _playlistScrollViewer;
    /// <summary>選択帯用。DataGrid.SelectedItems には入れない。</summary>
    private readonly HashSet<LibraryFileRow> _playlistSelectedRows = [];
    private bool _artworkGlow;
    private byte[]? _artworkBytes;
    private BitmapSource? _jacketBitmap;
    internal bool GlowUsesFallback { get; private set; }

    /// <summary>ドリフトを実際に開始した回数。継続では増えない。</summary>
    internal int GlowDriftStartCount => _glowDriftStartCount;

    /// <summary>モード突入で背景を描き直さず、今の動きを続ける。</summary>
    internal bool AmbientGlowAnimating => _glowDriftRunning && _artworkGlow;

    internal double WaveGlowLayoutWidth => _waveGlow.Width;

    internal double WaveGlowCoverScale => _waveGlowCover.ScaleX;
    private int _groupArtLoad;
    private bool _treeSyncing;
    private Point? _treeDragStart;
    private TreeViewItem? _treeDragItem;
    private string[] _treeDragPaths = [];
    /// <summary>DoDragDrop 中だけ。OLE 経由だとカスタム形式が消えるのでフィールドで持つ。</summary>
    private string[] _explorerRootReorderDrag = [];
    private TreeViewItem? _treePendingSingleSelect;
    private bool _treeRangeBusy;
    private Point? _playlistDragStart;
    private string[] _playlistDragPaths = [];
    private bool _playlistDragBusy;
    private LibraryFileRow? _playlistPendingSingleSelect;
    /// <summary>コンテキストメニュー閉鎖直後の MouseUp で plain-press 確定しない。</summary>
    private bool _suppressPlaylistPlainPressComplete;
    /// <summary>
    /// 右クリックメニューの外側クリック dismiss は、下にあるコントロール（例: トランスポートの
    /// プレイヤー切替ボタン）へクリックが貫通する。メニューが開いてから、閉じた同じ左クリックが
    /// 上がるまで立てておき、その貫通でプレイヤーを抜けて（＝選択以外のトラックが消えて）しまうのを防ぐ。
    /// </summary>
    private bool _contextMenuDismissGuard;
    /// <summary>Closed のたびに進め、古い Idle コールバックが後からガードを外さないようにする。</summary>
    private int _contextMenuDismissReleaseEpoch;
    /// <summary>左ボタン待ちタイマーが再評価する epoch。</summary>
    private int _contextMenuDismissWatchEpoch;
    private bool _contextMenuDismissLeftUpWatching;
    private readonly DispatcherTimer _contextMenuDismissLeftUpTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(16),
    };
    /// <summary>リストメニュー Closed 後、ガード解除と同時に ListContextMenuClosed を飛ばす。</summary>
    private bool _listContextMenuDismissPending;

    public event EventHandler<DocumentSession>? SessionActivated;

    /// <summary>プレイリストの選択集合が変わった。複数選択の平均ラウドネス用。</summary>
    public event EventHandler? PlaylistSelectionChanged;

    /// <summary>ダブルクリック。停止中でも再生する。</summary>
    public event EventHandler<DocumentSession>? SessionPlayRequested;

    /// <summary>簡易表示行のダブルクリック。本読み込み＋再生を要求する。</summary>
    public event EventHandler? BrowsePreviewPlayRequested;

    public event EventHandler? PlaylistVisualEnded;

    public event EventHandler<TimeSpan>? PlaylistVisualOpened;

    /// <summary>プレイリスト動画を開けなかった。引数はダイアログ本文。</summary>
    public event EventHandler<string>? PlaylistVisualOpenFailed;

    public event EventHandler? PlaylistVisualStateChanged;

    public event EventHandler<LibraryColumnPresets>? VisibleColumnPresetsChanged;

    public event EventHandler<LibraryFileGroup>? GroupChanged;

    public event EventHandler<LibraryPlaylistSort>? SortChanged;

    public event EventHandler<string>? ExplorerFolderChanged;

    /// <summary>
    /// ライブラリツリーまたはこのPCへフォーカスが入ったとき。
    /// 選択が変わらなくても、フォーカス中ペインの選択フォルダをプレイリスト側へ載せる契機。
    /// </summary>
    public event EventHandler<LibraryPane>? SideNavFocusGained;

    /// <summary>ツリーの展開セットが変わった（パスはフルパス）。</summary>
    public event EventHandler<IReadOnlyList<string>>? ExplorerExpandedChanged;

    public event EventHandler<string>? ExplorerFolderOpened;

    /// <summary>複数フォルダを追加。引数はフォルダパス。再帰は <see cref="ExplorerOpenRecursive"/>。</summary>
    public event EventHandler<IReadOnlyList<string>>? ExplorerFoldersOpened;

    /// <summary>直近の <see cref="OpenSelectedFolder"/> が再帰追加か。</summary>
    public bool ExplorerOpenRecursive { get; private set; }

    public event EventHandler<double>? ExplorerWidthChanged;

    /// <summary>このPCペインの高さ比（0–1）。設定キーは互換のため LibraryFavoritesSplit。</summary>
    public event EventHandler<double>? FavoritesSplitChanged;

    public event EventHandler<IReadOnlyList<string>>? ExplorerRootsChanged;

    /// <summary>このPCツリーの展開セットが変わった。</summary>
    public event EventHandler<IReadOnlyList<string>>? ThisPcExpandedChanged;

    /// <summary>ツリーの Enter と同じ。プレイリストを空にしてから選んだフォルダ直下を載せる。</summary>
    public event EventHandler? ExplorerReplacePlaylistRequested;

    public event EventHandler? ClearPlaylistRequested;

    /// <summary>プレイリスト右クリックから波形メニュー相当の編集・書き出しを依頼する。</summary>
    public event EventHandler<WaveMenuCommand>? PlaylistWaveMenuRequested;

    /// <summary>
    /// プレイリスト右クリックの有効状態用モデル。未設定時はプレイヤー相当のローカル推定。
    /// ウィンドウメニューと同じ <see cref="WaveformContextMenuBuilder.Build"/> ツリーに揃える。
    /// </summary>
    internal Func<WaveformContextMenuModel>? ResolvePlaylistWaveMenuModel { get; set; }

    /// <summary>Ctrl+F5 と同じ索引の再構築。</summary>
    public event EventHandler? LibraryCatalogRebuildRequested;

    public event EventHandler<LibraryPane>? LibraryPasteRequested;

    public event EventHandler<LibraryPane>? LibraryRenameRequested;

    public event EventHandler<LibraryPane>? LibraryDeleteRequested;

    /// <summary>ツリーの選択フォルダ直下に新しいフォルダを作る（F7）。</summary>
    public event EventHandler? LibraryNewFolderRequested;

    /// <summary>リストの右クリックメニューを開いた／閉じた。F10 誤解除や plain-press 確定を抑止する。</summary>
    public event EventHandler? ListContextMenuOpened;

    public event EventHandler? ListContextMenuClosed;

    internal event Action? GroupArtworkChanged;

    internal event EventHandler? GroupViewportChanged;

    public bool JacketReplaceEnabled { get; private set; }

    public LibraryBrowserView()
    {
        Focusable = false;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        BuildLayout();
        _visualStage.Ended += (_, _) => PlaylistVisualEnded?.Invoke(this, EventArgs.Empty);
        _visualStage.Opened += (_, duration) => PlaylistVisualOpened?.Invoke(this, duration);
        _visualStage.OpenFailed += (_, message) => PlaylistVisualOpenFailed?.Invoke(this, message);
        ConfigureGrid();
        ConfigureGroupCombo();
        LibraryPlaylistWaveform.SetRowDisplayFilter(AllowsPlaylistWaveform);
        ApplyActiveColumnVisibility(notify: false);
        ApplyLocalizedText();
        ApplyGridStyles();
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.None);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.None);
        _folderTree.IsKeyboardFocusWithinChanged += (_, _) =>
        {
            SyncPaneFocusChrome();
            // ツリー以外へフォーカスが移ったら打ち込みを捨てる。
            if (!_folderTree.IsKeyboardFocusWithin)
            {
                ClearExplorerTypeahead();
            }
        };
        _thisPcTree.IsKeyboardFocusWithinChanged += (_, _) => SyncPaneFocusChrome();
        _grid.IsKeyboardFocusWithinChanged += Grid_IsKeyboardFocusWithinChanged;
        // Window が Page を握らなかったとき DataGrid 既定のページ送りへ落ちるのを防ぎ、経路をログする。
        _grid.PreviewKeyDown += Grid_PreviewKeyDownPageNav;
        PreviewMouseMove += PlaylistHost_PreviewMouseMove;
        PreviewMouseLeftButtonDown += LibraryBrowser_PreviewMouseLeftButtonDownForDismissGuard;
        PreviewMouseLeftButtonUp += PlaylistHost_PreviewMouseLeftButtonUp;
        _groupCombo.IsKeyboardFocusWithinChanged += (_, _) => SyncPaneFocusChrome();
        _explorerSearchBox.IsKeyboardFocusWithinChanged += (_, _) =>
        {
            if (!_explorerSearchBox.IsKeyboardFocusWithin)
            {
                RestoreSearchBox(_explorerSearchBox, _explorerSearchCommitted, _explorerSearchHint);
            }

            SyncPaneFocusChrome();
            SyncSearchHint(_explorerSearchBox, _explorerSearchHint);
        };
        _playlistSearchBox.IsKeyboardFocusWithinChanged += (_, _) =>
        {
            if (!_playlistSearchBox.IsKeyboardFocusWithin)
            {
                RestoreSearchBox(_playlistSearchBox, _playlistSearchCommitted, _playlistSearchHint);
            }

            SyncPaneFocusChrome();
            SyncSearchHint(_playlistSearchBox, _playlistSearchHint);
        };
        _washTurnTimer.Tick += (_, _) => AdvanceWashTurn();
        _contextMenuDismissLeftUpTimer.Tick += (_, _) =>
            ContinueContextMenuDismissGuardRelease(_contextMenuDismissWatchEpoch);
        Loaded += (_, _) =>
        {
            FitColumns();
            SyncGroupChrome();
            EnsureGroupScrollHook();
            PinColumnHeaders();
            SyncGlowDrift();
            SyncWashTurns();
            SyncPaneFocusChrome();
        };
        IsVisibleChanged += (_, _) =>
        {
            EnsureGroupScrollHook();
            SyncGlowDrift();
            SyncWashTurns();
        };
        Unloaded += (_, _) =>
        {
            CancelThisPcNetworkLoads();
            StopContextMenuDismissLeftUpWatcher();
            StopGlowDrift();
            StopWashTurns();
            CancelColumnChromeFade(resetOpacity: true);
            if (_rows.Count == 0)
            {
                CollapseAllPlaylistColumns();
                _grid.HeadersVisibility = DataGridHeadersVisibility.None;
            }
        };
        SetArtwork(null);
    }

    internal static bool AllowsJacketReplace(AudioFileKind kind) => kind == AudioFileKind.Mp3;

    internal bool IsPlaceholderJacket => _artworkBytes is null;

    /// <summary>ジャケットのぼかしがツリー・お気に入り・プレイリストまで届く。</summary>
    internal bool GlowFillsLibraryChrome =>
        Grid.GetColumnSpan(_glowHost) == _root.ColumnDefinitions.Count
        && Grid.GetColumnSpan(_veil) == _root.ColumnDefinitions.Count
        && ReferenceEquals(VisualTreeHelper.GetParent(_glowHost), _root)
        && ReferenceEquals(VisualTreeHelper.GetParent(_veil), _root);

    internal ImageSource? JacketDisplaySource => _jacketBitmap;

    private void ApplyGridStyles()
    {
        var selected = CyanSelectionBrush();
        var hover = GrayHoverBrush();

        var headerStyle = new Style(typeof(DataGridColumnHeader));
        headerStyle.Setters.Add(new Setter(
            Control.BackgroundProperty,
            _artworkGlow
                ? Brushes.Transparent
                : new DynamicResourceExtension("ColorPanelBackBrush")));
        headerStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("PrimaryForeBrush")));
        headerStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        headerStyle.Setters.Add(new Setter(
            Control.PaddingProperty,
            new Thickness(LibraryColumnHeaderPadX, 2, LibraryColumnHeaderPadX, 2)));
        headerStyle.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        headerStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
        headerStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        headerStyle.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
        headerStyle.Setters.Add(new Setter(TextOptions.TextRenderingModeProperty, TextRenderingMode.Grayscale));
        headerStyle.Setters.Add(new Setter(TextOptions.TextFormattingModeProperty, TextFormattingMode.Display));
        headerStyle.Setters.Add(new Setter(UIElement.SnapsToDevicePixelsProperty, true));
        headerStyle.Setters.Add(new Setter(Control.TemplateProperty, ColumnHeaderTemplate()));
        _columnHeaderMenu ??= CreateColumnHeaderContextMenu();
        headerStyle.Setters.Add(new Setter(FrameworkElement.ContextMenuProperty, _columnHeaderMenu));
        _grid.ColumnHeaderStyle = headerStyle;
        PinColumnHeaders();

        _grid.CellStyle = CreatePlaylistCellStyle();
        ApplyGroupSpacerCellStyle();
        ApplyColumnCellStyles();

        var rowStyle = new Style(typeof(DataGridRow));
        rowStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        rowStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        rowStyle.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
        rowStyle.Setters.Add(new Setter(Control.MarginProperty, new Thickness(0)));
        rowStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("PrimaryForeBrush")));
        rowStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        rowStyle.Setters.Add(new Setter(Control.TemplateProperty, PlaylistRowTemplate(selected, hover)));
        _grid.RowStyle = rowStyle;
        _grid.RowBackground = Brushes.Transparent;
        _grid.AlternatingRowBackground = Brushes.Transparent;
        var fore = ResolveThemeBrush("PrimaryForeBrush");
        ApplyNavSelectionResources(_grid, selected, fore);
        SetPlaylistBandLeft(_grid, ShowsGroupJackets ? GroupJacketColumnWidth : 0);
        RefreshSortChrome();
    }

    public bool IsListKeyboardFocused => _grid.IsKeyboardFocusWithin || IsPlaylistSearchFocused;

    public bool IsGroupComboFocused => _groupCombo.IsKeyboardFocusWithin;

    public bool IsExplorerSearchFocused => _explorerSearchBox.IsKeyboardFocusWithin;

    public bool IsPlaylistSearchFocused => _playlistSearchBox.IsKeyboardFocusWithin;

    public bool IsSearchFocused => IsExplorerSearchFocused || IsPlaylistSearchFocused;

    public bool IsExplorerFocused => _folderTree.IsKeyboardFocusWithin || IsExplorerSearchFocused;

    public bool IsExplorerTreeFocused => _folderTree.IsKeyboardFocusWithin;

    public bool IsPlaylistGridFocused => _grid.IsKeyboardFocusWithin;

    public bool IsThisPcFocused => _thisPcTree.IsKeyboardFocusWithin;

    /// <summary>互換。旧お気に入りフォーカス。</summary>
    public bool IsFavoritesFocused => IsThisPcFocused;

    internal Visibility TreeFocusLineVisibility => _treeFocusLine.Visibility;

    internal Visibility FavoritesFocusLineVisibility => _favoritesFocusLine.Visibility;

    internal Visibility ListFocusLineVisibility => _listFocusLine.Visibility;

    internal string ExplorerPaneTitle => _explorerLabel.Text;

    internal string FavoritesPaneTitle => _favoritesLabel.Text;

    internal string ThisPcPaneTitle => _favoritesLabel.Text;

    internal string PlaylistPaneTitle => _playlistLabel.Text;

    internal string HeaderStructurePaneTitle => _structureLabel.Text;

    internal TreeView HeaderStructureTree => _structureTree;

    internal Dock PlaylistGroupDock => DockPanel.GetDock(_playlistGroupHost);

    public bool IsExplorerOrigin(System.Windows.DependencyObject? origin)
    {
        while (origin is not null)
        {
            if (ReferenceEquals(origin, _folderTree)
                || ReferenceEquals(origin, _explorerLabel)
                || ReferenceEquals(origin, _explorerSearchBox)
                || ReferenceEquals(origin, _explorerSearchHint))
            {
                return true;
            }

            origin = VisualTreeHelper.GetParent(origin);
        }

        return false;
    }

    /// <summary>
    /// ドラッグ中の OriginalSource がツリー外扱いになることがあるので、座標でも見る。
    /// </summary>
    public bool IsPointerOverExplorer(DragEventArgs e)
    {
        if (e.OriginalSource is System.Windows.DependencyObject origin
            && IsExplorerOrigin(origin))
        {
            return true;
        }

        var host = _explorerDropHost ?? (FrameworkElement)_folderTree;
        try
        {
            var p = e.GetPosition(host);
            return IsInside(host, p);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>WM_DROPFILES 用。スクリーン座標がフォルダツリー帯か。</summary>
    public bool IsScreenPointOverExplorer(Point screenPoint) =>
        IsScreenPointOver(_explorerDropHost ?? (FrameworkElement)_folderTree, screenPoint);

    /// <summary>WM_DROPFILES 用。スクリーン座標がこのPC帯か（ルート登録はツリー側へ）。</summary>
    public bool IsScreenPointOverThisPc(Point screenPoint) =>
        IsScreenPointOver(_thisPcTree, screenPoint);

    /// <summary>互換。</summary>
    public bool IsScreenPointOverFavorites(Point screenPoint) =>
        IsScreenPointOverThisPc(screenPoint);

    private static bool IsScreenPointOver(FrameworkElement host, Point screenPoint)
    {
        try
        {
            return IsInside(host, host.PointFromScreen(screenPoint));
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static bool IsInside(FrameworkElement host, Point local) =>
        local.X >= 0
        && local.Y >= 0
        && local.X <= host.ActualWidth
        && local.Y <= host.ActualHeight;

    public bool IsThisPcOrigin(System.Windows.DependencyObject? origin)
    {
        while (origin is not null)
        {
            if (ReferenceEquals(origin, _thisPcTree)
                || ReferenceEquals(origin, _favoritesLabel)
                || ReferenceEquals(origin, _thisPcHeader)
                || ReferenceEquals(origin, _thisPcPaneToggleButton))
            {
                return true;
            }

            origin = VisualTreeHelper.GetParent(origin);
        }

        return false;
    }

    /// <summary>互換。</summary>
    public bool IsFavoritesOrigin(System.Windows.DependencyObject? origin) =>
        IsThisPcOrigin(origin);

    public bool IsListOrigin(System.Windows.DependencyObject? origin)
    {
        while (origin is not null)
        {
            if (ReferenceEquals(origin, _grid)
                || ReferenceEquals(origin, _playlistLabel)
                || ReferenceEquals(origin, _playlistSearchBox)
                || ReferenceEquals(origin, _playlistSearchHint))
            {
                return true;
            }

            origin = VisualTreeHelper.GetParent(origin);
        }

        return false;
    }

    public bool HasOpenContextMenu =>
        _folderTree.ContextMenu is { IsOpen: true }
        || _thisPcTree.ContextMenu is { IsOpen: true }
        || HeaderStructureContextMenu is { IsOpen: true }
        || _grid.ContextMenu is { IsOpen: true }
        || _columnHeaderMenu is { IsOpen: true };

    private ContextMenu? HeaderStructureContextMenu =>
        _structureTreeScroll?.ContextMenu ?? _structureTree.ContextMenu;

    /// <summary>
    /// 右クリックメニューが開いている間と、外側クリックで閉じた同じ左クリックが上がるまでは true。
    /// 外側クリックが下のコントロールへ貫通してプレイヤーを抜けてしまうのを呼び出し側で弾くために使う。
    /// </summary>
    public bool IsContextMenuDismissGuardActive =>
        _contextMenuDismissGuard || HasOpenContextMenu;

    /// <summary>メニュー閉鎖直後〜 dismiss 左クリック解放まで。MouseUp での単一選択確定を抑止中か。</summary>
    internal bool IsPlaylistPlainPressSuppressedAfterMenu => _suppressPlaylistPlainPressComplete;

    /// <summary>
    /// テスト専用。null 以外なら <see cref="Mouse.LeftButton"/> の代わりに dismiss ガードの
    /// 「左ボタン押下中」判定へ使う（Idle 後も押下中ならガードが残ることを検証する）。
    /// </summary>
    internal Func<bool>? DismissGuardLeftHeldForTests { get; set; }

    internal object? BoundItemsSource => _grid.ItemsSource;

    internal int BoundRowCount => _items.Count;

    internal FrameworkElement FileGrid => _grid;

    internal ComboBox GroupCombo => _groupCombo;

    internal TextBox ExplorerSearchBox => _explorerSearchBox;

    internal TextBox PlaylistSearchBox => _playlistSearchBox;

    internal TextBlock ExplorerSearchHint => _explorerSearchHint;

    internal TextBlock PlaylistSearchHint => _playlistSearchHint;

    internal int RootColumnCount => _root.ColumnDefinitions.Count;

    internal GridSplitter FavoritesSplitter => _favoritesSplitter;

    /// <summary>畳み込み時も見出しが残っているか（テスト用）。</summary>
    internal bool ThisPcCollapsedChromeVisible =>
        IsThisPcCollapsed
        && _favoritesLabel.IsVisible
        && _thisPcTree.Visibility == Visibility.Collapsed;

    /// <summary>このPC見出し右端の開閉ボタン文言。テスト用。</summary>
    internal string ThisPcPaneToggleButtonContent =>
        _thisPcPaneToggleButton.LatchLabel ?? string.Empty;

    /// <summary>このPC行のレイアウト高さ（テスト用）。</summary>
    internal double ThisPcRowHeight => _favoritesRow.Height.IsAbsolute
        ? _favoritesRow.Height.Value
        : _favoritesRow.ActualHeight;

    internal GridSplitter ExplorerSplitter => _explorerSplitter;

    internal GridSplitter StructureSplitter => _structureSplitter;

    internal double StructureColumnWidth =>
        _structureColumn.ActualWidth > 0 ? _structureColumn.ActualWidth : _structureColumn.Width.Value;

    internal TreeViewItem? ExplorerFirstFolder =>
        _folderTree.Items.OfType<TreeViewItem>().FirstOrDefault();

    internal Style? ExplorerItemStyle => _folderTree.ItemContainerStyle;

    internal void RecalculateColumnWidths() => FitColumns();

    internal double ColumnPixelWidth(LibraryFileColumn column) =>
        _columns.TryGetValue(column, out var gridColumn) ? gridColumn.Width.Value : 0;

    internal Visibility ColumnVisibility(LibraryFileColumn column) =>
        _columns.TryGetValue(column, out var gridColumn)
            ? gridColumn.Visibility
            : Visibility.Collapsed;

    internal bool ColumnChromeFadingOut => _columnChromeFadingOut;

    internal IReadOnlyList<LibraryFileColumn> VisibleColumnOrder => _visibleColumns;

    internal int ColumnDisplayIndex(LibraryFileColumn column) =>
        _columns.TryGetValue(column, out var gridColumn) ? gridColumn.DisplayIndex : -1;

    internal int GroupSpacerDisplayIndex => _groupSpacer.DisplayIndex;

    public DocumentSession? SelectedSession
    {
        get
        {
            // Page lite 中は帯フラグを張らないので、キャレットを選択として扱う。
            if (_playlistCaretRow is { Tag: DocumentSession caret }
                && IsBoundPlaylistRow(_playlistCaretRow)
                && (_playlistCaretRow.IsPlaylistSelected
                    || _playlistMoveLiteScrollPending
                    || _playlistPageNavLiteArmed))
            {
                return caret;
            }

            foreach (var row in _playlistSelectedRows)
            {
                if (row.Tag is DocumentSession selected && IsBoundPlaylistRow(row))
                {
                    return selected;
                }
            }

            if (_grid.SelectedItem is LibraryFileRow { Tag: DocumentSession fromGrid } gridRow
                && IsBoundPlaylistRow(gridRow))
            {
                return fromGrid;
            }

            return null;
        }
    }

    /// <summary>チェック選択モード。初期オフ。設定には記憶せず、プレイヤー退出でオフへ戻す。</summary>
    public bool CheckSelectMode => _checkSelectMode;

    public event EventHandler? CheckSelectModeChanged;

    public DocumentSession[] SelectedSessions
    {
        get
        {
            // チェックモード中はチェック行を操作対象にする。
            // 未チェックだと空になり Delete／ヘッダ解析などが効かなくなるので、シアン帯へ落とす。
            if (_checkSelectMode)
            {
                var checkedSessions = CheckedPlaylistSessions();
                if (checkedSessions.Length > 0)
                {
                    return checkedSessions;
                }
            }

            return PlaylistBandSessions();
        }
    }

    /// <summary>
    /// ヘッダ構造の解析対象。シアン帯（いま見ている行）に追従する。
    /// チェックモードの操作対象（<see cref="SelectedSessions"/>）とは分け、帯移動で表示が変わらない不具合を避ける。
    /// </summary>
    internal DocumentSession[] HeaderStructureSessions()
    {
        var band = PlaylistBandSessions();
        if (band.Length > 0)
        {
            return band;
        }

        // 帯が空のときだけチェック行へ（チェックだけ残っている場合の表示用）。
        return _checkSelectMode ? CheckedPlaylistSessions() : [];
    }

    /// <summary>
    /// シアン帯の選択（表示順）。チェックモード中もチェック行ではなく帯だけを返す。
    /// 行差し替え／再生追従の preserve に使い、チェックを帯へ吸い上げない。
    /// </summary>
    public DocumentSession[] PlaylistBandSessions()
    {
        if (_playlistSelectedRows.Count == 0)
        {
            return [];
        }

        var result = new List<DocumentSession>(_playlistSelectedRows.Count);
        foreach (var row in PlaylistRows())
        {
            if (row.IsPlaylistSelected
                && row.Tag is DocumentSession session
                && IsBoundPlaylistRow(row))
            {
                result.Add(session);
            }
        }

        return [.. result];
    }

    /// <summary>プレイリスト帯選択の件数（チェック専用モードの件数ではない）。</summary>
    public int PlaylistSelectedCount => _playlistSelectedRows.Count;

    private void SetPlaylistRowSelected(LibraryFileRow row, bool selected)
    {
        if (selected)
        {
            _playlistSelectedRows.Add(row);
            row.IsPlaylistSelected = true;
            return;
        }

        _playlistSelectedRows.Remove(row);
        row.IsPlaylistSelected = false;
    }

    /// <summary>
    /// 単一選択の帯を <paramref name="row"/> へ移す。
    /// 全クリア→再設定だと一瞬シアンが消えるので、他行だけ外してから付ける。
    /// </summary>
    private void MovePlaylistSingleSelectionTo(LibraryFileRow row)
    {
        if (_playlistSelectedRows.Count == 1
            && row.IsPlaylistSelected
            && _playlistSelectedRows.Contains(row))
        {
            return;
        }

        foreach (var other in _playlistSelectedRows.ToArray())
        {
            if (!ReferenceEquals(other, row))
            {
                SetPlaylistRowSelected(other, false);
            }
        }

        SetPlaylistRowSelected(row, true);
    }

    private void ClearPlaylistRowSelectionFlags()
    {
        if (_playlistSelectedRows.Count == 0)
        {
            return;
        }

        foreach (var row in _playlistSelectedRows)
        {
            row.IsPlaylistSelected = false;
        }

        _playlistSelectedRows.Clear();
    }

    /// <summary>帯用フラグを揃え、DataGrid にはキャレット1件だけ載せる。</summary>
    private void SyncPlaylistCaretToGrid(LibraryFileRow? caret)
    {
        // ItemsSource 再構築後の古い行オブジェクトを SelectedItem に載せると、
        // 画面上は空なのに見えない行を掴んだまま ↑↓ だけ動く。
        caret = AsBoundPlaylistRow(caret);
        _playlistCaretRow = caret;
        if (caret is null)
        {
            if (_grid.SelectedItem is not null)
            {
                _grid.SelectedItem = null;
            }

            return;
        }

        if (!ReferenceEquals(_grid.SelectedItem, caret))
        {
            _grid.SelectedItem = caret;
        }
    }

    /// <summary>今の ItemsSource／_items に載っている行か。</summary>
    private bool IsBoundPlaylistRow(LibraryFileRow? row)
    {
        if (row is null || _items.Count == 0)
        {
            return false;
        }

        for (var i = 0; i < _items.Count; i++)
        {
            if (ReferenceEquals(_items[i], row))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>古い行なら同じセッションの束縛行へ付け替える。</summary>
    private LibraryFileRow? AsBoundPlaylistRow(LibraryFileRow? row)
    {
        if (row is null)
        {
            return null;
        }

        if (IsBoundPlaylistRow(row))
        {
            return row;
        }

        return row.Tag is DocumentSession session
            ? FindBoundPlaylistRow(session)
            : null;
    }

    private LibraryFileRow? FindBoundPlaylistRow(DocumentSession session)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            if (ReferenceEquals(_items[i].Tag, session))
            {
                return _items[i];
            }
        }

        return null;
    }

    /// <summary>チェック選択モードのトグル（Shift+Space／Check Box）。</summary>
    public void ToggleCheckSelectMode()
    {
        // 簡易表示ではチェック選択を切り替えない（ラッチは見えるまま無効）。
        if (_browsePreviewActive)
        {
            return;
        }

        SetCheckSelectMode(!_checkSelectMode);
    }

    /// <param name="raise">
    /// false なら変更しても <see cref="CheckSelectModeChanged"/> を出さない
    /// （プレイヤー退出時の自動オフなど）。
    /// </param>
    public void SetCheckSelectMode(bool on, bool raise = true)
    {
        // 簡易表示中はオンにしない（オフへの強制は許可）。
        if (_browsePreviewActive && on)
        {
            return;
        }

        if (_checkSelectMode == on)
        {
            SyncCheckSelectCheck();
            return;
        }

        _checkSelectMode = on;
        if (_checkColumn is not null)
        {
            _checkColumn.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }

        SyncCheckSelectCheck();

        if (on)
        {
            // オフ時に選んでいたシアン帯へチェックを載せる（何も選んでいなければ空）。
            ApplyPlaylistChecksFromSelection();
        }
        else
        {
            // チェック行を選択として残してから、チェック状態は忘れる。ツリーは対象外。
            ApplyPlaylistSelectionFromChecks();
            ClearAllPlaylistChecks();
        }

        // SelectedSessions の意味が変わるのでヘッダ対象を取り直す。
        RequestHeaderStructureRefresh();

        if (raise)
        {
            CheckSelectModeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SyncCheckSelectCheck()
    {
        if (_checkSelectLatch.IsLatched == _checkSelectMode)
        {
            return;
        }

        _checkSelectBusy = true;
        try
        {
            _checkSelectLatch.IsLatched = _checkSelectMode;
        }
        finally
        {
            _checkSelectBusy = false;
        }
    }

    /// <summary>チェック済みプレイリスト行を DataGrid 選択へ載せる（モードオフ時）。</summary>
    private void ApplyPlaylistSelectionFromChecks()
    {
        var checkedRows = new List<LibraryFileRow>();
        foreach (var row in PlaylistRows())
        {
            if (row.IsChecked)
            {
                checkedRows.Add(row);
            }
        }

        if (checkedRows.Count == 0)
        {
            return;
        }

        _syncing = true;
        SuspendPlaylistSelectionNotify();
        try
        {
            ClearPlaylistRowSelectionFlags();
            foreach (var row in checkedRows)
            {
                SetPlaylistRowSelected(row, true);
            }

            var caret = checkedRows[^1];
            SyncPlaylistCaretToGrid(caret);
            _playlistRangeCaretIndex = -1;
            SetPlaylistAnchorToRow(caret);
            PinSelectionCurrent();
        }
        finally
        {
            _syncing = false;
            ResumePlaylistSelectionNotify();
        }
    }

    /// <summary>現在のシアン帯をチェックへ載せる（モードオン時）。帯が無ければ全部オフ。</summary>
    private void ApplyPlaylistChecksFromSelection()
    {
        ClearAllPlaylistChecks();
        foreach (var row in PlaylistRows())
        {
            if (row.IsPlaylistSelected && IsBoundPlaylistRow(row))
            {
                row.IsChecked = true;
            }
        }
    }

    /// <summary>
    /// Space。複数選択中ならその範囲をすべてチェック、単一ならカーソル行をトグル。
    /// プレイリスト専用（ツリーでは呼ばない）。
    /// </summary>
    public void ApplyPlaylistSpaceCheck()
    {
        if (!_checkSelectMode)
        {
            return;
        }

        if (_playlistSelectedRows.Count > 1)
        {
            // 範囲がすべてチェック済みなら外す。そうでなければすべて入れる。
            var allChecked = true;
            foreach (var row in _playlistSelectedRows)
            {
                if (!row.IsChecked)
                {
                    allChecked = false;
                    break;
                }
            }

            var next = !allChecked;
            foreach (var row in _playlistSelectedRows)
            {
                row.IsChecked = next;
            }

            // チェック変更は帯選択イベントを出さないので、和集合／ステータス用に明示通知。
            NotePlaylistSelectionChanged();
            return;
        }
        // 単一／カーソル行はトグル（チェック済みなら外す）。
        var caret = ResolvePlaylistCaretRow();
        if (caret is null)
        {
            return;
        }

        caret.IsChecked = !caret.IsChecked;
        _playlistCaretRow = caret;
        if (!ReferenceEquals(_grid.CurrentItem, caret))
        {
            _grid.CurrentItem = caret;
        }

        EnsureRowVisible(caret);
        // チェック変更は帯選択イベントを出さないので、和集合／ステータス用に明示通知。
        NotePlaylistSelectionChanged();
    }
    private DocumentSession[] CheckedPlaylistSessions()
    {
        var result = new List<DocumentSession>();
        foreach (var row in PlaylistRows())
        {
            if (row.IsChecked && row.Tag is DocumentSession session)
            {
                result.Add(session);
            }
        }

        return [.. result];
    }

    private void ClearAllPlaylistChecks()
    {
        foreach (var row in _items)
        {
            row.IsChecked = false;
        }
    }

    /// <summary>表示順の次の曲。最後の次は先頭。1曲なら同じ曲。ランダム時は一巡まで非重複。</summary>
    public DocumentSession? NextPlaylistSession(DocumentSession? current) =>
        PlaylistSessionByLoop(current, previous: false);

    /// <summary>表示順の前の曲。先頭の前は末尾。1曲なら同じ曲。ランダム時は抽選順を戻る。</summary>
    public DocumentSession? PreviousPlaylistSession(DocumentSession? current) =>
        PlaylistSessionByLoop(current, previous: true);

    public bool PlaylistVisualPlaying => _visualStage.IsPlaying;

    /// <summary>本再生を止めて静止している（暗い 1/3 速プレビューではない）。</summary>
    public bool PlaylistVisualFramePaused => _visualStage.IsFramePaused;

    public bool PlaylistVisualClockRunning => _visualStage.VisualClockRunning;

    public bool PlaylistVisualShown => _visualStage.IsShown;

    public bool PlaylistVisualIsVideo => _visualStage.IsVideo;

    public bool PlaylistVisualIsPdf => _visualStage.IsPdf;

    public bool TryGetPlaylistVideoNaturalPixels(out int width, out int height) =>
        _visualStage.TryGetNaturalVideoPixels(out width, out height);

    public bool PdfBackgroundPinned => _pdfBackgroundPinned;

    public TimeSpan PlaylistVisualPosition => _visualStage.Position;

    public TimeSpan PlaylistVisualDuration => _visualStage.Duration;

    /// <summary>いま背面に出している映像／PDF の元ファイル。プロキシパスではない。</summary>
    public bool IsPlaylistVisualSameSource(string? sourcePath) =>
        !string.IsNullOrWhiteSpace(sourcePath)
        && !string.IsNullOrWhiteSpace(_playlistVisualSourcePath)
        && string.Equals(_playlistVisualSourcePath, sourcePath, StringComparison.OrdinalIgnoreCase);

    public void HidePlaylistVisual()
    {
        _playlistVisualSourcePath = null;
        _visualStage.Hide();
        PlaceArtworkGlow();
        PlaylistVisualStateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// プロキシ作り直しの前に、DXGI が表示中の既存プロキシを閉じる（上書きできるように）。
    /// 閉じたら true。後で <see cref="ShowPlaylistVisual"/> を呼ぶと同じパスでも開き直す。
    /// </summary>
    public bool ReleasePlaylistVideoProxyForRewrite(string sourcePath) =>
        IsPlaylistVisualSameSource(sourcePath)
        && VideoProxy.TryGetCached(sourcePath, out var proxy)
        && _visualStage.ReleaseDxgiSourceForRewrite(proxy);

    public void ShowPlaylistVisual(DocumentSession session, bool play)
    {
        var path = session.Document.SourcePath;
        if (string.IsNullOrWhiteSpace(path) || !LibraryPlaylistDocuments.IsVisual(session.Document))
        {
            HidePlaylistVisual();
            return;
        }

        // プロキシ差し替え判定用。代入前に同じ論理ソースかを見る。
        var sameSourceClip = IsPlaylistVisualSameSource(path);
        _playlistVisualSourcePath = path;

        if (LibraryPlaylistDocuments.IsPdf(session.Document))
        {
            var position = session.Document.SampleRate > 0
                ? TimeSpan.FromSeconds(session.Document.CursorFrame / (double)session.Document.SampleRate)
                : TimeSpan.Zero;
            _visualStage.ShowPdf(path, play, position);
            PlaceArtworkGlow();
            PlaylistVisualStateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        var playPath = path;
        if (LibraryPlaylistDocuments.IsVideo(path) && VideoProxy.TryGetDisplayPath(path, out var display))
        {
            playPath = display;
        }

        var fallback = TimeSpan.Zero;
        var tagged = session.Document.Tags.DurationSeconds;
        if (tagged > 0)
        {
            fallback = TimeSpan.FromSeconds(tagged);
        }
        else if (session.Document.SampleRate > 0 && session.Document.FrameCount > 0)
        {
            fallback = TimeSpan.FromSeconds(session.Document.FrameCount / (double)session.Document.SampleRate);
        }

        _visualStage.ShowVideo(playPath, play, fallback, sameSourceClip: sameSourceClip);
        if (play
            && session.Document.SampleRate > 0
            && session.Document.CursorFrame > 0)
        {
            _visualStage.Seek(TimeSpan.FromSeconds(
                session.Document.CursorFrame / (double)session.Document.SampleRate));
        }

        PlaceArtworkGlow();
        PlaylistVisualStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetPlaylistVisualPlaying(bool playing)
    {
        _visualStage.SetPlaying(playing);
        PlaylistVisualStateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>本再生をその場で一時停止（暗いプレビューへ落とさない）。</summary>
    public void PausePlaylistVisualFrame()
    {
        _visualStage.PauseAtCurrentFrame();
        PlaylistVisualStateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>本再生停止後、指定位置の暗いプレビューへ移す。</summary>
    public void EnterPlaylistVisualDimPreview(TimeSpan position)
    {
        _visualStage.EnterDimPreviewAt(position);
        PlaylistVisualStateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 暗いプレビュー／速度ランプ中の同じ動画を、await を挟まず 1 倍・明るい映像へ戻す。
    /// 本再生フラグは立てない（現在位置の引き継ぎ用。クロームは bridge 側で隠す）。
    /// </summary>
    public void PromotePlaylistVisualToMainPlay()
    {
        if (!PlaylistVisualShown || !PlaylistVisualIsVideo || PlaylistVisualPlaying)
        {
            return;
        }

        _visualStage.InterruptPreviewSpeedRampForMainPlay();
        PlaylistVisualStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SeekPlaylistVisual(TimeSpan position) => _visualStage.Seek(position);

    /// <summary>ドラッグスクラブ用。再生中シークの蓄積を避ける。</summary>
    /// <param name="scrubPreview">ドラッグ中の粗いプレビュー。静止後に false で正確な絵。</param>
    public void ScrubPlaylistVisual(TimeSpan position, bool scrubPreview = false) =>
        _visualStage.ScrubTo(position, scrubPreview);

    public void SetPlaylistVisualSpeed(double ratio) => _visualStage.SetSpeedRatio(ratio);

    public bool TryStepPlaylistPdfPage(int delta) => _visualStage.TryStepPdfPage(delta);

    public bool TryGoPlaylistPdfPageNumber(int pageNumber1Based) =>
        _visualStage.TryGoPdfPageNumber(pageNumber1Based);

    /// <summary>0 始まりの表示中 PDF ページ。PDF 以外は 0。</summary>
    public int PlaylistPdfPageIndex => _visualStage.PdfPageIndex;

    /// <summary>表示中 PDF の総ページ数。</summary>
    public int PlaylistPdfPageCount => _visualStage.PdfPageCount;

    public bool TryZoomPlaylistPdf(int direction, bool isRepeat) =>
        _visualStage.TryZoomPdf(direction, isRepeat);

    public void ResetPlaylistPdfZoomLatch() => _visualStage.ResetPdfZoomLatch();

    /// <summary>
    /// 表示中の PDF ページを静止背景へ固定する（既に固定中なら差し替え）。
    /// 呼び出し側で表示を閉じる。
    /// </summary>
    public bool TryPinPdfBackground()
    {
        if (!_visualStage.TryClonePdfBitmap(out var bitmap) || bitmap is null)
        {
            return false;
        }

        _pinnedPdfImage.Source = bitmap;
        _pdfBackgroundPinned = true;
        PlaceArtworkGlow();
        return true;
    }

    public void ClearPdfBackgroundPin()
    {
        if (!_pdfBackgroundPinned && _pinnedPdfHost.Visibility != Visibility.Visible)
        {
            _pinnedPdfImage.Source = null;
            return;
        }

        _pdfBackgroundPinned = false;
        _pinnedPdfImage.Source = null;
        PlaceArtworkGlow();
    }

    public bool ShuffleEnabled
    {
        get => _shuffleEnabled;
        set => SetShuffleEnabled(value);
    }

    public event EventHandler? ShuffleChanged;

    public void ToggleShuffle() => ShuffleEnabled = !ShuffleEnabled;

    public bool AutoPlayNextEnabled
    {
        get => _autoPlayNextEnabled;
        set => SetAutoPlayNextEnabled(value);
    }

    public event EventHandler? AutoPlayNextChanged;

    public void ToggleAutoPlayNext() => AutoPlayNextEnabled = !AutoPlayNextEnabled;

    /// <summary>曲末で先頭へ戻してループするか。既定オフ。設定に覚える。Auto Next より優先。</summary>
    public bool AutoLoopEnabled
    {
        get => _autoLoopEnabled;
        set => SetAutoLoopEnabled(value);
    }

    public event EventHandler? AutoLoopChanged;

    public void ToggleAutoLoop() => AutoLoopEnabled = !AutoLoopEnabled;

    /// <summary>プレイリスト右のヘッダ情報を表示するか。既定オフ。設定に覚える。</summary>
    public bool HeaderStructureVisible
    {
        get => _headerStructureVisible;
        set => SetHeaderStructureVisible(value, focusWhenShown: false);
    }

    public event EventHandler? HeaderStructureVisibleChanged;

    /// <summary>ヘッダ別名修復で作ったファイル。プレイリストへ追加する。</summary>
    public event EventHandler<IReadOnlyList<string>>? HeaderRepairedAsCopy;

    /// <summary>ヘッダを上書き修復したあと（元パス）。ラウドネス再スタンプ用。</summary>
    public event EventHandler<IReadOnlyList<string>>? HeaderRepairedInPlace;

    /// <summary>
    /// チャンネルレイアウト編集で選んだスピーカー配置。
    /// <see cref="HeaderRepairedInPlace"/> の直後に MainWindow が読んで消す。
    /// </summary>
    public string? PendingChannelLayoutSpeakerId { get; set; }

    public void ToggleHeaderStructureVisible(bool focusWhenShown = true) =>
        SetHeaderStructureVisible(!_headerStructureVisible, focusWhenShown);

    /// <summary>Enter（クリアして追加）で先頭を再生するか。既定オン。設定に覚える。</summary>
    public bool AutoPlayEnabled
    {
        get => _autoPlayEnabled;
        set => SetAutoPlayEnabled(value, raise: true);
    }

    public event EventHandler? AutoPlayChanged;

    public void ToggleAutoPlay() => AutoPlayEnabled = !AutoPlayEnabled;

    private void SetShuffleEnabled(bool enabled)
    {
        var changed = _shuffleEnabled != enabled;
        if (!changed && _shuffleLatch.IsLatched == enabled)
        {
            return;
        }

        _shuffleEnabled = enabled;
        if (changed)
        {
            _shuffle.Clear();
        }

        if (_shuffleLatch.IsLatched != enabled)
        {
            _shuffleBusy = true;
            try
            {
                _shuffleLatch.IsLatched = enabled;
            }
            finally
            {
                _shuffleBusy = false;
            }
        }

        if (changed)
        {
            ShuffleChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SetAutoPlayEnabled(bool enabled, bool raise)
    {
        var changed = _autoPlayEnabled != enabled;
        if (!changed && _autoPlayLatch.IsLatched == enabled)
        {
            return;
        }

        _autoPlayEnabled = enabled;

        if (_autoPlayLatch.IsLatched != enabled)
        {
            _autoPlayBusy = true;
            try
            {
                _autoPlayLatch.IsLatched = enabled;
            }
            finally
            {
                _autoPlayBusy = false;
            }
        }

        if (changed && raise)
        {
            AutoPlayChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SetAutoPlayNextEnabled(bool enabled)
    {
        var changed = _autoPlayNextEnabled != enabled;
        if (!changed && _autoPlayNextLatch.IsLatched == enabled)
        {
            return;
        }

        _autoPlayNextEnabled = enabled;

        if (_autoPlayNextLatch.IsLatched != enabled)
        {
            _autoPlayNextBusy = true;
            try
            {
                _autoPlayNextLatch.IsLatched = enabled;
            }
            finally
            {
                _autoPlayNextBusy = false;
            }
        }

        if (changed)
        {
            AutoPlayNextChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SetAutoLoopEnabled(bool enabled)
    {
        if (_autoLoopEnabled == enabled)
        {
            return;
        }

        _autoLoopEnabled = enabled;
        AutoLoopChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// テンキー 4／6 の曲移動。選択だけ進め、再生はキーを離してから行う（↑↓ と同じ）。
    /// wrap なら端で反対側へ回る。長押し連続は wrap=false で端に一旦止まる。
    /// </summary>
    public void SelectPlaylistStep(DocumentSession? current, int direction, bool wrap)
    {
        if (direction == 0)
        {
            return;
        }

        var session = PlaylistSessionByLoop(current, previous: direction < 0, wrap);
        if (session is null)
        {
            return;
        }

        var index = 0;
        foreach (var row in PlaylistRows())
        {
            if (row.Tag is not DocumentSession item)
            {
                continue;
            }

            if (ReferenceEquals(item, session))
            {
                ApplyMoveSelectionFile(index, extend: false);
                return;
            }

            index++;
        }
    }

    /// <summary>
    /// 再生中の 60fps からも呼ばれる。DataGrid.Items はグループ化ビューを歩いて
    /// コンテナ生成まで起こすので使わない。グループ時は CollectionView.Groups を
    /// フラット化した表示順、未グループ時は並べ済みの _items を見る。
    /// </summary>
    private DocumentSession? PlaylistSessionByLoop(DocumentSession? current, bool previous, bool wrap = true)
    {
        var rows = PlaylistRows();
        var count = 0;
        foreach (var row in rows)
        {
            if (row.Tag is DocumentSession)
            {
                count++;
            }
        }

        if (count <= 0)
        {
            return null;
        }

        var index = -1;
        var i = 0;
        foreach (var row in rows)
        {
            if (row.Tag is not DocumentSession session)
            {
                continue;
            }

            if (current is not null && ReferenceEquals(session, current))
            {
                index = i;
                break;
            }

            i++;
        }

        int at;
        if (index < 0)
        {
            at = _shuffleEnabled
                ? (previous ? _shuffle.Last(count) : _shuffle.First(count))
                : (previous
                    ? LibraryPlayerMode.PreviousLoopIndex(count, -1)
                    : LibraryPlayerMode.NextLoopIndex(count, -1));
        }
        else
        {
            var delta = previous ? -1 : 1;
            at = _shuffleEnabled
                ? (previous
                    ? _shuffle.Previous(count, index, wrap: wrap)
                    : _shuffle.Next(count, index, wrap: wrap))
                : LibraryPlayerMode.StepLoopIndex(count, index, delta, wrap);
        }

        if (at < 0)
        {
            return null;
        }

        i = 0;
        foreach (var row in rows)
        {
            if (row.Tag is not DocumentSession session)
            {
                continue;
            }

            if (i == at)
            {
                return session;
            }

            i++;
        }

        return null;
    }

    /// <summary>
    /// 画面上の再生・選択移動順。
    /// グループ化時は見出し名順（<see cref="GroupRowsInDisplayOrder"/>）を使い、
    /// WPF の Groups 初出順や UpdateSessionRow の Replace で崩れた順に引きずられない。
    /// </summary>
    private IReadOnlyList<LibraryFileRow> PlaylistRows()
    {
        if (_items.Count == 0)
        {
            return _rows;
        }

        if (_group == LibraryFileGroup.None)
        {
            return _items;
        }

        return GroupRowsInDisplayOrder(_items);
    }

    /// <summary>
    /// 画面上の並び（列ソートとグループ）での位置。検索で隠れている行も含む。
    /// </summary>
    public bool TryGetDisplayedTrackPosition(DocumentSession session, out int index0Based, out int count)
    {
        index0Based = -1;
        count = 0;
        foreach (var row in PlaylistDisplayRows())
        {
            if (row.Tag is not DocumentSession item)
            {
                continue;
            }

            if (index0Based < 0 && ReferenceEquals(item, session))
            {
                index0Based = count;
            }

            count++;
        }

        return index0Based >= 0 && count > 0;
    }

    /// <summary>
    /// 表示順で <paramref name="anchor"/> の前後（削除対象を除く）。次グループ先頭を優先するため next を先に見る。
    /// </summary>
    public bool TryGetDisplayedNeighbors(
        DocumentSession anchor,
        HashSet<DocumentSession> dropSet,
        out DocumentSession? next,
        out DocumentSession? prev)
    {
        next = null;
        prev = null;
        DocumentSession? seen = null;
        var foundAnchor = false;
        foreach (var row in PlaylistDisplayRows())
        {
            if (row.Tag is not DocumentSession item)
            {
                continue;
            }

            if (ReferenceEquals(item, anchor) || dropSet.Contains(item))
            {
                if (ReferenceEquals(item, anchor))
                {
                    foundAnchor = true;
                }

                continue;
            }

            if (!foundAnchor)
            {
                seen = item;
                continue;
            }

            next = item;
            break;
        }

        prev = seen;
        return foundAnchor || next is not null || prev is not null;
    }

    /// <summary>番号表示用。検索中でも登録全件の表示順を使う。</summary>
    private IReadOnlyList<LibraryFileRow> PlaylistDisplayRows()
    {
        if (_rows.Count == 0)
        {
            return _rows;
        }

        if (_playlistSearchGroups.Count == 0)
        {
            return PlaylistRows();
        }

        if (_group == LibraryFileGroup.None)
        {
            return _rows;
        }

        return GroupRowsInDisplayOrder(_rows);
    }

    private static List<LibraryFileRow> GroupRowsInDisplayOrder(IReadOnlyList<LibraryFileRow> rows)
    {
        var order = new List<string>();
        var buckets = new Dictionary<string, List<LibraryFileRow>>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var key = row.GroupKey ?? string.Empty;
            if (!buckets.TryGetValue(key, out var list))
            {
                list = [];
                buckets[key] = list;
                order.Add(key);
            }

            list.Add(row);
        }

        order.Sort(StringComparer.CurrentCultureIgnoreCase);
        var result = new List<LibraryFileRow>(rows.Count);
        foreach (var key in order)
        {
            result.AddRange(buckets[key]);
        }

        return result;
    }

    private static bool SameSessionSet(
        IReadOnlyList<LibraryFileRow> rows,
        IReadOnlyList<DocumentSession> sessions)
    {
        if (rows.Count != sessions.Count)
        {
            return false;
        }

        var seen = new HashSet<DocumentSession>();
        foreach (var row in rows)
        {
            if (row.Tag is not DocumentSession session || !seen.Add(session))
            {
                return false;
            }
        }

        foreach (var session in sessions)
        {
            if (!seen.Contains(session))
            {
                return false;
            }
        }

        return true;
    }

    private void SyncPlaylistWaveformsFromDocuments(IReadOnlyList<DocumentSession> sessions)
    {
        var barCount = LibraryPlaylistWaveform.BarCount;
        foreach (var session in sessions)
        {
            var path = session.Document.SourcePath;
            if (string.IsNullOrWhiteSpace(path)
                || !AllowsPlaylistWaveformForPath(path)
                || !PeakPyramid.CanBuildPlaylistBarsFromPeaks(session.Document.Peaks))
            {
                continue;
            }

            LibraryPlaylistWaveform.Replace(
                path,
                barCount,
                PeakPyramid.BuildPlaylistBarsFromPeaks(session.Document.Peaks, barCount));
        }
    }

    /// <summary>再生追従で行を選ぶ。クリック再生は起こさない。複数選択は今の曲が含まれていれば残す。</summary>
    public void SelectSessionQuiet(DocumentSession session)
    {
        // チェックモードの SelectedSessions はチェック行。それを preserve にすると
        // ↑↓ でチェック済みが全部シアン帯になる。
        var keep = PlaylistBandSessions();
        if (keep.Length == 0 || Array.IndexOf(keep, session) < 0)
        {
            keep = [session];
        }

        var keepFocus = _restoreListFocus || _grid.IsKeyboardFocusWithin;
        // Alt+↑／↓ で表示だけ動かしている最中は、再生追従でビューポートを奪わない。
        var ensureVisible = !_playlistViewportBrowse;
        // EnsureRowVisible まで _deferActivate を維持し、仮想化レイアウトが
        // SelectedItem を先頭へ寄せても Grid_SelectionChanged にシアンを奪わせない。
        _deferActivate = true;
        try
        {
            ApplyRowSelectionCore(session, keep, ensureVisible);
            if (keepFocus)
            {
                EnsureListFocused();
            }

            if (ensureVisible && _grid.SelectedItem is not null)
            {
                EnsureRowVisible(_grid.SelectedItem);
            }

            PinSelectionCurrent();
        }
        finally
        {
            _deferActivate = false;
        }

        RefreshGroupJacketsForActiveRow();
    }

    public void FocusList()
    {
        ClearExplorerTypeahead();
        // ツリー／このPCから出した簡易表示は未選択のままなので、フォーカス時に先頭を選ぶ。
        if (_browsePreviewActive
            && _items.Count > 0
            && ResolvePlaylistCaretRow() is null
            && _grid.SelectedItem is null)
        {
            SelectFirstBrowsePreviewRow();
        }
        else
        {
            // ItemsSource 再構築直後は SelectedItem が落ちていても _playlistCaretRow は残る。
            // 先に揃えてからフォーカス／スクロールしないとカーソルが見えない。
            var caret = ResolvePlaylistCaretRow();
            if (caret is not null
                && (!ReferenceEquals(_grid.SelectedItem, caret)
                    || !ReferenceEquals(_grid.CurrentItem, caret)))
            {
                ReassertPlaylistCaretOnly(caret);
            }
        }

        EnsureListFocused();
        // Alt スクロール中の RequestListFocus で選択行へ引き戻さない。
        if (!_playlistViewportBrowse && _grid.SelectedItem is not null)
        {
            EnsureRowVisible(_grid.SelectedItem);
        }
    }

    public void FocusExplorerSearch()
    {
        ClearExplorerTypeahead();
        CancelPlaylistFocusRestore();
        ReleasePlaylistFocusHold();
        _explorerSearchBox.Focus();
        _explorerSearchBox.SelectAll();
    }

    public void FocusPlaylistSearch()
    {
        // 簡易表示では検索が効かないのでフォーカスしない。
        if (_browsePreviewActive || _playlistSearchBox.IsReadOnly)
        {
            return;
        }

        CancelPlaylistFocusRestore();
        _playlistSearchBox.Focus();
        _playlistSearchBox.SelectAll();
    }

    public void FocusPaneSearch(LibraryPane pane)
    {
        if (LibraryPlayerMode.SearchPane(pane) == LibraryPane.List)
        {
            FocusPlaylistSearch();
            return;
        }

        FocusExplorerSearch();
    }

    /// <summary>Enter。入力を検索に反映し、ツリーまたはプレイリストへフォーカスを返す。</summary>
    public void CommitSearchFocus()
    {
        if (IsExplorerSearchFocused)
        {
            ApplyExplorerSearchSync(_explorerSearchBox.Text);
            RequestExplorerFocus();
            return;
        }

        if (IsPlaylistSearchFocused)
        {
            CommitPlaylistSearch();
            RequestListFocus();
        }
    }

    /// <summary>Esc。未確定の入力を捨てて、ツリーまたはプレイリストへフォーカスを返す。</summary>
    public void CancelSearchFocus()
    {
        if (IsExplorerSearchFocused)
        {
            RestoreSearchBox(_explorerSearchBox, _explorerSearchCommitted, _explorerSearchHint);
            RequestExplorerFocus();
            return;
        }

        if (IsPlaylistSearchFocused)
        {
            RestoreSearchBox(_playlistSearchBox, _playlistSearchCommitted, _playlistSearchHint);
            RequestListFocus();
        }
    }

    /// <summary>予約済みのツリーフォーカス（Loaded／Input）を無効化する。</summary>
    internal void CancelPendingExplorerFocus() => _explorerFocusTicket++;

    internal void RequestExplorerFocus()
    {
        ReleasePlaylistFocusHold();
        _listFocusTicket++;
        var ticket = ++_explorerFocusTicket;
        Dispatcher.BeginInvoke(
            () =>
            {
                if (ticket != _explorerFocusTicket)
                {
                    return;
                }

                FocusExplorer();
            },
            DispatcherPriority.Loaded);
        Dispatcher.BeginInvoke(
            () =>
            {
                if (ticket != _explorerFocusTicket)
                {
                    return;
                }

                if (!IsExplorerTreeFocused)
                {
                    FocusExplorer();
                }
            },
            DispatcherPriority.Input);
    }

    /// <summary>発行したフォーカスチケット。後から <see cref="RequestListFocusIfCurrent"/> で再試行する。</summary>
    internal int RequestListFocus()
    {
        _explorerFocusTicket++;
        var ticket = ++_listFocusTicket;
        // フォルダ Enter は自動再生のオン／オフに関わらずここを通る。
        // 行の組み直しでプレイリストから外れても、短いあいだだけ戻す。
        ArmPlaylistFocusHold();
        Dispatcher.BeginInvoke(
            () =>
            {
                if (ticket != _listFocusTicket)
                {
                    return;
                }

                FocusList();
            },
            DispatcherPriority.Loaded);
        Dispatcher.BeginInvoke(
            () =>
            {
                if (ticket != _listFocusTicket)
                {
                    return;
                }

                if (!IsPlaylistGridFocused)
                {
                    FocusList();
                }
            },
            DispatcherPriority.Input);
        // 行追加や列幅の組み直しは Background で、Loaded／Input のフォーカスをツリーへ戻す。
        // それらが終わったあとに移す。名前変更・削除の FocusExplorer はチケットを進めて止める。
        Dispatcher.BeginInvoke(
            () =>
            {
                if (ticket != _listFocusTicket)
                {
                    return;
                }

                FocusList();
            },
            DispatcherPriority.ApplicationIdle);
        return ticket;
    }

    /// <summary>
    /// <paramref name="ticket"/> がまだ最新なら、プレイリストへもう一度フォーカスする。
    /// あいだにツリーへ戻す操作（名前変更・削除・F5）があれば何もしない。
    /// </summary>
    internal void RequestListFocusIfCurrent(int ticket)
    {
        if (ticket != _listFocusTicket)
        {
            return;
        }

        RequestListFocus();
    }

    /// <summary>
    /// 画面上で removed のいちばん上の行の、1行上。その行も消えるならさらに上。無ければ null。
    /// </summary>
    public string? ExplorerRowAbove(IReadOnlyList<string> removed)
    {
        if (removed.Count == 0)
        {
            return null;
        }

        var drop = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in removed)
        {
            drop.Add(NormalizeFolderPath(path));
        }

        var visible = new List<string>();
        CollectVisibleExplorerPaths(_folderTree.Items, visible);
        var top = -1;
        for (var i = 0; i < visible.Count; i++)
        {
            if (drop.Contains(visible[i]))
            {
                top = i;
                break;
            }
        }

        if (top <= 0)
        {
            return null;
        }

        for (var i = top - 1; i >= 0; i--)
        {
            if (!drop.Contains(visible[i]))
            {
                return visible[i];
            }
        }

        return null;
    }

    private static void CollectVisibleExplorerPaths(ItemCollection items, List<string> dest)
    {
        foreach (var raw in items)
        {
            if (raw is not TreeViewItem item || item.Tag is not string path)
            {
                continue;
            }

            dest.Add(NormalizeFolderPath(path));
            if (item.IsExpanded && item.Items.Count > 0)
            {
                CollectVisibleExplorerPaths(item.Items, dest);
            }
        }
    }

    /// <summary>
    /// 遅延のツリー／リスト Focus 予約を無効化する（上部メニューへフォーカスを渡すときなど）。
    /// </summary>
    internal void CancelPendingFocusRequests()
    {
        _explorerFocusTicket++;
        _listFocusTicket++;
        ReleasePlaylistFocusHold();
        CancelPlaylistFocusRestore();
    }

    public void FocusExplorer()
    {
        CancelPlaylistFocusRestore();
        // 名前変更・フォルダ削除・F5 はツリーに残す。
        // 遅延の RequestListFocus でプレイリストへ吸い戻されないようにする。
        ReleasePlaylistFocusHold();
        _listFocusTicket++;
        _folderTree.UpdateLayout();
        if (_folderTree.SelectedItem is TreeViewItem selected)
        {
            selected.BringIntoView();
            if (selected.Focus())
            {
                return;
            }
        }

        if (_folderTree.Items.OfType<TreeViewItem>().FirstOrDefault() is { } first)
        {
            first.IsSelected = true;
            first.BringIntoView();
            if (first.Focus())
            {
                return;
            }
        }

        _folderTree.Focus();
    }

    private void ArmPlaylistFocusHold()
    {
        _holdPlaylistFocus = true;
        _playlistFocusReclaimCount = 0;
        _playlistFocusHoldTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _playlistFocusHoldTimer.Stop();
        _playlistFocusHoldTimer.Tick -= PlaylistFocusHoldTimer_Tick;
        _playlistFocusHoldTimer.Tick += PlaylistFocusHoldTimer_Tick;
        _playlistFocusHoldTimer.Start();
    }

    private void PlaylistFocusHoldTimer_Tick(object? sender, EventArgs e)
    {
        ReleasePlaylistFocusHold();
    }

    private void ReleasePlaylistFocusHold()
    {
        _holdPlaylistFocus = false;
        _playlistFocusHoldTimer?.Stop();
    }

    private void Grid_IsKeyboardFocusWithinChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        SyncPaneFocusChrome();
        if (_holdPlaylistFocus && e.NewValue is false)
        {
            QueuePlaylistFocusReclaim();
        }
    }

    /// <summary>
    /// フォーカス変更の途中では呼ばない。戻す予約は一つに重ねない。
    /// </summary>
    private void QueuePlaylistFocusReclaim()
    {
        if (!_holdPlaylistFocus || _playlistFocusReclaimQueued)
        {
            return;
        }

        _playlistFocusReclaimQueued = true;
        Dispatcher.BeginInvoke(
            () =>
            {
                _playlistFocusReclaimQueued = false;
                TryReclaimPlaylistFocus();
            },
            DispatcherPriority.Input);
    }

    private void TryReclaimPlaylistFocus()
    {
        if (_playlistFocusReclaiming || !_holdPlaylistFocus || IsPlaylistGridFocused)
        {
            return;
        }

        if (_playlistFocusReclaimCount >= PlaylistFocusReclaimLimit)
        {
            return;
        }

        _playlistFocusReclaimCount++;
        _playlistFocusReclaiming = true;
        try
        {
            FocusList();
        }
        finally
        {
            _playlistFocusReclaiming = false;
        }
    }

    /// <summary>切り取り・貼り付けのあと、操作を始めたペインへフォーカスを戻す。</summary>
    public void FocusPane(LibraryPane pane)
    {
        switch (pane)
        {
            case LibraryPane.Explorer:
                FocusExplorer();
                break;
            case LibraryPane.ThisPc:
                FocusThisPc();
                break;
            case LibraryPane.HeaderStructure:
                if (HeaderStructureVisible)
                {
                    FocusHeaderStructure();
                }
                else
                {
                    FocusList();
                }

                break;
            default:
                FocusList();
                break;
        }
    }


    public void FocusThisPc()
    {
        ClearExplorerTypeahead();
        CancelPlaylistFocusRestore();
        // 遅延の RequestListFocus でプレイリストへ吸い戻されないようにする。
        ReleasePlaylistFocusHold();
        _listFocusTicket++;
        if (IsThisPcCollapsed)
        {
            SetThisPcCollapsed(false);
        }

        if (_thisPcTree.SelectedItem is TreeViewItem selected)
        {
            selected.BringIntoView();
            if (selected.Focus())
            {
                return;
            }
        }

        if (_thisPcTree.Items.Count > 0
            && _thisPcTree.Items[0] is TreeViewItem first)
        {
            first.IsSelected = true;
            if (first.Focus())
            {
                return;
            }
        }

        _thisPcTree.Focus();
    }

    /// <summary>互換。旧お気に入りフォーカス。</summary>
    public void FocusFavorites() => FocusThisPc();

    /// <summary>
    /// 余白・見出しクリックでツリーをアクティブにする。
    /// 未選択のとき先頭を勝手に選ばない（<see cref="FocusExplorer"/> とは別）。
    /// </summary>
    internal void ActivateExplorerPaneFromClick()
    {
        ClearExplorerTypeahead();
        CancelPlaylistFocusRestore();
        ReleasePlaylistFocusHold();
        _listFocusTicket++;
        if (_folderTree.SelectedItem is TreeViewItem selected)
        {
            selected.BringIntoView();
            if (selected.Focus())
            {
                return;
            }
        }

        _folderTree.Focus();
    }

    /// <summary>
    /// 余白・見出しクリックでこのPCをアクティブにする。
    /// 未選択のとき先頭を勝手に選ばない（<see cref="FocusThisPc"/> とは別）。
    /// 開閉は見出し右端ボタン／ショートカットのみ（ここで展開しない）。
    /// </summary>
    internal void ActivateThisPcPaneFromClick()
    {
        ClearExplorerTypeahead();
        CancelPlaylistFocusRestore();
        ReleasePlaylistFocusHold();
        _listFocusTicket++;
        if (IsThisPcCollapsed)
        {
            // 畳み中はツリーへフォーカスできない。開閉はボタン側のみ。
            return;
        }

        if (_thisPcTree.SelectedItem is TreeViewItem selected)
        {
            selected.BringIntoView();
            if (selected.Focus())
            {
                return;
            }
        }

        _thisPcTree.Focus();
    }

    /// <summary>互換。</summary>
    internal void ActivateFavoritesPaneFromClick() => ActivateThisPcPaneFromClick();

    /// <summary>余白・見出し・列ヘッダクリックでプレイリストをアクティブにする。</summary>
    internal void ActivatePlaylistPaneFromClick()
    {
        ClearExplorerTypeahead();
        RememberPlaylistClickFocus();
        EnsureListFocused();
    }

    public void CyclePaneFocus(bool reverse)
    {
        switch (LibraryPlayerMode.NextPane(ActivePane, reverse))
        {
            case LibraryPane.Explorer:
                FocusExplorer();
                break;
            case LibraryPane.ThisPc:
                FocusThisPc();
                break;
            case LibraryPane.HeaderStructure:
                if (HeaderStructureVisible)
                {
                    FocusHeaderStructure();
                }
                else
                {
                    FocusList();
                }

                break;
            default:
                FocusList();
                break;
        }
    }

    private void SyncPaneFocusChrome()
    {
        if (IsExplorerFocused)
        {
            _lastSideNavPane = LibraryPane.Explorer;
        }
        else if (IsThisPcFocused)
        {
            _lastSideNavPane = LibraryPane.ThisPc;
        }

        _treeFocusLine.Visibility = IsExplorerFocused ? Visibility.Visible : Visibility.Collapsed;
        _favoritesFocusLine.Visibility = IsThisPcFocused ? Visibility.Visible : Visibility.Collapsed;
        _listFocusLine.Visibility = IsListKeyboardFocused || IsGroupComboFocused
            ? Visibility.Visible
            : Visibility.Collapsed;
        // ツリーと情報エリアで別グラデ。どちらがアクティブか分かるようにする。
        _structureFocusLine.Visibility = IsHeaderStructureTreeFocused
            ? Visibility.Visible
            : Visibility.Collapsed;
        _structureDetailFocusLine.Visibility = IsHeaderStructureDetailFocused
            ? Visibility.Visible
            : Visibility.Collapsed;

        NotifySideNavFocusGainedIfNeeded();
    }

    /// <summary>
    /// ツリー／このPCのフォーカス獲得だけを通知する（同一ペイン内の移動では上げない）。
    /// </summary>
    private void NotifySideNavFocusGainedIfNeeded()
    {
        LibraryPane? side = null;
        if (IsExplorerFocused)
        {
            side = LibraryPane.Explorer;
        }
        else if (IsThisPcFocused)
        {
            side = LibraryPane.ThisPc;
        }

        if (side == _focusedSideNavPane)
        {
            return;
        }

        _focusedSideNavPane = side;
        if (side is { } pane)
        {
            SideNavFocusGained?.Invoke(this, pane);
        }
    }

    /// <summary>プレイリストからの Ctrl+← 用。直前の左ペイン（ツリー／このPC）。</summary>
    internal LibraryPane LastSideNavPane => _lastSideNavPane;

    /// <summary>直前にアクティブだった左カラム（ツリーまたはこのPC）へフォーカスを戻す。</summary>
    public void FocusLastSideNav()
    {
        if (_lastSideNavPane == LibraryPane.ThisPc && !IsThisPcCollapsed)
        {
            FocusThisPc();
            return;
        }

        FocusExplorer();
    }

    internal LibraryPane ActivePane
    {
        get
        {
            if (IsExplorerFocused)
            {
                return LibraryPane.Explorer;
            }

            if (IsThisPcFocused)
            {
                return LibraryPane.ThisPc;
            }

            if (IsHeaderStructureFocused)
            {
                return LibraryPane.HeaderStructure;
            }

            return LibraryPane.List;
        }
    }

    /// <summary>メニューキー。フォーカス中のツリー／お気に入り／ヘッダ構造／プレイリストのメニューを開く。</summary>
    public bool TryOpenKeyboardContextMenu()
    {
        if (IsExplorerFocused)
        {
            return OpenOwnedContextMenu(_folderTree);
        }

        if (IsThisPcFocused)
        {
            return OpenOwnedContextMenu(_thisPcTree);
        }

        // プレイリストより先。ここを落とすと Apps がリストメニューへ落ちる。
        if (IsHeaderStructureFocused)
        {
            return _structureTreeScroll is { } scroll
                ? OpenOwnedContextMenu(scroll)
                : OpenOwnedContextMenu(_structureTree);
        }

        if (IsListKeyboardFocused)
        {
            return OpenOwnedContextMenu(_grid);
        }

        return false;
    }

    internal MenuItem[] OpenContextMenuItems
    {
        get
        {
            foreach (var menu in new[]
                     {
                         _folderTree.ContextMenu,
                         _thisPcTree.ContextMenu,
                         HeaderStructureContextMenu,
                         _grid.ContextMenu,
                         _columnHeaderMenu,
                     })
            {
                if (menu is { IsOpen: true })
                {
                    return menu.Items.OfType<MenuItem>().ToArray();
                }
            }

            return [];
        }
    }

    internal void CloseKeyboardContextMenu()
    {
        if (_folderTree.ContextMenu is { IsOpen: true } explorer)
        {
            explorer.IsOpen = false;
        }

        if (_thisPcTree.ContextMenu is { IsOpen: true } thisPc)
        {
            thisPc.IsOpen = false;
        }

        if (HeaderStructureContextMenu is { IsOpen: true } structure)
        {
            structure.IsOpen = false;
        }

        if (_grid.ContextMenu is { IsOpen: true } list)
        {
            list.IsOpen = false;
        }

        if (_columnHeaderMenu is { IsOpen: true } columns)
        {
            columns.IsOpen = false;
        }
    }

    internal ContextMenu? ColumnHeaderContextMenuForTests => _columnHeaderMenu;

    /// <summary>選択中の実ファイル／フォルダをクリップボードへコピー（移動ではない）。</summary>
    public void CopySelected()
    {
        if (ActivePane == LibraryPane.ThisPc)
        {
            return;
        }

        CopyPaths(SelectedCopyPaths());
    }

    internal string[] SelectedCopyPaths() => CopyPathsFor(ActivePane);

    internal string[] SelectedRevealPaths() => RevealPathsFor(ActivePane);

    private void CopyPaths(string[] paths)
    {
        if (paths.Length == 0)
        {
            return;
        }

        ClearCutGhost();
        var origin = ActivePane == LibraryPane.Explorer || _browsePreviewActive
            ? LibraryShellFiles.OriginTree
            : LibraryShellFiles.OriginPlaylist;
        SystemClipboard.TrySetLibraryTransfer(paths, move: false, origin, Window.GetWindow(this));
        ShowTransferToast("Copy", paths);
    }

    public void CutSelected() => CutPaths(ActivePane);

    private void CutPaths(LibraryPane pane)
    {
        if (pane == LibraryPane.ThisPc)
        {
            return;
        }

        var paths = CopyPathsFor(pane);
        if (paths.Length == 0)
        {
            return;
        }
        var origin = pane == LibraryPane.Explorer || _browsePreviewActive
            ? LibraryShellFiles.OriginTree
            : LibraryShellFiles.OriginPlaylist;
        MarkCutGhost(paths);
        FocusPane(pane);
        SystemClipboard.TrySetLibraryTransfer(
            paths,
            move: true,
            origin,
            Window.GetWindow(this),
            () => FocusPane(pane));
        ShowTransferToast("Cut", paths);
    }

    /// <summary>アプリ終了時など、開いている Acrylic トーストを即閉じる。</summary>
    public void HideAcrylicToasts()
    {
        _transferToast.Hide(instant: true);
        HideExplorerTypeaheadToast();
    }

    /// <summary>10件までは表示名を1行ずつ、11件以上は件数だけ。</summary>
    public void ShowTransferToast(string action, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return;
        }

        EnsureTransferToastHost();
        var detail = paths.Count <= 10
            ? string.Join(Environment.NewLine, paths.Select(TransferDisplayName))
            : $"{paths.Count} items";
        var text = paths.Count is > 1 and <= 10
            ? action + Environment.NewLine + detail
            : $"{action}: {detail}";
        _transferToast.Show(text);
    }

    private void EnsureTransferToastHost()
    {
        if (_transferToast.PlacementTarget is not null)
        {
            return;
        }

        // コピー／切り取り等のファイル一覧は左寄せ。
        _transferToast.TextAlignment = TextAlignment.Left;
        _transferToast.Padding = DesignMetrics.PlaylistVideoTimecodePadding;
        _transferToast.FontSize = DesignMetrics.From96(22);
        // ウィンドウ中央（ライブラリ領域中央だと上寄りになる）。
        var window = Window.GetWindow(this);
        _transferToast.PlacementTarget = window?.Content as UIElement ?? _root;
        _transferToast.Placement = PlacementMode.Center;
    }

    private static string TransferDisplayName(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? trimmed : name;
    }

    /// <summary>切り取り中のパスを暗くする。前の切り取り表示は消す。</summary>
    public void MarkCutGhost(IReadOnlyList<string> paths)
    {
        _cutPaths.Clear();
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            if (PathUtil.TryNormalizePrefix(path, out var full))
            {
                _cutPaths.Add(full);
            }
        }

        RefreshCutChrome();
    }

    /// <summary>切り取りの暗転を消す。表示が変わったら true。</summary>
    public bool ClearCutGhost()
    {
        if (_cutPaths.Count == 0)
        {
            return false;
        }

        _cutPaths.Clear();
        RefreshCutChrome();
        return true;
    }

    private bool IsCutPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || _cutPaths.Count == 0)
        {
            return false;
        }

        return PathUtil.TryNormalizePrefix(path, out var full) && _cutPaths.Contains(full);
    }

    private void RefreshCutChrome()
    {
        ApplyCutChromeToTree(_folderTree.Items);
        foreach (var row in _rows)
        {
            row.CutPending = row.Tag switch
            {
                DocumentSession session => IsCutPath(session.Document.SourcePath),
                string path when row.IsBrowsePreview => IsCutPath(path),
                _ => false,
            };
        }
    }

    private void ApplyCutChromeToTree(ItemCollection items)
    {
        foreach (var raw in items)
        {
            if (raw is not TreeViewItem item)
            {
                continue;
            }

            if (item.Tag is string path)
            {
                ApplyFolderHeader(item, FolderHeaderText(item), LibraryExplorerPaths.IsMissing(path));
            }

            if (item.Items.Count > 0)
            {
                ApplyCutChromeToTree(item.Items);
            }
        }
    }

    public void RemapFilesystemPaths(string oldPrefix, string newPrefix, bool refreshTree, string? selectFolder)
    {
        RemapBrowsePreviewFolders(oldPrefix, newPrefix);

        var thisPcExpanded = _thisPcExpanded.ToArray();
        _thisPcExpanded.Clear();
        foreach (var path in thisPcExpanded)
        {
            if (LibraryThisPcPaths.IsNonFolderNode(path))
            {
                _thisPcExpanded.Add(path);
                continue;
            }

            _thisPcExpanded.Add(
                LibraryFileTransfer.TryMapPath(path, oldPrefix, newPrefix, out var mappedThisPc)
                    ? NormalizeFolderPath(mappedThisPc)
                    : path);
        }

        var expanded = _explorerExpanded.ToArray();
        _explorerExpanded.Clear();
        foreach (var path in expanded)
        {
            _explorerExpanded.Add(
                LibraryFileTransfer.TryMapPath(path, oldPrefix, newPrefix, out var mapped)
                    ? NormalizeFolderPath(mapped)
                    : path);
        }

        var rootsChanged = false;
        var nextRoots = new string[_explorerRoots.Length];
        for (var i = 0; i < _explorerRoots.Length; i++)
        {
            if (LibraryFileTransfer.TryMapPath(_explorerRoots[i], oldPrefix, newPrefix, out var mapped)
                && !string.Equals(mapped, _explorerRoots[i], StringComparison.Ordinal))
            {
                nextRoots[i] = mapped;
                rootsChanged = true;
            }
            else
            {
                nextRoots[i] = _explorerRoots[i];
            }
        }

        if (rootsChanged)
        {
            SetExplorerRoots(nextRoots);
            ExplorerRootsChanged?.Invoke(this, _explorerRoots);
            RefreshThisPc();
        }
        else if (refreshTree)
        {
            RefreshExplorer();
            RefreshThisPc();
        }

        if (!string.IsNullOrWhiteSpace(selectFolder))
        {
            RevealFolder(selectFolder);
        }
    }

    /// <summary>
    /// 指定フォルダを選び、キーボードフォーカスもツリーへ移す。
    /// （選択だけだと Ctrl+V がプレイリスト側のまま「同じ場所」になる。）
    /// </summary>
    public void FocusExplorerFolder(string path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            RevealFolder(path);
        }

        FocusExplorer();
    }

    /// <summary>このPCツリーで指定フォルダを選び、フォーカスも移す。</summary>
    public void FocusThisPcFolder(string path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            RevealThisPcFolder(path);
        }

        FocusThisPc();
    }

    private string[] CopyPathsFor(LibraryPane pane) =>
        pane switch
        {
            LibraryPane.Explorer => SelectedExplorerTransferPaths(),
            LibraryPane.ThisPc => LibraryShellFiles.ExistingPaths(SelectedThisPcFolders),
            _ => _browsePreviewActive
                ? LibraryShellFiles.ExistingPaths(SelectedBrowsePreviewDiskPaths())
                : SelectedPlaylistCopyPaths(),
        };

    /// <summary>名前／パスの文字列コピー用。簡易表示でも選んだ実パスを返す。</summary>
    private string[] ViewPathsFor(LibraryPane pane) =>
        pane == LibraryPane.List && _browsePreviewActive
            ? LibraryShellFiles.ExistingPaths(SelectedBrowsePreviewDiskPaths())
            : CopyPathsFor(pane);

    private string[] RevealPathsFor(LibraryPane pane) =>
        pane switch
        {
            LibraryPane.Explorer => LibraryShellFiles.ExistingPaths(SelectedExplorerFolders),
            LibraryPane.ThisPc => LibraryShellFiles.ExistingPaths(SelectedThisPcFolders),
            _ => _browsePreviewActive
                ? LibraryShellFiles.ExistingPaths(SelectedBrowsePreviewDiskPaths())
                : SelectedPlaylistCopyPaths(),
        };

    private static bool OpenOwnedContextMenu(FrameworkElement owner)
    {
        if (owner.ContextMenu is not { } menu)
        {
            return false;
        }

        var anchor = Keyboard.FocusedElement as FrameworkElement;
        if (anchor is null
            || (!ReferenceEquals(anchor, owner) && !owner.IsAncestorOf(anchor)))
        {
            anchor = owner;
        }

        menu.PlacementTarget = anchor;
        menu.Placement = PlacementMode.Center;
        menu.IsOpen = true;
        return true;
    }

    public void MoveSelection(int delta, bool extend = false, bool wrap = true)
    {
        if (delta == 0)
        {
            return;
        }

        var files = SnapshotPlaylistFiles();
        var count = files.Count;
        if (count <= 0)
        {
            return;
        }

        var from = PlaylistFileIndexOfSelected(files);
        var index = from;
        if (index < 0)
        {
            index = delta > 0 ? 0 : count - 1;
        }
        else if (extend)
        {
            // Shift 範囲選択は端で止める（反対側へ回ると範囲が崩れる）。
            index = Math.Clamp(index + delta, 0, count - 1);
        }
        else
        {
            // 単発は先頭の↑→末尾、末尾の↓→先頭。長押し連続は wrap=false で端に一旦止まる。
            index = LibraryPlayerMode.StepLoopIndex(count, index, delta, wrap);
        }

        if (index < 0)
        {
            return;
        }

        ApplyMoveSelectionFile(index, extend, files);
    }

    /// <summary>
    /// グループ境界へジャンプ。Ctrl+Shift+↑↓（extend）は現グループの端まで選択し、
    /// 既に端なら隣グループの端へ伸ばす。非 extend は隣グループ先頭へ。
    /// </summary>
    public void MoveSelectionByGroup(int direction, bool extend = false)
    {
        if (direction == 0)
        {
            return;
        }

        var files = SnapshotPlaylistFiles();
        var count = files.Count;
        if (count <= 0)
        {
            return;
        }

        var index = PlaylistFileIndexOfSelected(files);
        if (index < 0)
        {
            index = direction > 0 ? 0 : count - 1;
        }
        else
        {
            index = extend
                ? FindPlaylistGroupExtendIndex(files, index, direction)
                : FindPlaylistGroupEdgeIndex(files, index, direction);
        }

        ApplyMoveSelectionFile(index, extend, files);
    }

    public void MoveSelectionToEdge(int edge, bool extend = false)
    {
        var files = SnapshotPlaylistFiles();
        var index = LibraryPlayerMode.EdgeIndex(files.Count, edge);
        if (index < 0)
        {
            return;
        }

        ApplyMoveSelectionFile(index, extend, files);
    }

    /// <summary>
    /// エクスプローラーと同じ Page 挙動。
    /// まず今見えている範囲の端へ。既に端なら1ページ分スクロールして新しい端へ。
    /// </summary>
    public void MoveSelectionPage(int direction, bool extend = false, bool wrap = true)
    {
        if (direction == 0)
        {
            return;
        }

        var files = SnapshotPlaylistFiles();
        if (files.Count == 0)
        {
            return;
        }

        var current = PlaylistFileIndexOfSelected(files);
        if (current < 0)
        {
            ApplyMoveSelectionFile(direction > 0 ? 0 : files.Count - 1, extend, files);
            return;
        }

        if (!TryGetVisiblePlaylistFileRange(files, out var firstVisible, out var lastVisible))
        {
            var step = LibraryPlayerMode.PageStep(VisibleRowCount());
            var fallback = direction > 0
                ? Math.Min(files.Count - 1, current + step)
                : Math.Max(0, current - step);
            if (fallback == current)
            {
                if (!wrap || extend)
                {
                    return;
                }

                fallback = direction > 0 ? 0 : files.Count - 1;
            }

            ApplyMoveSelectionFile(fallback, extend, files);
            return;
        }

        int target;
        if (direction > 0)
        {
            // PageDown: 未端なら可視最下段へ（スクロールなし）。
            // 端なら現在行を新しい先頭にし、そのページの可視最下段へ。
            if (current < lastVisible)
            {
                target = lastVisible;
            }
            else
            {
                target = ResolvePlaylistPageTargetAfterScroll(files, current, pageDown: true);
                if (target == current)
                {
                    if (!wrap || extend)
                    {
                        return;
                    }

                    target = 0;
                }
            }
        }
        else if (current > firstVisible)
        {
            // PageUp: 未端なら可視最上段へ。
            target = firstVisible;
        }
        else
        {
            target = ResolvePlaylistPageTargetAfterScroll(files, current, pageDown: false);
            if (target == current)
            {
                if (!wrap || extend)
                {
                    return;
                }

                target = files.Count - 1;
            }
        }

        ApplyMoveSelectionFile(target, extend, files);
    }

    /// <summary>Shift+Page キーリピートのまとめ用。表示行数に応じた1ページ分の行数。</summary>
    internal int PlaylistPageStepRows() => LibraryPlayerMode.PageStep(VisibleRowCount());

    private List<LibraryFileRow> SnapshotPlaylistFiles()
    {
        if (_playlistFilesSnapshot is not null
            && _playlistFilesSnapshotGeneration == _syncGeneration)
        {
            return _playlistFilesSnapshot;
        }

        var files = new List<LibraryFileRow>(_items.Count);
        foreach (var row in PlaylistRows())
        {
            // ツリー軽量プレビューはパス文字列タグ。通常行は DocumentSession。
            if (row.Tag is DocumentSession || (_browsePreviewActive && row.IsBrowsePreview))
            {
                files.Add(row);
            }
        }

        _playlistFilesSnapshot = files;
        _playlistFilesSnapshotGeneration = _syncGeneration;
        return files;
    }

    private int PlaylistFileIndexOfSelected(IReadOnlyList<LibraryFileRow> files)
    {
        // 範囲選択中は SelectedItem を動かさない（代入すると Extended で全選択が潰れる）。
        // キャレット行を優先して次の Shift+↑↓ 位置を決める。
        if (_playlistCaretRow is not null)
        {
            for (var i = 0; i < files.Count; i++)
            {
                if (ReferenceEquals(files[i], _playlistCaretRow))
                {
                    return i;
                }
            }

            // クリア後の古い行オブジェクト。同じセッションの束縛行があればそこに付け替える。
            if (_playlistCaretRow.Tag is DocumentSession caretSession)
            {
                for (var i = 0; i < files.Count; i++)
                {
                    if (files[i].Tag is DocumentSession session
                        && ReferenceEquals(session, caretSession))
                    {
                        _playlistCaretRow = files[i];
                        return i;
                    }
                }
            }

            _playlistCaretRow = null;
        }

        var selected = SelectedSession;
        if (selected is null)
        {
            return -1;
        }

        for (var i = 0; i < files.Count; i++)
        {
            if (files[i].Tag is DocumentSession session && ReferenceEquals(session, selected))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>隣グループの先頭（↓／↑とも）へ。非 extend のジャンプ用。</summary>
    private static int FindPlaylistGroupEdgeIndex(
        IReadOnlyList<LibraryFileRow> files,
        int index,
        int direction)
    {
        index = Math.Clamp(index, 0, files.Count - 1);
        var key = files[index].GroupKey ?? string.Empty;
        if (direction > 0)
        {
            for (var i = index + 1; i < files.Count; i++)
            {
                if (!string.Equals(files[i].GroupKey ?? string.Empty, key, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return files.Count - 1;
        }

        for (var i = index - 1; i >= 0; i--)
        {
            if (!string.Equals(files[i].GroupKey ?? string.Empty, key, StringComparison.Ordinal))
            {
                // 前グループの先頭へ（そのグループ内をさらに遡る）。
                var prevKey = files[i].GroupKey ?? string.Empty;
                while (i > 0
                    && string.Equals(files[i - 1].GroupKey ?? string.Empty, prevKey, StringComparison.Ordinal))
                {
                    i--;
                }

                return i;
            }
        }

        return 0;
    }

    /// <summary>
    /// 範囲選択用。現グループの端（↓＝末尾／↑＝先頭）へ。
    /// 既に端なら隣グループの同じ側の端へ伸ばす（次グループ先頭は含めない）。
    /// </summary>
    private static int FindPlaylistGroupExtendIndex(
        IReadOnlyList<LibraryFileRow> files,
        int index,
        int direction)
    {
        index = Math.Clamp(index, 0, files.Count - 1);
        var key = files[index].GroupKey ?? string.Empty;
        if (direction > 0)
        {
            var last = index;
            for (var i = index + 1; i < files.Count; i++)
            {
                if (!string.Equals(files[i].GroupKey ?? string.Empty, key, StringComparison.Ordinal))
                {
                    break;
                }

                last = i;
            }

            if (last > index)
            {
                return last;
            }

            if (index >= files.Count - 1)
            {
                return index;
            }

            var nextKey = files[index + 1].GroupKey ?? string.Empty;
            var nextLast = index + 1;
            for (var i = index + 2; i < files.Count; i++)
            {
                if (!string.Equals(files[i].GroupKey ?? string.Empty, nextKey, StringComparison.Ordinal))
                {
                    break;
                }

                nextLast = i;
            }

            return nextLast;
        }

        var first = index;
        for (var i = index - 1; i >= 0; i--)
        {
            if (!string.Equals(files[i].GroupKey ?? string.Empty, key, StringComparison.Ordinal))
            {
                break;
            }

            first = i;
        }

        if (first < index)
        {
            return first;
        }

        if (index <= 0)
        {
            return index;
        }

        var prevKey = files[index - 1].GroupKey ?? string.Empty;
        var prevFirst = index - 1;
        for (var i = index - 2; i >= 0; i--)
        {
            if (!string.Equals(files[i].GroupKey ?? string.Empty, prevKey, StringComparison.Ordinal))
            {
                break;
            }

            prevFirst = i;
        }

        return prevFirst;
    }

    private void ApplyMoveSelectionFile(
        int index,
        bool extend,
        IReadOnlyList<LibraryFileRow>? files = null)
    {
        files ??= SnapshotPlaylistFiles();
        if ((uint)index >= (uint)files.Count)
        {
            return;
        }

        var fromIndex = PlaylistFileIndexOfSelected(files);
        // 端へのリピートなど、位置が変わらない移動は捨てる（Page 押し続け末尾で毎フレーム動いていた）。
        if (!extend && fromIndex == index)
        {
            return;
        }

        // ↑↓ で選択移動するときは、Alt 閲覧モードを解除して行を追従させる。
        ClearPlaylistViewportBrowse();

        // 実スクロール前でも、溢れていればナビキーでバーを出す（押し続け中は一度だけ）。
        if (!_playlistNavRevealArmed)
        {
            _playlistNavRevealArmed = true;
            LibraryScrollReveal.RevealTemporarilyIfScrollable(_grid);
        }

        var row = files[index];
        // ScrollIntoView／仮想化のあいだも _syncing と _deferActivate を維持する。
        // 先に外すと、レイアウトが SelectedItem を先頭へ寄せた瞬間に
        // Grid_SelectionChanged がシアンを上へ吸い戻し、↓連打で即再現する。
        // EnsureRowVisible の Loaded 再アサートより後まで _deferActivate を残し、
        // ナビキー押し続け中はキー離し（FlushPlaylistMoveDefer）まで外さない。
        var moveGen = ++_playlistMoveDeferGeneration;
        // lite は Page 押しっぱなし専用。↑↓ に使うとキー離しの再 Ensure でセンターロック感になる。
        var liteScroll = !extend && IsPlaylistPageNavigationKeyHeld();
        _deferActivate = true;
        _playlistDeferNotifyActivate = true;
        _syncing = true;
        SuspendPlaylistSelectionNotify();
        try
        {
            if (!extend)
            {
                _anchorIndex = index;
                _playlistRangeCaretIndex = -1;
                MovePlaylistSingleSelectionTo(row);
                if (liteScroll)
                {
                    // DataGrid.SelectedItem 代入は仮想化＋グループで十数 ms かかる。
                    // Page 押し中はシアン帯とキャレットだけ進め、離したときに同期する。
                    _playlistCaretRow = row;
                    _playlistMoveLiteScrollPending = true;
                }
                else
                {
                    SyncPlaylistCaretToGrid(row);
                }
            }
            else
            {
                // アンカーが無い／帯維持中にキャレットへ寄ったあとも、連続帯の反対端から伸ばす。
                _anchorIndex = ResolvePlaylistExtendAnchor(files, index);

                // SelectPlaylistFileRange も _syncing を触るので、ネストではなく中身だけ使う。
                ApplyPlaylistFileRangeCore(_anchorIndex, index, files);
            }

            if (!liteScroll)
            {
                // キー移動は SelectedItem だけ変えがちで、CurrentItem が先頭のまま残る。
                PinSelectionCurrent();
                EnsureListFocused(pinCurrent: false);
                EnsureRowVisible(row);
                ReassertPlaylistMoveSelection(row, extend);
            }
            else
            {
                // キー処理ではスクロールしない。Idle で追従。
                // 可視範囲内（端への移動）は offset 据え置き。ページ送り時だけ合わせる。
                NotePlaylistLiteScrollTarget(files, fromIndex, index);
                SetPlaylistJacketLiteChrome(true);
                _playlistGroupViewportDirty = true;
                QueuePlaylistLiteScrollChase();
            }
        }
        finally
        {
            _syncing = false;
            ResumePlaylistSelectionNotify();
            ScheduleEndPlaylistMoveDefer(moveGen);
        }
    }

    /// <summary>Page ジェスチャを開始する。リピート Flush でも lite を維持する。</summary>
    internal void ArmPlaylistPageNavLite() => _playlistPageNavLiteArmed = true;

    /// <summary>
    /// Page の目標 VerticalOffset（エクスプローラー相当）。
    /// いま見えている行への移動はスクロールしない。
    /// ページ送り時は旧選択を反対端へ（PageDown: 旧下端→新しい先頭）。
    /// </summary>
    private void NotePlaylistLiteScrollTarget(
        IReadOnlyList<LibraryFileRow> files,
        int fromFileIndex,
        int toFileIndex)
    {
        _playlistLiteScrollTargetFileIndex = toFileIndex;
        if (FindDataGridScrollViewer() is not { } scroll
            || (uint)toFileIndex >= (uint)files.Count)
        {
            return;
        }

        // 可視範囲内（最下段／最上段への移動）は飛ばさない。
        if (IsPlaylistRowFullyInViewport(files[toFileIndex]))
        {
            _playlistLiteScrollTargetOffset = scroll.VerticalOffset;
            return;
        }

        var viewport = PlaylistViewportItemCount(scroll);
        var pageDown = fromFileIndex < 0 || toFileIndex >= fromFileIndex;
        double target;
        if (pageDown && fromFileIndex >= 0 && (uint)fromFileIndex < (uint)files.Count)
        {
            // エクスプローラー: 旧選択（可視下端）が新しい先頭になる。
            target = GroupedItemOffsetForFileIndex(files, fromFileIndex);
        }
        else if (!pageDown && fromFileIndex >= 0 && (uint)fromFileIndex < (uint)files.Count)
        {
            // PageUp: 旧選択（可視上端）が新しい末尾になる。
            target = GroupedItemOffsetForFileIndex(files, fromFileIndex) - (viewport - 1);
        }
        else
        {
            var itemOffset = GroupedItemOffsetForFileIndex(files, toFileIndex);
            target = pageDown
                ? itemOffset - (viewport - 1)
                : itemOffset;
        }

        _playlistLiteScrollTargetOffset = Math.Clamp(
            target,
            0,
            Math.Max(0, scroll.ScrollableHeight));
    }

    private void QueuePlaylistLiteScrollChase()
    {
        if (_playlistLiteScrollChaseQueued)
        {
            return;
        }

        _playlistLiteScrollChaseQueued = true;
        var gen = ++_playlistLiteScrollChaseGeneration;
        Dispatcher.BeginInvoke(
            () =>
            {
                if (gen != _playlistLiteScrollChaseGeneration)
                {
                    return;
                }

                _playlistLiteScrollChaseQueued = false;
                ChasePlaylistLiteScrollStep();
            },
            DispatcherPriority.ContextIdle);
    }

    /// <summary>
    /// Page lite の追従。1 Idle あたり最大 <see cref="PlaylistLiteScrollChaseStep"/> Item。
    /// 目標 offset は <see cref="NotePlaylistLiteScrollTarget"/> が決める（最下段／最上段）。
    /// </summary>
    private void FinishPlaylistLiteScrollCatchUp()
    {
        if (!_playlistLiteScrollCatchUp)
        {
            return;
        }

        _playlistLiteScrollCatchUp = false;
        SetPlaylistJacketLiteChrome(false);
        _playlistGroupViewportDirty = true;
        FlushDeferredGroupViewportIfNeeded();
        FlushDeferredGroupJacketDecodes();
    }

    private void ChasePlaylistLiteScrollStep()
    {
        if (_playlistLiteScrollTargetOffset is not double targetOffset
            || FindDataGridScrollViewer() is not { } scroll)
        {
            FinishPlaylistLiteScrollCatchUp();
            return;
        }

        var target = Math.Clamp(targetOffset, 0, Math.Max(0, scroll.ScrollableHeight));
        var current = scroll.VerticalOffset;
        var remain = target - current;
        if (Math.Abs(remain) < 0.5)
        {
            FinishPlaylistLiteScrollCatchUp();
            return;
        }

        var step = Math.Sign(remain) * Math.Min(Math.Abs(remain), PlaylistLiteScrollChaseStep);
        var next = current + step;
        SetPlaylistJacketLiteChrome(true);
        _playlistGroupViewportDirty = true;
        _playlistScrollIntentDepth++;
        try
        {
            scroll.ScrollToVerticalOffset(next);
        }
        finally
        {
            _playlistScrollIntentDepth--;
        }

        if (_playlistMoveLiteScrollPending
            || _playlistPageNavLiteArmed
            || _playlistLiteScrollCatchUp)
        {
            QueuePlaylistLiteScrollChase();
        }
    }

    /// <summary>
    /// 長押し Page が端に付いたか。true なら Queue せずキーだけ消費する
    /// （末尾での空 Queue＋ログ flush が硬直に見えていた）。
    /// </summary>
    internal bool IsPlaylistCaretAtEdge(int direction)
    {
        var files = SnapshotPlaylistFiles();
        if (files.Count == 0)
        {
            return true;
        }

        var index = PlaylistFileIndexOfSelected(files);
        if (index < 0)
        {
            return false;
        }

        return direction < 0 ? index <= 0 : index >= files.Count - 1;
    }

    /// <summary>キャレットの曲インデックス。未選択は -1。</summary>
    internal int PlaylistCaretFileIndex()
    {
        var files = SnapshotPlaylistFiles();
        return PlaylistFileIndexOfSelected(files);
    }

    /// <summary>Page ジェスチャ中だけ true。↑↓ の体験は従来の EnsureRowVisible のまま。</summary>
    private bool IsPlaylistPageNavigationKeyHeld() =>
        _playlistPageNavLiteArmed
        || (PlaylistNavigationKeyHeldForTest?.Invoke()
            ?? (Keyboard.IsKeyDown(Key.PageUp) || Keyboard.IsKeyDown(Key.PageDown)));

    /// <summary>
    /// ScrollUnit.Item＋グループ化での縦オフセット。各グループ見出しを 1 Item と数える。
    /// </summary>
    private static int GroupedItemOffsetForFileIndex(IReadOnlyList<LibraryFileRow> files, int fileIndex)
    {
        if (files.Count == 0 || fileIndex < 0)
        {
            return 0;
        }

        fileIndex = Math.Min(fileIndex, files.Count - 1);
        var groups = 0;
        string? prev = null;
        for (var i = 0; i <= fileIndex; i++)
        {
            var key = files[i].GroupKey ?? string.Empty;
            if (prev is null || !string.Equals(key, prev, StringComparison.Ordinal))
            {
                groups++;
                prev = key;
            }
        }

        return fileIndex + groups;
    }

    /// <summary>ScrollUnit.Item の可視スロット数（端数は切り捨て＝完全に見える行）。</summary>
    private int PlaylistViewportItemCount(ScrollViewer? scroll = null)
    {
        scroll ??= FindDataGridScrollViewer();
        if (scroll is { CanContentScroll: true, ViewportHeight: >= 1 })
        {
            return Math.Max(1, (int)Math.Floor(scroll.ViewportHeight + 1e-9));
        }

        return Math.Max(1, VisibleRowCount());
    }

    /// <summary>
    /// 端にいる状態からの Page。現在行を反対端にし、そのページの新しい可視端の曲へ。
    /// </summary>
    private int ResolvePlaylistPageTargetAfterScroll(
        IReadOnlyList<LibraryFileRow> files,
        int currentFileIndex,
        bool pageDown)
    {
        if (files.Count == 0 || (uint)currentFileIndex >= (uint)files.Count)
        {
            return currentFileIndex;
        }

        var viewport = PlaylistViewportItemCount();
        var currentItem = GroupedItemOffsetForFileIndex(files, currentFileIndex);
        if (pageDown)
        {
            // 現在行が新しい先頭 → 新しい末尾 Item の曲。
            var bottomItem = currentItem + viewport - 1;
            var target = FileIndexAtOrBeforeGroupedItem(files, bottomItem);
            if (target <= currentFileIndex)
            {
                target = Math.Min(files.Count - 1, currentFileIndex + 1);
            }

            return target;
        }

        // 現在行が新しい末尾 → 新しい先頭 Item の曲。
        var topItem = Math.Max(0, currentItem - (viewport - 1));
        var upTarget = FileIndexAtOrAfterGroupedItem(files, topItem);
        if (upTarget >= currentFileIndex)
        {
            upTarget = Math.Max(0, currentFileIndex - 1);
        }

        return upTarget;
    }

    /// <summary>
    /// いま完全に見えている曲の先頭／末尾インデックス（エクスプローラー Page 用）。
    /// </summary>
    private bool TryGetVisiblePlaylistFileRange(
        IReadOnlyList<LibraryFileRow> files,
        out int firstFileIndex,
        out int lastFileIndex)
    {
        firstFileIndex = -1;
        lastFileIndex = -1;
        if (files.Count == 0 || FindDataGridScrollViewer() is not { } scroll)
        {
            return false;
        }

        var topItem = (int)Math.Floor(scroll.VerticalOffset + 1e-9);
        var viewport = PlaylistViewportItemCount(scroll);
        var bottomItem = topItem + viewport - 1;
        firstFileIndex = FileIndexAtOrAfterGroupedItem(files, topItem);
        lastFileIndex = FileIndexAtOrBeforeGroupedItem(files, bottomItem);
        if (firstFileIndex < 0 || lastFileIndex < 0)
        {
            return false;
        }

        if (lastFileIndex < firstFileIndex)
        {
            lastFileIndex = firstFileIndex;
        }

        return true;
    }

    /// <summary>平坦 Item 位置がヘッダならそのグループ先頭曲、曲ならその曲。</summary>
    private static int FileIndexAtOrAfterGroupedItem(IReadOnlyList<LibraryFileRow> files, int itemOffset)
    {
        if (files.Count == 0)
        {
            return -1;
        }

        var item = 0;
        string? prev = null;
        for (var i = 0; i < files.Count; i++)
        {
            var key = files[i].GroupKey ?? string.Empty;
            if (prev is null || !string.Equals(key, prev, StringComparison.Ordinal))
            {
                if (itemOffset <= item)
                {
                    return i;
                }

                item++;
                prev = key;
            }

            if (itemOffset <= item)
            {
                return i;
            }

            item++;
        }

        return files.Count - 1;
    }

    /// <summary>平坦 Item 位置がヘッダなら直前の曲、曲ならその曲。</summary>
    private static int FileIndexAtOrBeforeGroupedItem(IReadOnlyList<LibraryFileRow> files, int itemOffset)
    {
        if (files.Count == 0)
        {
            return -1;
        }

        var item = 0;
        string? prev = null;
        var lastFile = -1;
        for (var i = 0; i < files.Count; i++)
        {
            var key = files[i].GroupKey ?? string.Empty;
            if (prev is null || !string.Equals(key, prev, StringComparison.Ordinal))
            {
                if (item >= itemOffset)
                {
                    return lastFile >= 0 ? lastFile : i;
                }

                item++;
                prev = key;
            }

            lastFile = i;
            if (item >= itemOffset)
            {
                return i;
            }

            item++;
        }

        return lastFile;
    }

    private bool IsPlaylistRowFullyInViewport(LibraryFileRow row)
    {
        if (_grid.ItemContainerGenerator.ContainerFromItem(row) is not FrameworkElement element
            || _grid.ActualHeight <= 0)
        {
            return false;
        }

        try
        {
            var bounds = element.TransformToAncestor(_grid)
                .TransformBounds(new Rect(element.RenderSize));
            var top = RowsViewportTop();
            var bottom = RowsViewportBottom();
            return bounds.Top >= top && bounds.Bottom <= bottom;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// ↑↓ 連打の <see cref="_deferActivate"/> を、レイアウト／仮想化のあとで外す。
    /// ナビキー押し中は残し、キー離しの <see cref="FlushPlaylistMoveDefer"/> で確定する。
    /// </summary>
    private void ScheduleEndPlaylistMoveDefer(int moveGen)
    {
        Dispatcher.BeginInvoke(
            () =>
            {
                if (moveGen != _playlistMoveDeferGeneration)
                {
                    return;
                }

                if (IsPlaylistNavigationKeyHeld())
                {
                    // 押し続け中は SelectionChanged にシアンを奪わせない。
                    return;
                }

                CompletePlaylistMoveDefer(moveGen);
            },
            DispatcherPriority.ContextIdle);
    }

    /// <summary>
    /// キー離しで、押し続け中に延ばしていた移動用 <see cref="_deferActivate"/> を外す。
    /// </summary>
    internal void FlushPlaylistMoveDefer()
    {
        // Page lite のときだけ、離したときに SelectedItem／位置を確定する。
        // ↑↓ では MoveSelection 時点で済みなので、ここでもう一度 Ensure すると二重補正になる。
        // Activate より先にキャレットへ SelectedItem を合わせ、旧行→新行の二重 SessionActivated を避ける。
        var finalizeLite = _playlistMoveLiteScrollPending || _playlistPageNavLiteArmed;
        _playlistMoveLiteScrollPending = false;
        _playlistPageNavLiteArmed = false;
        // 大きな一発 Scroll／Ensure はしない。追従スクロールを Idle で続け、KeyUp はすぐ返す。
        // CatchUp 中は BringIntoView（選択を最上段へ）を握る。
        if (finalizeLite && _playlistLiteScrollTargetFileIndex >= 0)
        {
            if (_playlistLiteScrollTargetOffset is null
                && FindDataGridScrollViewer() is { } liveScroll)
            {
                _playlistLiteScrollTargetOffset = liveScroll.VerticalOffset;
            }

            _playlistLiteScrollCatchUp = true;
            QueuePlaylistLiteScrollChase();
        }

        var resumeSelectionNotify = false;
        _playlistSuppressGroupViewportQueue = true;
        try
        {
            if (finalizeLite && ResolvePlaylistCaretRow() is { } caret)
            {
                // SelectedItem 代入は ScrollViewer 経由で最上段寄せしうる。
                // SCP 抑止に加え、同期前後で相対 target／現在 offset へ戻す。
                var restoreOffset = _playlistLiteScrollTargetOffset;
                if (restoreOffset is null
                    && FindDataGridScrollViewer() is { } beforeSync)
                {
                    restoreOffset = beforeSync.VerticalOffset;
                }

                _syncing = true;
                _suppressPlaylistBringIntoView = true;
                SuspendPlaylistSelectionNotify();
                resumeSelectionNotify = true;
                try
                {
                    SyncPlaylistCaretToGrid(caret);
                    PinSelectionCurrent();
                    ReassertPlaylistMoveSelection(caret, extend: false);
                    if (restoreOffset is double keepY
                        && FindDataGridScrollViewer() is { } afterSync
                        && Math.Abs(afterSync.VerticalOffset - keepY) > 0.5)
                    {
                        _playlistScrollIntentDepth++;
                        try
                        {
                            afterSync.ScrollToVerticalOffset(
                                Math.Clamp(keepY, 0, Math.Max(0, afterSync.ScrollableHeight)));
                        }
                        finally
                        {
                            _playlistScrollIntentDepth--;
                        }
                    }
                }
                finally
                {
                    // CatchUp 中は RequestBringIntoView 側で抑止を継続する。
                    _suppressPlaylistBringIntoView = false;
                    _syncing = false;
                }
            }

            CompletePlaylistMoveDefer(_playlistMoveDeferGeneration);

            _playlistNavRevealArmed = false;

            if (resumeSelectionNotify)
            {
                // ラウドネス等は KeyUp 同期経路から外す（698ms の主因だった）。
                Dispatcher.BeginInvoke(
                    () => ResumePlaylistSelectionNotify(),
                    DispatcherPriority.Background);
            }
        }
        finally
        {
            _playlistSuppressGroupViewportQueue = false;
        }

        if (!finalizeLite)
        {
            _playlistStickyFlushGeneration++;
            _playlistStickyFlushTimer?.Stop();
            _playlistScrollBurstCount = 0;
            FlushDeferredGroupViewportIfNeeded();
            FlushDeferredGroupJacketDecodes();
        }
    }

    private void CompletePlaylistMoveDefer(int moveGen)
    {
        if (moveGen != _playlistMoveDeferGeneration)
        {
            return;
        }

        if (ResolvePlaylistCaretRow() is { } caret)
        {
            ReassertPlaylistCaretOnly(caret);
        }

        var wasDeferred = _deferActivate;
        var notifyActivate = _playlistDeferNotifyActivate;
        _deferActivate = false;
        _playlistDeferNotifyActivate = true;
        if (!wasDeferred)
        {
            return;
        }

        // 遅延中に飛ばした SessionActivated を、今のキャレットへ一度だけ通す。
        // ラウドネス等のメタ差し替え（notifyActivate=false）では起こさない。
        if (notifyActivate && !_syncing && SelectedSession is { } session)
        {
            RefreshGroupJacketsForActiveRow();
            SessionActivated?.Invoke(this, session);
        }

        if (!_grid.IsKeyboardFocusWithin
            && !IsHeaderStructureFocused
            && !IsExplorerFocused
            && !IsFavoritesFocused)
        {
            EnsureListFocused(pinCurrent: false);
        }
    }

    private void FlushDeferredGroupViewportIfNeeded()
    {
        if (!_playlistGroupViewportDirty)
        {
            return;
        }

        _playlistGroupViewportDirty = false;
        SetPlaylistJacketLiteChrome(false);
        BeginStickyBatch();
        try
        {
            GroupViewportChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            EndStickyBatch();
        }

        FlushDeferredGroupJacketDecodes();
    }

    private void BeginStickyBatch()
    {
        _stickyViewportTopCache = RowsViewportTop();
        _stickyHorizontalOffsetCache = GroupHorizontalOffset();
    }

    private void EndStickyBatch()
    {
        _stickyViewportTopCache = null;
        _stickyHorizontalOffsetCache = null;
    }

    internal double RowsViewportTopForSticky() => _stickyViewportTopCache ?? RowsViewportTop();

    internal double GroupHorizontalOffsetForSticky() =>
        _stickyHorizontalOffsetCache ?? GroupHorizontalOffset();

    private void SetPlaylistJacketLiteChrome(bool lite)
    {
        if (_playlistJacketLiteChrome == lite)
        {
            return;
        }

        _playlistJacketLiteChrome = lite;
        // 連打中に Collapsed にしたジャケットを、キー離しで必ず Reload する。
        if (lite)
        {
            _groupArtworkNotifyDeferred = true;
        }
    }

    internal bool PlaylistJacketLiteChrome => _playlistJacketLiteChrome;

    /// <summary>
    /// <see cref="EnsureRowVisible"/> 後に DataGrid が選択を先頭へ寄せていても、
    /// キー移動で狙った行へシアンと CurrentItem を戻す。
    /// </summary>
    private void ReassertPlaylistMoveSelection(LibraryFileRow row, bool extend)
    {
        if (!extend)
        {
            MovePlaylistSingleSelectionTo(row);
            SyncPlaylistCaretToGrid(row);
        }
        else
        {
            ReassertPlaylistCaretOnly(row);
            return;
        }

        PinSelectionCurrent();
    }

    /// <summary>
    /// 範囲選択の帯は触らず、キャレット／SelectedItem／CurrentItem だけ揃える。
    /// クリア後の ItemsSource 張り直しや ScrollIntoView でカーソルだけ消えたときに使う。
    /// </summary>
    private void ReassertPlaylistCaretOnly(LibraryFileRow row)
    {
        row = AsBoundPlaylistRow(row) ?? row;
        if (!IsBoundPlaylistRow(row))
        {
            return;
        }

        if (!row.IsPlaylistSelected)
        {
            SetPlaylistRowSelected(row, true);
        }

        if (!ReferenceEquals(_playlistCaretRow, row)
            || !ReferenceEquals(_grid.SelectedItem, row))
        {
            SyncPlaylistCaretToGrid(row);
        }

        PinSelectionCurrent();
    }

    private LibraryFileRow? ResolvePlaylistCaretRow()
    {
        if (_playlistCaretRow is not null
            && (_playlistCaretRow.Tag is DocumentSession
                || (_browsePreviewActive && _playlistCaretRow.IsBrowsePreview)))
        {
            var boundCaret = AsBoundPlaylistRow(_playlistCaretRow);
            if (boundCaret is null)
            {
                _playlistCaretRow = null;
            }
            else
            {
                if (!ReferenceEquals(_playlistCaretRow, boundCaret))
                {
                    _playlistCaretRow = boundCaret;
                }

                if (_playlistRangeCaretIndex >= 0
                    || boundCaret.IsPlaylistSelected
                    || ReferenceEquals(_grid.SelectedItem, boundCaret))
                {
                    return boundCaret;
                }
            }
        }

        if (_grid.CurrentItem is LibraryFileRow current)
        {
            var boundCurrent = AsBoundPlaylistRow(current);
            if (boundCurrent is not null)
            {
                return boundCurrent;
            }
        }

        return AsBoundPlaylistRow(_grid.SelectedItem as LibraryFileRow);
    }

    private void SelectPlaylistFileRange(
        int from,
        int to,
        IReadOnlyList<LibraryFileRow>? files = null)
    {
        files ??= SnapshotPlaylistFiles();
        if (files.Count <= 0)
        {
            return;
        }

        _syncing = true;
        SuspendPlaylistSelectionNotify();
        try
        {
            ApplyPlaylistFileRangeCore(from, to, files);
        }
        finally
        {
            _syncing = false;
            ResumePlaylistSelectionNotify();
        }
    }

    /// <summary>
    /// 範囲選択の本体。<see cref="SelectPlaylistFileRange"/> とキー移動中（既に _syncing）の両方から使う。
    /// </summary>
    private void ApplyPlaylistFileRangeCore(
        int from,
        int to,
        IReadOnlyList<LibraryFileRow> files)
    {
        var count = files.Count;
        if (count <= 0)
        {
            return;
        }

        from = Math.Clamp(from, 0, count - 1);
        to = Math.Clamp(to, 0, count - 1);
        var lo = Math.Min(from, to);
        var hi = Math.Max(from, to);
        if (_playlistRangeCaretIndex < 0
            || !TryAdjustPlaylistFileRange(files, from, _playlistRangeCaretIndex, to))
        {
            SyncPlaylistFileRangeFull(files, lo, hi);
        }

        _playlistRangeCaretIndex = to;
        SyncPlaylistCaretToGrid(files[to]);
    }

    /// <summary>
    /// 同じアンカーからの連続範囲変更。端の増減だけ触る。前提が崩れていれば false。
    /// </summary>
    private bool TryAdjustPlaylistFileRange(
        IReadOnlyList<LibraryFileRow> files,
        int from,
        int oldTo,
        int newTo)
    {
        if ((uint)oldTo >= (uint)files.Count || oldTo == newTo)
        {
            return oldTo == newTo && (uint)oldTo < (uint)files.Count;
        }

        var oldLo = Math.Min(from, oldTo);
        var oldHi = Math.Max(from, oldTo);
        var expected = oldHi - oldLo + 1;
        if (_playlistSelectedRows.Count != expected)
        {
            return false;
        }

        var newLo = Math.Min(from, newTo);
        var newHi = Math.Max(from, newTo);

        for (var i = oldHi; i > newHi; i--)
        {
            SetPlaylistRowSelected(files[i], false);
        }

        for (var i = oldLo; i < newLo; i++)
        {
            SetPlaylistRowSelected(files[i], false);
        }

        for (var i = oldHi + 1; i <= newHi; i++)
        {
            SetPlaylistRowSelected(files[i], true);
        }

        for (var i = newLo; i < oldLo; i++)
        {
            SetPlaylistRowSelected(files[i], true);
        }

        return _playlistSelectedRows.Count == newHi - newLo + 1;
    }

    private void SyncPlaylistFileRangeFull(IReadOnlyList<LibraryFileRow> files, int lo, int hi)
    {
        var want = new HashSet<LibraryFileRow>();
        for (var i = lo; i <= hi; i++)
        {
            want.Add(files[i]);
        }

        if (_playlistSelectedRows.Count > 0)
        {
            foreach (var row in _playlistSelectedRows.ToArray())
            {
                if (!want.Contains(row))
                {
                    SetPlaylistRowSelected(row, false);
                }
            }
        }

        for (var i = lo; i <= hi; i++)
        {
            SetPlaylistRowSelected(files[i], true);
        }
    }

    private int VisibleRowCount()
    {
        if (FindDataGridScrollViewer() is { } scroll)
        {
            if (scroll.CanContentScroll && scroll.ViewportHeight >= 1)
            {
                return Math.Max(1, (int)scroll.ViewportHeight);
            }

            if (scroll.ViewportHeight > 0)
            {
                var rowHeight = RowHeightHint();
                if (rowHeight > 1)
                {
                    return Math.Max(1, (int)(scroll.ViewportHeight / rowHeight));
                }
            }
        }

        return 1;
    }

    /// <summary>選択は変えず、表示だけ1行単位で縦スクロールする。ScrollUnit.Item 前提。</summary>
    public void ScrollPlaylistByRows(int delta) => ScrollPlaylistByRows(delta, coalesceRepeat: false);

    /// <summary>
    /// 選択は変えず縦スクロールする。マウスホイールと同じく素の ScrollToVerticalOffset のみ。
    /// pin／Repin は使わない（重さの主因だった）。
    /// <paramref name="coalesceRepeat"/> 時はリピート差分を1フレームにまとめる。
    /// </summary>
    public void ScrollPlaylistByRows(int delta, bool coalesceRepeat)
    {
        if (delta == 0)
        {
            return;
        }

        if (coalesceRepeat)
        {
            BeginPlaylistAltScrollChrome();
            _playlistAltScrollPendingDelta += delta;
            SchedulePlaylistAltScrollApply();
            SchedulePlaylistAltScrollChromeFlush();
            return;
        }

        if (_playlistAltScrollPendingDelta != 0)
        {
            delta += _playlistAltScrollPendingDelta;
            _playlistAltScrollPendingDelta = 0;
        }

        ApplyWheelLikePlaylistScroll(delta);

        if (IsPlaylistAltScrollKeyHeld())
        {
            BeginPlaylistAltScrollChrome();
            SchedulePlaylistAltScrollChromeFlush();
        }
    }

    /// <summary>テスト用。null なら実キー状態を見る。</summary>
    internal Func<bool>? PlaylistAltScrollKeyHeldForTest { get; set; }

    /// <summary>テスト用。Alt スクロール中に sticky 更新を溜めているか。</summary>
    internal bool IsPlaylistAltScrollChromeActive => _playlistAltScrollChromeActive;

    /// <summary>テスト用。グループ sticky の遅延通知が未 Flush か。</summary>
    internal bool IsPlaylistGroupViewportDirty => _playlistGroupViewportDirty;

    private bool IsPlaylistAltScrollKeyHeld() =>
        PlaylistAltScrollKeyHeldForTest?.Invoke()
        ?? ((Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt))
            && (Keyboard.IsKeyDown(Key.Up) || Keyboard.IsKeyDown(Key.Down)));

    private void BeginPlaylistAltScrollChrome()
    {
        if (!_playlistAltScrollChromeActive)
        {
            _playlistAltScrollHoldStartMs = Environment.TickCount64;
        }

        _playlistAltScrollChromeActive = true;
        _playlistGroupViewportDirty = true;
        SetPlaylistJacketLiteChrome(true);
        if (_playlistAltScrollRevealArmed)
        {
            return;
        }

        _playlistAltScrollRevealArmed = true;
        LibraryScrollReveal.RevealTemporarily(_grid);
    }

    private long _playlistAltScrollHoldStartMs;

    private void SchedulePlaylistAltScrollApply()
    {
        if (_playlistAltScrollApplyQueued)
        {
            return;
        }

        _playlistAltScrollApplyQueued = true;
        Dispatcher.BeginInvoke(
            () =>
            {
                _playlistAltScrollApplyQueued = false;
                var pending = _playlistAltScrollPendingDelta;
                if (pending == 0)
                {
                    return;
                }

                _playlistAltScrollPendingDelta = 0;
                // 押しっぱなしが続くほど1フレームの移動量を増やす（キーリピート以上の巡航速度）。
                if (_playlistAltScrollHoldStartMs != 0)
                {
                    var held = Environment.TickCount64 - _playlistAltScrollHoldStartMs;
                    var boost = held >= 1200 ? 3 : held >= 500 ? 2 : 1;
                    if (boost > 1)
                    {
                        pending *= boost;
                    }
                }

                ApplyWheelLikePlaylistScroll(pending);
            },
            DispatcherPriority.Input);
    }

    private void SchedulePlaylistAltScrollChromeFlush()
    {
        var gen = ++_playlistAltScrollFlushGeneration;
        Dispatcher.BeginInvoke(
            () =>
            {
                if (gen != _playlistAltScrollFlushGeneration)
                {
                    return;
                }

                if (IsPlaylistAltScrollKeyHeld())
                {
                    return;
                }

                FlushPlaylistAltScrollChrome();
            },
            DispatcherPriority.ContextIdle);
    }

    /// <summary>
    /// Alt+↑／↓ を離したとき、溜めていたスクロール差分と sticky を確定する。
    /// </summary>
    internal void FlushPlaylistAltScrollChrome()
    {
        _playlistAltScrollFlushGeneration++;
        if (_playlistAltScrollPendingDelta != 0)
        {
            var pending = _playlistAltScrollPendingDelta;
            _playlistAltScrollPendingDelta = 0;
            ApplyWheelLikePlaylistScroll(pending);
        }

        var hadChrome = _playlistAltScrollChromeActive || _playlistGroupViewportDirty;
        _playlistAltScrollChromeActive = false;
        _playlistAltScrollRevealArmed = false;
        _playlistAltScrollHoldStartMs = 0;
        if (!hadChrome)
        {
            FlushDeferredGroupJacketDecodes();
            return;
        }

        // pin／Repin はしない。sticky／ジャケットはキー離しで合わせる。
        FlushDeferredGroupViewportIfNeeded();
        FlushDeferredGroupJacketDecodes();
    }

    /// <summary>
    /// マウスホイールと同じ経路。pin を外し、素の ScrollToVerticalOffset だけ行う。
    /// </summary>
    private void ApplyWheelLikePlaylistScroll(int delta)
    {
        if (delta == 0 || FindDataGridScrollViewer() is not { } scroll)
        {
            return;
        }

        var next = Math.Clamp(
            scroll.VerticalOffset + delta,
            0,
            Math.Max(0, scroll.ScrollableHeight));
        if (Math.Abs(scroll.VerticalOffset - next) < 0.01)
        {
            return;
        }

        // ホイールと同じ: pin を捨てて世代だけ進め、BringIntoView の引き戻しは browse で止める。
        NotePlaylistViewportUserChange(releasePin: true);
        scroll.ScrollToVerticalOffset(next);

        if (!_playlistAltScrollRevealArmed)
        {
            _playlistAltScrollRevealArmed = true;
            LibraryScrollReveal.RevealTemporarily(_grid);
        }
    }

    /// <summary>横に溢れているときだけ true（スクロールバー表示可否の判定）。</summary>
    public bool CanScrollPlaylistHorizontally()
    {
        var scroll = FindDataGridScrollViewer();
        return scroll is not null
            && LibraryPlayerMode.CanScrollPlaylistHorizontally(scroll.ScrollableWidth);
    }

    /// <summary>
    /// 選択は変えず横スクロールする。溢れていれば端でもバーを出し、処理済みとして true。
    /// </summary>
    public bool TryScrollPlaylistHorizontal(double delta)
    {
        if (delta == 0 || FindDataGridScrollViewer() is not { } scroll)
        {
            return false;
        }

        if (!LibraryPlayerMode.CanScrollPlaylistHorizontally(scroll.ScrollableWidth))
        {
            return false;
        }

        var next = Math.Clamp(scroll.HorizontalOffset + delta, 0, scroll.ScrollableWidth);
        if (Math.Abs(scroll.HorizontalOffset - next) >= 0.01)
        {
            // 横操作でも Alt の縦 pin を残すと、直後の縦 ScrollChanged で引き戻されうる。
            NotePlaylistViewportUserChange(releasePin: true);
            scroll.ScrollToHorizontalOffset(next);
        }

        LibraryScrollReveal.RevealTemporarily(_grid);
        return true;
    }

    private void Grid_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Shift)
        {
            var delta = LibraryPlayerMode.PlaylistHorizontalWheelDelta(
                e.Delta,
                DesignMetrics.LibraryPlaylistHorizontalWheelStep);
            if (TryScrollPlaylistHorizontal(delta))
            {
                e.Handled = true;
            }

            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.None)
        {
            // 既定の縦スクロールはそのまま通し、バーだけ一時表示する。
            // Alt+↑↓ の pin が残っていると ScrollChanged→Repin でホイール位置を戻すので外す。
            NotePlaylistViewportUserChange(releasePin: true);
            LibraryScrollReveal.RevealTemporarily(_grid);
        }
    }

    private double RowHeightHint()
    {
        var item = _grid.SelectedItem ?? (_grid.Items.Count > 0 ? _grid.Items[0] : null);
        if (item is not null
            && _grid.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement element
            && element.ActualHeight > 1)
        {
            return element.ActualHeight;
        }

        return 24;
    }

    private ScrollViewer? FindDataGridScrollViewer()
    {
        if (_playlistScrollViewer is not null)
        {
            return _playlistScrollViewer;
        }

        _playlistScrollViewer = FindDescendantScrollViewer(_grid);
        return _playlistScrollViewer;
    }

    private static ScrollViewer? FindDescendantScrollViewer(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer scroll)
            {
                return scroll;
            }

            var nested = FindDescendantScrollViewer(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    /// <summary>
    /// MainWindow のショートカットが Page を握らなかったときの受け皿。
    /// DataGrid 既定のページ送りはログも lite も無いので、ここで自前移動へ寄せる。
    /// </summary>
    private void Grid_PreviewKeyDownPageNav(object sender, KeyEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is not (Key.PageUp or Key.PageDown))
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        if (modifiers is not (ModifierKeys.None or ModifierKeys.Shift))
        {
            return;
        }

        ArmPlaylistPageNavLite();
        MoveSelectionPage(key == Key.PageUp ? -1 : 1, extend: modifiers == ModifierKeys.Shift);
        e.Handled = true;
    }

    private void EnsureListFocused(bool pinCurrent = true)
    {
        // フォーカス済みでも CurrentItem は選択行へ揃える。
        // IsKeyboardFocusWithin の早期 return だと、矢印キー移動後に CurrentItem が
        // 先頭のまま残り、行波形描画中のレイアウトでシアンが1行目へ寄る。
        if (pinCurrent)
        {
            PinSelectionCurrent();
        }

        // 本プレイリストは未選択のままフォーカス可。簡易表示だけは操作対象が必要なので先頭を選ぶ。
        if (_browsePreviewActive
            && _items.Count > 0
            && ResolvePlaylistCaretRow() is null
            && _grid.SelectedItem is null)
        {
            SelectFirstBrowsePreviewRow();
        }

        if (_grid.IsKeyboardFocusWithin)
        {
            return;
        }

        // 本プレイリストでは未選択でも先頭を選ばない（シアン＝IsSelected が1行目へ固定されるのを防ぐ）。

        if (_grid.SelectedItem is { } item)
        {
            if (_grid.ItemContainerGenerator.ContainerFromItem(item) is UIElement row
                && row.Focus())
            {
                return;
            }
        }

        if (_grid.SelectedIndex >= 0
            && _grid.ItemContainerGenerator.ContainerFromIndex(_grid.SelectedIndex) is UIElement realized
            && realized.Focus())
        {
            return;
        }

        Keyboard.Focus(_grid);
        _grid.Focus();
    }

    private void RememberPlaylistClickFocus()
    {
        _restoreListFocus = true;
        var gen = ++_restoreListFocusGeneration;
        Dispatcher.BeginInvoke(
            () =>
            {
                if (gen != _restoreListFocusGeneration)
                {
                    return;
                }

                RestorePlaylistFocusIfNeeded();
                _restoreListFocus = false;
            },
            DispatcherPriority.Loaded);
    }

    private void CancelPlaylistFocusRestore()
    {
        _restoreListFocus = false;
        _restoreListFocusGeneration++;
    }

    private void RestorePlaylistFocusIfNeeded()
    {
        if (_playlistDragBusy)
        {
            return;
        }

        if (_restoreListFocus || _grid.IsKeyboardFocusWithin)
        {
            EnsureListFocused();
        }
    }

    private void EnsureRowVisible(object item)
    {
        // ↓連打で積み上がった古い Loaded コールバックが、通り過ぎた行のグループ見出しを
        // 覗かせるために上方向へスクロールを巻き戻すのを防ぐ。
        var ensureGeneration = ++_playlistEnsureVisibleGeneration;
        var contentGeneration = _syncGeneration;
        if (item is LibraryFileRow fileRow)
        {
            item = AsBoundPlaylistRow(fileRow) ?? item;
            if (item is LibraryFileRow bound && !IsBoundPlaylistRow(bound))
            {
                return;
            }
        }

        // ItemsSource 再構築直後はコンテナ再利用で「もう見えている」と誤判定しやすい。
        var forceScroll = _playlistForceEnsureVisible;
        if (forceScroll)
        {
            _playlistForceEnsureVisible = false;
        }

        if (!forceScroll
            && _grid.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement element
            && _grid.ActualHeight > 0)
        {
            try
            {
                var bounds = element.TransformToAncestor(_grid)
                    .TransformBounds(new Rect(element.RenderSize));
                var top = RowsViewportTop();
                var bottom = RowsViewportBottom();
                if (bounds.Top >= top && bounds.Bottom <= bottom)
                {
                    // 既に見えているときは見出し補正しない。
                    // Alt+↑／↓ 直後にグループ名がわずかに欠けて見えるだけで上方向へ戻されるのを防ぐ。
                    return;
                }
            }
            catch (InvalidOperationException)
            {
            }
        }

        // 既定の ScrollIntoView は長いセルで横へ飛ぶ。縦だけ寄せ、横位置は戻す。
        var scroll = FindDataGridScrollViewer();
        var keepX = scroll?.HorizontalOffset ?? 0;
        _playlistScrollIntentDepth++;
        try
        {
            _grid.ScrollIntoView(item);
        }
        finally
        {
            _playlistScrollIntentDepth--;
        }

        if (scroll is not null)
        {
            RestorePlaylistHorizontalOffset(scroll, keepX);
        }

        // 仮想化で行が生成されると CurrentItem が先頭へ寄りやすい。直後に選び直す。
        PinSelectionCurrent();

        Dispatcher.BeginInvoke(
            () =>
            {
                if (ensureGeneration != _playlistEnsureVisibleGeneration
                    || contentGeneration != _syncGeneration)
                {
                    return;
                }

                // もう別行へ進んでいれば、古い行のための上方向スクロール調整はしない。
                if (!ReferenceEquals(item, _playlistCaretRow)
                    && !ReferenceEquals(item, _grid.SelectedItem))
                {
                    return;
                }

                if (FindDataGridScrollViewer() is { } later)
                {
                    RestorePlaylistHorizontalOffset(later, keepX);
                }

                // SelectedItem／CurrentItem だけ戻す。Clear して1行化する再選択はしない
                // （Shift+End／Page の範囲を潰さない）。
                if (item is LibraryFileRow row)
                {
                    ReassertPlaylistCaretOnly(row);
                }
                else
                {
                    PinSelectionCurrent();
                }

                // 押し続け中の見出し補正は端折る（毎打 Transform が重い）。
                // 下端の +1 補正（RevealRowBottom）は EndPad で足りる。毎行やるとセンターロック感と重さの元。
                if (!IsPlaylistNavigationKeyHeld())
                {
                    RevealGroupHeaderIfNearlyClipped(item);
                }
            },
            DispatcherPriority.Loaded);
    }

    private static void RestorePlaylistHorizontalOffset(ScrollViewer scroll, double offset)
    {
        if (Math.Abs(scroll.HorizontalOffset - offset) < 0.5)
        {
            return;
        }

        scroll.ScrollToHorizontalOffset(offset);
    }

    /// <summary>
    /// Alt+↑／↓ などで選択を変えずに寄せた縦位置。行差し替えで戻さない。
    /// </summary>
    private readonly struct PlaylistScrollSnapshot
    {
        public double Vertical { get; init; }
        public double Horizontal { get; init; }
        public int Generation { get; init; }
        public bool Valid { get; init; }
    }

    private void NotePlaylistViewportUserChange(bool releasePin = false)
    {
        _playlistViewportGeneration++;
        _playlistViewportBrowse = true;
        if (!releasePin)
        {
            return;
        }

        // ホイール等のユーザー縦スクロール。Alt pin を残すと Repin が位置を奪い返す。
        if (_playlistPinnedOffset is null)
        {
            _playlistRepinQueued = false;
            return;
        }

        _playlistPinnedOffset = null;
        _playlistRepinGeneration++;
        _playlistRepinQueued = false;
    }

    private void ClearPlaylistViewportBrowse()
    {
        // 既に閲覧モードでなければ触らない。
        // Page 連打のたびに lite／sticky／Reveal を壊して再構築していたのが重さの一因。
        if (!_playlistViewportBrowse)
        {
            return;
        }

        _playlistViewportBrowse = false;
        _playlistPinnedOffset = null;
        _playlistRepinGeneration++;
        _playlistRepinQueued = false;
        _playlistRepinReleasePinWhenIdle = false;
        _playlistAltScrollPendingDelta = 0;
        _playlistAltScrollApplyQueued = false;
        _playlistAltScrollChromeActive = false;
        _playlistAltScrollRevealArmed = false;
        _playlistNavRevealArmed = false;
        _playlistGroupViewportDirty = false;
        _playlistStickyFlushGeneration++;
        _playlistScrollBurstCount = 0;
        _playlistStickyFlushTimer?.Stop();
        _playlistJacketLiteChrome = false;
        _playlistAltScrollFlushGeneration++;
    }

    private void SchedulePlaylistViewportRepin(bool releasePinWhenIdle = false)
    {
        if (!_playlistViewportBrowse || _playlistPinnedOffset is null)
        {
            return;
        }

        if (releasePinWhenIdle)
        {
            _playlistRepinReleasePinWhenIdle = true;
        }

        // 連打中は pinned だけ更新し、並び済みの Render／Loaded／Idle に任せる。
        if (_playlistRepinQueued)
        {
            return;
        }

        _playlistRepinQueued = true;
        var gen = ++_playlistRepinGeneration;

        void Repin(bool last)
        {
            if (gen != _playlistRepinGeneration)
            {
                return;
            }

            if (last)
            {
                _playlistRepinQueued = false;
                if (_playlistRepinReleasePinWhenIdle)
                {
                    _playlistRepinReleasePinWhenIdle = false;
                    if (_playlistPinnedOffset is not null)
                    {
                        _playlistPinnedOffset = null;
                    }
                }
            }

            if (!_playlistViewportBrowse || _playlistPinnedOffset is not { } current)
            {
                return;
            }

            // スケジュール時点の値ではなく、その時点の pinned を使う（合流後の最新位置）。
            RepinPlaylistViewportIfNeeded(current, last);
        }

        // 仮想化の InitializeViewport が Render／Loaded のあいだに戻すので複数段で張り直す。
        Dispatcher.BeginInvoke(() => Repin(false), DispatcherPriority.Render);
        Dispatcher.BeginInvoke(() => Repin(false), DispatcherPriority.Loaded);
        Dispatcher.BeginInvoke(() => Repin(true), DispatcherPriority.ContextIdle);
    }

    private void RepinPlaylistViewportIfNeeded(double pinned, bool last = false)
    {
        if (FindDataGridScrollViewer() is not { } scroll)
        {
            return;
        }

        var before = scroll.VerticalOffset;
        var next = Math.Clamp(pinned, 0, Math.Max(0, scroll.ScrollableHeight));
        if (Math.Abs(before - next) < 0.01)
        {
            return;
        }

        SetPlaylistVerticalOffset(scroll, next);
    }

    private void SetPlaylistVerticalOffset(ScrollViewer scroll, double offset)
    {
        _playlistScrollIntentDepth++;
        try
        {
            scroll.ScrollToVerticalOffset(offset);
        }
        finally
        {
            _playlistScrollIntentDepth--;
        }
    }

    private PlaylistScrollSnapshot CapturePlaylistScroll()
    {
        if (FindDataGridScrollViewer() is not { } scroll)
        {
            return default;
        }

        return new PlaylistScrollSnapshot
        {
            Vertical = scroll.VerticalOffset,
            Horizontal = scroll.HorizontalOffset,
            Generation = _playlistViewportGeneration,
            Valid = true,
        };
    }

    private void RestorePlaylistScroll(PlaylistScrollSnapshot snapshot)
    {
        // キャプチャ後にユーザーが動かしていれば、古い位置へ戻さない。
        if (!snapshot.Valid
            || snapshot.Generation != _playlistViewportGeneration
            || FindDataGridScrollViewer() is not { } scroll)
        {
            return;
        }

        var nextY = Math.Clamp(
            snapshot.Vertical,
            0,
            Math.Max(0, scroll.ScrollableHeight));
        if (Math.Abs(scroll.VerticalOffset - nextY) >= 0.01)
        {
            SetPlaylistVerticalOffset(scroll, nextY);
        }

        var nextX = Math.Clamp(
            snapshot.Horizontal,
            0,
            Math.Max(0, scroll.ScrollableWidth));
        RestorePlaylistHorizontalOffset(scroll, nextX);
    }

    /// <summary>
    /// 行差し替えのあと選択へ ScrollIntoView し直さない。
    /// Loaded 遅延の Ensure も無効化するが、その後の Alt スクロールは世代で守る。
    /// </summary>
    private void RestorePlaylistScrollAfterContentUpdate(PlaylistScrollSnapshot snapshot)
    {
        if (!snapshot.Valid)
        {
            return;
        }

        _playlistEnsureVisibleGeneration++;
        _playlistForceEnsureVisible = false;
        RestorePlaylistScroll(snapshot);
        var ensureGen = _playlistEnsureVisibleGeneration;
        var viewportGen = snapshot.Generation;
        Dispatcher.BeginInvoke(
            () =>
            {
                if (ensureGen != _playlistEnsureVisibleGeneration
                    || viewportGen != _playlistViewportGeneration)
                {
                    return;
                }

                RestorePlaylistScroll(snapshot);
            },
            DispatcherPriority.Loaded);
    }

    /// <summary>
    /// グループ先頭行を <see cref="DataGrid.ScrollIntoView"/> したとき、
    /// <see cref="ScrollUnit.Item"/> だと VerticalOffset=1 になり、グループ名だけが
    /// 列見出し（ZIndex 付き）の裏へ隠れる。深い位置の選択では動かさない。
    /// </summary>
    private void RevealGroupHeaderIfNearlyClipped(object item)
    {
        // 選択を変えず表示だけ動かしているときは、見出しのために戻さない。
        if (_playlistViewportBrowse
            || _group == LibraryFileGroup.None
            || FindDataGridScrollViewer() is not { } scroll
            || _grid.ItemContainerGenerator.ContainerFromItem(item) is not DependencyObject row)
        {
            return;
        }

        var groupItem = FindAncestor<GroupItem>(row);
        if (groupItem is null || FindDescendant<LibraryGroupHeader>(groupItem) is not { } header)
        {
            return;
        }

        try
        {
            var viewportTop = RowsViewportTop();
            var headerTop = header.TransformToAncestor(_grid).Transform(new Point(0, 0)).Y;
            var clipped = viewportTop - headerTop;
            if (clipped <= 0.5)
            {
                return;
            }

            // グループ名の高さ＋余白ぶんだけ隠れているときだけ戻す（途中スクロールは触らない）。
            var slack = Math.Max(header.ActualHeight, 1) + header.Margin.Top + header.Margin.Bottom + 2;
            if (clipped > slack)
            {
                return;
            }

            // CanContentScroll（ScrollUnit.Item）のオフセットは項目単位。ピクセル減算はしない。
            var next = scroll.CanContentScroll
                ? Math.Max(0, scroll.VerticalOffset - 1)
                : Math.Max(0, scroll.VerticalOffset - clipped);
            if (Math.Abs(scroll.VerticalOffset - next) > 0.01)
            {
                SetPlaylistVerticalOffset(scroll, next);
            }
        }
        catch (InvalidOperationException)
        {
        }
    }

    public void SelectAllRows()
    {
        var files = SnapshotPlaylistFiles();
        if (files.Count == 0)
        {
            return;
        }

        // 簡易表示の「..」は親へ戻る行なので、一括選択の対象にしない。
        LibraryFileRow? firstSelectable = null;
        foreach (var row in files)
        {
            if (row.IsBrowseParent)
            {
                continue;
            }

            firstSelectable = row;
            break;
        }

        if (firstSelectable is null)
        {
            return;
        }

        // 末尾へキャレットを送ると FocusList の EnsureRowVisible でリストが飛び込む。
        // 全選択では今見えている行のキャレットを維持する。
        var caret = ResolvePlaylistCaretRow();
        if (caret is null || caret.IsBrowseParent || !files.Contains(caret))
        {
            caret = firstSelectable;
        }

        _syncing = true;
        SuspendPlaylistSelectionNotify();
        try
        {
            ClearPlaylistRowSelectionFlags();
            foreach (var row in files)
            {
                if (row.IsBrowseParent)
                {
                    continue;
                }

                SetPlaylistRowSelected(row, true);
            }

            // チェックモード中は操作対象がチェック側なので帯に合わせる。
            if (_checkSelectMode)
            {
                ApplyPlaylistChecksFromSelection();
            }

            _playlistRangeCaretIndex = -1;
            SyncPlaylistCaretToGrid(caret);
            SetPlaylistAnchorToRow(firstSelectable);
            PinSelectionCurrent();
            // キャレットが末尾へ動かないと SelectedItem が変わらず SelectionChanged が来ない。
            // 帯だけ全選択したことをヘッダ和集合へ通知する。
            NotePlaylistSelectionChanged();
        }
        finally
        {
            _syncing = false;
            ResumePlaylistSelectionNotify();
        }

        FocusList();
    }

    /// <summary>
    /// 選択を反転。チェックモード中はチェック、オフ時はシアン帯。
    /// プレイリスト全体を対象にする（ヘッダ和集合で絞ったあと、反転→クリアで残りを残す用途）。
    /// </summary>
    public void InvertPlaylistSelection()
    {
        var files = SnapshotPlaylistFiles();
        if (files.Count == 0)
        {
            return;
        }

        if (_checkSelectMode)
        {
            // チェックが空のとき帯だけ絞られていると、空→全チェックの反転で全件クリア事故になる。
            var anyChecked = false;
            foreach (var row in files)
            {
                if (!row.IsChecked)
                {
                    continue;
                }

                anyChecked = true;
                break;
            }

            if (!anyChecked)
            {
                ApplyPlaylistChecksFromSelection();
            }

            foreach (var row in files)
            {
                row.IsChecked = !row.IsChecked;
            }

            NotePlaylistSelectionChanged();
            FocusList();
            return;
        }

        var caret = ResolvePlaylistCaretRow();
        var caretIndex = caret is null ? -1 : files.IndexOf(caret);
        LibraryFileRow? lastSelected = null;
        LibraryFileRow? firstSelected = null;
        _syncing = true;
        SuspendPlaylistSelectionNotify();
        try
        {
            if (_browsePreviewActive)
            {
                foreach (var row in files)
                {
                    // 「..」は全選択と同じく対象外。反転後に残さない。
                    if (row.IsBrowseParent)
                    {
                        SetPlaylistRowSelected(row, false);
                        continue;
                    }

                    var next = !row.IsPlaylistSelected;
                    SetPlaylistRowSelected(row, next);
                    if (!next)
                    {
                        continue;
                    }

                    lastSelected = row;
                    firstSelected ??= row;
                }
            }
            else
            {
                // 帯フラグが古い行に残っていても、束縛行のセッション集合で反転する。
                var selected = new HashSet<DocumentSession>();
                foreach (var session in PlaylistBandSessions())
                {
                    selected.Add(session);
                }

                foreach (var row in files)
                {
                    if (row.Tag is not DocumentSession session)
                    {
                        continue;
                    }

                    var next = !selected.Contains(session);
                    SetPlaylistRowSelected(row, next);
                    if (!next)
                    {
                        continue;
                    }

                    lastSelected = row;
                    firstSelected ??= row;
                }
            }

            _playlistRangeCaretIndex = -1;
            // 反転でキャレット行が非選択になっても末尾へ飛ばない。近い選択行を残す。
            var nextCaret = ResolveCaretAfterPlaylistInvert(files, caretIndex, firstSelected, lastSelected);
            if (nextCaret is not null)
            {
                SyncPlaylistCaretToGrid(nextCaret);
            }

            if (firstSelected is not null)
            {
                SetPlaylistAnchorToRow(firstSelected);
            }

            PinSelectionCurrent();
        }
        finally
        {
            _syncing = false;
            ResumePlaylistSelectionNotify();
        }

        FocusList();
    }

    /// <summary>
    /// 反転後のキャレット。元位置がまだ選ばれていればそれ、なければ近い選択行（末尾固定にしない）。
    /// </summary>
    private static LibraryFileRow? ResolveCaretAfterPlaylistInvert(
        IReadOnlyList<LibraryFileRow> files,
        int caretIndex,
        LibraryFileRow? firstSelected,
        LibraryFileRow? lastSelected)
    {
        if (caretIndex >= 0
            && caretIndex < files.Count
            && files[caretIndex].IsPlaylistSelected)
        {
            return files[caretIndex];
        }

        if (caretIndex >= 0 && files.Count > 0)
        {
            for (var distance = 1; distance < files.Count; distance++)
            {
                var left = caretIndex - distance;
                if (left >= 0 && files[left].IsPlaylistSelected)
                {
                    return files[left];
                }

                var right = caretIndex + distance;
                if (right < files.Count && files[right].IsPlaylistSelected)
                {
                    return files[right];
                }
            }
        }

        return firstSelected ?? lastSelected;
    }

    /// <summary>
    /// キャレット行と同じファイル名色の行だけを選ぶ。色が無い行では何もしない。
    /// </summary>
    public void SelectSameColorRows()
    {
        if (!CanSelectSameColorRows())
        {
            return;
        }

        var files = SnapshotPlaylistFiles();
        var caret = ResolvePlaylistCaretRow() ?? files[0];
        var colorIndex = caret.FileNameMarkerIndex;
        if (colorIndex < 0)
        {
            return;
        }

        LibraryFileRow? last = null;
        var firstIndex = -1;
        _syncing = true;
        SuspendPlaylistSelectionNotify();
        try
        {
            ClearPlaylistRowSelectionFlags();
            for (var i = 0; i < files.Count; i++)
            {
                var row = files[i];
                if (row.FileNameMarkerIndex != colorIndex)
                {
                    continue;
                }

                SetPlaylistRowSelected(row, true);
                last = row;
                if (firstIndex < 0)
                {
                    firstIndex = i;
                }
            }

            if (last is null || firstIndex < 0)
            {
                return;
            }

            _playlistRangeCaretIndex = -1;
            SyncPlaylistCaretToGrid(last);
            _anchorIndex = firstIndex;
            PinSelectionCurrent();
        }
        finally
        {
            _syncing = false;
            ResumePlaylistSelectionNotify();
        }

        FocusList();
    }

    /// <summary>プレイリストに行があり、かつ色マーカー付きの行があるときだけ同色選択できる。</summary>
    public bool CanSelectSameColorRows()
    {
        var files = SnapshotPlaylistFiles();
        if (files.Count == 0)
        {
            return false;
        }

        foreach (var row in files)
        {
            if (row.HasFileNameMarker)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// キャレット行と同じ拡張子の行だけを選ぶ（大文字小文字は区別しない）。
    /// </summary>
    public void SelectSameExtensionRows()
    {
        if (!CanSelectSameExtensionRows())
        {
            return;
        }

        var files = SnapshotPlaylistFiles();
        var caret = ResolvePlaylistCaretRow() ?? files[0];
        var extension = Path.GetExtension(caret.Name);

        LibraryFileRow? last = null;
        var firstIndex = -1;
        _syncing = true;
        SuspendPlaylistSelectionNotify();
        try
        {
            ClearPlaylistRowSelectionFlags();
            for (var i = 0; i < files.Count; i++)
            {
                var row = files[i];
                if (!string.Equals(Path.GetExtension(row.Name), extension, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                SetPlaylistRowSelected(row, true);
                last = row;
                if (firstIndex < 0)
                {
                    firstIndex = i;
                }
            }

            if (last is null || firstIndex < 0)
            {
                return;
            }

            _playlistRangeCaretIndex = -1;
            SyncPlaylistCaretToGrid(last);
            _anchorIndex = firstIndex;
            PinSelectionCurrent();
        }
        finally
        {
            _syncing = false;
            ResumePlaylistSelectionNotify();
        }

        FocusList();
    }

    /// <summary>プレイリストに行があるときだけ同拡張子選択できる。</summary>
    public bool CanSelectSameExtensionRows() => SnapshotPlaylistFiles().Count > 0;

    public void ApplyLocalizedText()
    {
        _groupLabel.Text = UiStrings.LibraryGroupLabel;
        foreach (var column in LibraryColumnFilter.All)
        {
            SetColumnHeader(column, ColumnHeader(column));
        }

        FillGroupOptions();
        _explorerLabel.Text = UiStrings.LibraryExplorerLabel;
        _favoritesLabel.Text = UiStrings.LibraryThisPcLabel;
        SyncThisPcPaneToggleButton();
        RefreshPlaylistPaneTitle();
        ApplyPlaylistBusyBadgeLabels();
        _structureLabel.Text = UiStrings.LibraryHeaderStructureLabel;
        _structureDetailLabel.Text = UiStrings.LibraryHeaderStructureDetailLabel;
        _structureLoadedPath = null;
        RefreshHeaderStructure();
        _shuffleLatch.LatchLabel = UiStrings.LabelLibraryShuffle;
        _shuffleLatch.FitToLabel();
        TransportToolTip.Attach(_shuffleLatch, UiStrings.TipOptionLibraryShuffle);
        _autoPlayLatch.LatchLabel = UiStrings.LabelLibraryAutoPlay;
        _autoPlayLatch.FitToLabel();
        TransportToolTip.Attach(_autoPlayLatch, UiStrings.TipOptionLibraryAutoPlay);
        _checkSelectLatch.LatchLabel = UiStrings.LabelLibraryCheckSelect;
        _checkSelectLatch.FitToLabel();
        TransportToolTip.Attach(_checkSelectLatch, UiStrings.TipOptionLibraryCheckSelect);
        _autoPlayNextLatch.LatchLabel = UiStrings.LabelLibraryAutoPlayNext;
        _autoPlayNextLatch.FitToLabel();
        TransportToolTip.Attach(_autoPlayNextLatch, UiStrings.TipOptionLibraryAutoPlayNext);
        _explorerSearchHint.Text = UiStrings.LibrarySearchHint;
        _playlistSearchHint.Text = UiStrings.LibrarySearchHint;
        RebuildExplorerContextMenu();
        RebuildThisPcContextMenu();
        RebuildListContextMenu();
        RebuildColumnHeaderContextMenu();
        RelabelExplorerRoots();
        FitColumns();
        SyncGroupChrome();
    }

    public void RefreshAppearance()
    {
        _fallbackWashTurns = null;
        LibraryJacketReflectionView.InvalidateOpacityMaskCache();
        ApplyGlowVeil();
        ApplyGridStyles();
        ApplyExplorerStyle();
        ApplyThisPcStyle();
        ApplyHeaderStructureTreeStyle();
        ApplyHeaderStructureXmlTreeStyle();
        ApplyPaneFocusLineBrush();
        if (_artworkBytes is null)
        {
            ShowJacketDisplay(null, realArt: false);
        }

        InvalidateGroupJackets();
        _shuffleLatch.RefreshAppearance();
        _autoPlayLatch.RefreshAppearance();
        _autoPlayNextLatch.RefreshAppearance();
        _checkSelectLatch.RefreshAppearance();
        _thisPcPaneToggleButton.RefreshAppearance();
        var color = Theme.Get("PlaylistBusyBadgeBackBrush");
        if (_playlistBusyEnumerateBack is not null)
        {
            _playlistBusyEnumerateBack.Color = color;
        }

        if (_playlistBusyWaveformBack is not null)
        {
            _playlistBusyWaveformBack.Color = color;
        }

        if (_playlistBusyLoudnessBack is not null)
        {
            _playlistBusyLoudnessBack.Color = color;
        }
    }

    internal void SetOptionLatchWashThrough(bool wash)
    {
        foreach (var latch in new[]
                 {
                     _shuffleLatch,
                     _autoPlayLatch,
                     _autoPlayNextLatch,
                     _checkSelectLatch,
                 })
        {
            latch.WashThrough = wash;
            latch.RefreshAppearance();
        }

        // このPC開閉は常に白文字の通常面（ウォッシュでグレー化しない）。
        _thisPcPaneToggleButton.WashThrough = false;
        _thisPcPaneToggleButton.UseBrightFore = true;
        _thisPcPaneToggleButton.RefreshAppearance();
    }

    internal static double GlowVeilOpacityFor(UiTheme theme) =>
        PlayerChrome.Get("PlayerGlowVeilBrush", theme).A / 255d;

    public void SetSessions(
        IReadOnlyList<DocumentSession> sessions,
        DocumentSession? active,
        IReadOnlyList<DocumentSession>? selected = null,
        bool rebuild = false)
    {
        // 本読み込み／クリアでツリーの軽量プレビューを捨てる。
        ExitBrowsePreviewMode();
        var preserve = selected ?? PlaylistBandSessions();
        var rows = new LibraryFileRow[sessions.Count];
        for (var i = 0; i < sessions.Count; i++)
        {
            rows[i] = CreateRowWithDefaults(sessions[i]);
        }

        BeginColumnOrderCommitGate();
        try
        {
            if (sessions.Count == 0)
            {
                PrepareEmptyPlaylistColumnFade();
            }

            var sameSessions = SameSessionSet(_rows, sessions);
            _rows = SortRows(rows);
            LibraryFileList.ApplyGroupKeys(_rows, _group);
            if (!sameSessions)
            {
                _shuffle.Clear();
            }
            BeginRowSync();
            try
            {
                if (!rebuild && TryPatchBoundRows(_rows))
                {
                    ApplyRowSelectionCore(active, preserve);
                }
                else
                {
                    BindRowsCore(active, preserve);
                }
            }
            finally
            {
                EndRowSync();
            }

            EnforceFadingColumnSnapshotIfEmpty();
            RefreshEffectiveColumns();
        }
        finally
        {
            EndColumnOrderCommitGate();
        }

        InvalidateGroupJackets();
        if (rebuild)
        {
            SyncPlaylistWaveformsFromDocuments(sessions);
        }

        _ = EnsureGroupArtworkAsync();
        if (!_columnChromeFadingOut)
        {
            RefreshPlaylistWaveformSize(reschedule: true);
            SchedulePlaylistLoudness();
        }
    }

    public void UpdateSessionRow(DocumentSession session, bool force = false)
    {
        // force は「内容が同じでもオブジェクトを新しくする」用途。部分 Replace は帯を壊しやすいので全件載せ替え。
        if (force)
        {
            RematerializeBoundPlaylistRows();
            return;
        }

        var next = CreateRowWithDefaults(session);
        for (var i = 0; i < _items.Count; i++)
        {
            if (!ReferenceEquals(_items[i].Tag, session))
            {
                continue;
            }

            next.GroupKey = LibraryFileList.GroupLabel(next, _group);
            if (LibraryFileList.SameContent(_items[i], next))
            {
                // 内容同じならビットマップキャッシュは捨てない（再デコード嵐の防止）。
                QueueGroupArtworkChanged();
                return;
            }

            var preserve = PlaylistBandSessions();
            var updated = new LibraryFileRow[_rows.Count];
            for (var r = 0; r < _rows.Count; r++)
            {
                updated[r] = ReferenceEquals(_rows[r].Tag, session) ? next : _rows[r];
            }

            _rows = updated;
            var keepFocus = _restoreListFocus || _grid.IsKeyboardFocusWithin;
            // 長い曲の Duration／波形差し替えでも Alt+↑／↓ の表示位置を戻さない。
            var scroll = CapturePlaylistScroll();
            BeginRowSync();
            try
            {
                ReplaceBoundPlaylistRowAt(i, next);
                // Replace はグループ内の末尾へ付け替える。表示を _items 順へ戻す。
                RefreshGroupedPlaylistView();
                ApplyRowSelectionCore(
                    session,
                    preserve.Length > 0 ? preserve : [session],
                    ensureVisible: false);
            }
            finally
            {
                EndRowSync();
            }

            StabilizePlaylistSelectionAfterRowRewrite();
            RestorePlaylistScrollAfterContentUpdate(scroll);

            if (keepFocus)
            {
                EnsureListFocused();
            }

            RefreshEffectiveColumns();
            InvalidateGroupJackets();
            return;
        }
    }

    /// <summary>
    /// 複数行の内容更新。部分 Replace は使わず、常に <see cref="RematerializeBoundPlaylistRows"/> する。
    /// （破壊編集を増やしても、ここか <c>RefreshViewsAfterHistoryPaste</c> 経由ならカーソルが壊れない。）
    /// </summary>
    /// <param name="force">
    /// true なら SameContent でも載せ替える。false でも内容が1件でも変われば全件載せ替え。
    /// </param>
    public void UpdateSessionRows(IReadOnlyList<DocumentSession> sessions, bool force = false)
    {
        if (sessions.Count == 0)
        {
            return;
        }

        if (sessions.Count == 1)
        {
            UpdateSessionRow(sessions[0], force);
            return;
        }

        if (!force)
        {
            var touch = new HashSet<DocumentSession>(sessions);
            var anyChange = false;
            for (var i = 0; i < _items.Count; i++)
            {
                if (_items[i].Tag is not DocumentSession session || !touch.Contains(session))
                {
                    continue;
                }

                var next = CreateRowWithDefaults(session);
                next.GroupKey = LibraryFileList.GroupLabel(next, _group);
                if (!LibraryFileList.SameContent(_items[i], next))
                {
                    anyChange = true;
                    break;
                }
            }

            if (!anyChange)
            {
                return;
            }
        }

        RematerializeBoundPlaylistRows();
    }

    /// <summary>
    /// 束縛行を全件作り直して ItemsSource を張り直す。
    /// 破壊編集・上書き保存・Undo 後の正規ルート。部分 Replace は使わない。
    /// </summary>
    internal void RematerializeBoundPlaylistRows()
    {
        if (_rows.Count == 0)
        {
            return;
        }

        CancelPlaylistLoudness(clearBusy: false);
        var preserve = PlaylistBandSessions();
        var active = SelectedSession;
        var keepFocus = _restoreListFocus || _grid.IsKeyboardFocusWithin;
        // 再帰読込のタグ一括載せ替えでも、Alt スクロール位置を選択行へ引き戻さない。
        var scroll = CapturePlaylistScroll();
        var nextRows = new LibraryFileRow[_rows.Count];
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            if (row.Tag is not DocumentSession session)
            {
                nextRows[i] = row;
                continue;
            }

            var next = CreateRowWithDefaults(session);
            next.GroupKey = LibraryFileList.GroupLabel(next, _group);
            nextRows[i] = next;
        }

        _rows = nextRows;
        _playlistFilesSnapshot = null;
        _playlistRangeCaretIndex = -1;
        ClearPlaylistRowSelectionFlags();
        _playlistCaretRow = null;
        BindRows(
            active ?? (preserve.Length > 0 ? preserve[0] : null),
            preserve.Length > 0 ? preserve : null,
            ensureVisible: false);
        StabilizePlaylistSelectionAfterRowRewrite();
        RestorePlaylistScrollAfterContentUpdate(scroll);
        if (keepFocus)
        {
            EnsureListFocused();
        }

        RefreshEffectiveColumns();
        InvalidateGroupJackets();
        SchedulePlaylistLoudness();
    }

    /// <summary>
    /// 束縛行を差し替えつつ、シアン帯／キャレットを新しい行オブジェクトへ付け替える。
    /// </summary>
    private void ReplaceBoundPlaylistRowAt(int index, LibraryFileRow next)
    {
        var old = _items[index];
        var selected = old.IsPlaylistSelected || _playlistSelectedRows.Contains(old);
        var caret = ReferenceEquals(_playlistCaretRow, old);
        if (selected)
        {
            _playlistSelectedRows.Remove(old);
            old.IsPlaylistSelected = false;
        }

        _items[index] = next;

        if (selected)
        {
            SetPlaylistRowSelected(next, true);
        }

        if (caret)
        {
            _playlistCaretRow = next;
        }
    }

    /// <summary>
    /// 行差し替え後、DataGrid が SelectedItem を帯外へ寄せてもシアンを潰さないよう
    /// <see cref="_deferActivate"/> を Idle まで延ばし、キャレットを再確定する。
    /// </summary>
    /// <param name="notifyActivate">
    /// true なら Idle 解除で <see cref="SessionActivated"/> を起こす（移動・内容更新）。
    /// false はラウドネス列だけの差し替え用（選択は変わっていない）。
    /// </param>
    private void StabilizePlaylistSelectionAfterRowRewrite(bool notifyActivate = true)
    {
        var moveGen = ++_playlistMoveDeferGeneration;
        _deferActivate = true;
        _playlistDeferNotifyActivate = notifyActivate;
        if (ResolvePlaylistCaretRow() is { } caret)
        {
            ReassertPlaylistCaretOnly(caret);
            SchedulePlaylistCaretReassert(caret);
        }

        ScheduleEndPlaylistMoveDefer(moveGen);
    }

    /// <summary>
    /// グループ化ビューをソース（並べ済み _items）の順で作り直す。
    /// Replace でグループ内順が末尾落ちしたあと、画面と行送りを一致させる。
    /// </summary>
    private void RefreshGroupedPlaylistView()
    {
        if (_group == LibraryFileGroup.None
            || _grid.ItemsSource is not ListCollectionView view
            || view.GroupDescriptions.Count == 0)
        {
            return;
        }

        var scroll = CapturePlaylistScroll();
        view.IsDataInGroupOrder = true;
        view.Refresh();
        RestorePlaylistScroll(scroll);
    }

    /// <summary>
    /// フォルダ読み込み用。1 件追加して現在の並べ替え位置へ挿入する。全件 SetSessions より軽い。
    /// </summary>
    public void AppendSession(DocumentSession session, bool select) =>
        AppendSessionCore(
            session,
            select,
            refreshColumns: true,
            manageActivateDefer: true,
            placeBySort: true);

    /// <summary>
    /// 複数曲を一度に挿入する。列があるときはその位置、無いときは末尾。列再計算は最後の1回だけ。
    /// </summary>
    public void AppendSessions(IReadOnlyList<DocumentSession> sessions, DocumentSession? select) =>
        AppendSessionsCore(sessions, select, placeBySort: true);

    /// <summary>
    /// 大量追加用。ソート位置を探さず末尾へ足す。並びは <see cref="LockPlaylistOrder"/> で確定する。
    /// </summary>
    public void AppendSessionsRaw(IReadOnlyList<DocumentSession> sessions, DocumentSession? select) =>
        AppendSessionsCore(sessions, select, placeBySort: false);

    private void AppendSessionsCore(
        IReadOnlyList<DocumentSession> sessions,
        DocumentSession? select,
        bool placeBySort)
    {
        if (sessions.Count == 0)
        {
            return;
        }

        // プレビュー行の上へ本読み込みを足さない（呼び出し側で SetSessions 復元が原則）。
        if (_browsePreviewActive)
        {
            ExitBrowsePreviewMode();
            _rows = [];
            BeginRowSync();
            try
            {
                BindRowsCore(null, null, ensureVisible: false);
            }
            finally
            {
                EndRowSync();
            }
        }

        // 非選択が1件でもあれば、バッチ全体で一度だけ activate を抑止する。
        // 件ごとに抑止すると Idle 復元がネストし、_deferActivate が true のまま残る。
        var deferActivate = false;
        for (var i = 0; i < sessions.Count; i++)
        {
            if (select is null || !ReferenceEquals(select, sessions[i]))
            {
                deferActivate = true;
                break;
            }
        }

        // 再帰読込のフラッシュ追加中も、ユーザーが寄せたビューポートを守る。
        var scroll = CapturePlaylistScroll();
        if (deferActivate)
        {
            BeginAppendActivateDefer();
        }

        try
        {
            for (var i = 0; i < sessions.Count; i++)
            {
                var session = sessions[i];
                var pick = select is not null && ReferenceEquals(select, session);
                AppendSessionCore(
                    session,
                    pick,
                    refreshColumns: i + 1 == sessions.Count,
                    manageActivateDefer: false,
                    placeBySort: placeBySort);
            }
        }
        finally
        {
            if (deferActivate)
            {
                EndAppendActivateDefer();
            }

            RestorePlaylistScrollAfterContentUpdate(scroll);
        }
    }

    /// <summary>表示上の先頭曲（現行ソート／グループ／検索フィルタ後）。</summary>
    public DocumentSession? FirstPlaylistSession
    {
        get
        {
            foreach (var row in PlaylistRows())
            {
                if (row.Tag is DocumentSession session)
                {
                    return session;
                }
            }

            return null;
        }
    }

    /// <summary>表示順のセッション一覧。</summary>
    public DocumentSession[] PlaylistSessionsInDisplayOrder()
    {
        var source = PlaylistRows();
        var list = new DocumentSession[source.Count];
        var n = 0;
        for (var i = 0; i < source.Count; i++)
        {
            if (source[i].Tag is DocumentSession session)
            {
                list[n++] = session;
            }
        }

        if (n == list.Length)
        {
            return list;
        }

        Array.Resize(ref list, n);
        return list;
    }

    /// <summary>
    /// タグが揃ったあと、現行ソート／グループで並びを確定する。表示冒頭を返す。
    /// </summary>
    public DocumentSession? LockPlaylistOrder(
        DocumentSession? active = null,
        IReadOnlyList<DocumentSession>? selected = null)
    {
        if (_rows.Count == 0)
        {
            return null;
        }

        var keepActive = active;
        var keepSelected = selected;
        // 再帰読込の並び確定でも、Alt+↑／↓ で寄せた位置を選択行へ引き戻さない。
        var scroll = CapturePlaylistScroll();
        BeginColumnOrderCommitGate();
        try
        {
            _rows = SortRows(_rows);
            LibraryFileList.ApplyGroupKeys(_rows, _group);
            BeginRowSync();
            try
            {
                BindRowsCore(keepActive, keepSelected, ensureVisible: false);
            }
            finally
            {
                EndRowSync();
            }

            RefreshEffectiveColumns();
        }
        finally
        {
            EndColumnOrderCommitGate();
        }

        RestorePlaylistScrollAfterContentUpdate(scroll);
        return FirstPlaylistSession;
    }

    /// <summary>
    /// 現行の列ソート位置へ1件入れる。ソート見出しが無いときは末尾。入れた行の番号を返す。
    /// </summary>
    public int InsertSessionByCurrentSort(DocumentSession session, bool select) =>
        AppendSessionCore(
            session,
            select,
            refreshColumns: false,
            manageActivateDefer: true,
            placeBySort: true);

    /// <summary>表示から外す。内部の曲リストは触らない。</summary>
    public void RemovePlaylistSession(DocumentSession session)
    {
        var rowIndex = -1;
        for (var i = 0; i < _rows.Count; i++)
        {
            if (ReferenceEquals(_rows[i].Tag, session))
            {
                rowIndex = i;
                break;
            }
        }

        if (rowIndex < 0)
        {
            return;
        }

        var nextRows = new LibraryFileRow[_rows.Count - 1];
        for (var i = 0; i < rowIndex; i++)
        {
            nextRows[i] = _rows[i];
        }

        for (var i = rowIndex + 1; i < _rows.Count; i++)
        {
            nextRows[i - 1] = _rows[i];
        }

        BeginRowSync();
        try
        {
            _rows = nextRows;
            for (var i = _items.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_items[i].Tag, session))
                {
                    _items.RemoveAt(i);
                }
            }
        }
        finally
        {
            EndRowSync();
        }
    }

    /// <summary>
    /// すでに載っている曲を、現行ソートの位置へ入れ直す。見出しが無いときは末尾。
    /// 返る番号は、曲を全部外したあとに入れた順の行番号。
    /// </summary>
    public int[] RepositionByCurrentSort(IReadOnlyList<DocumentSession> sessions)
    {
        if (sessions.Count == 0)
        {
            return [];
        }

        var selected = PlaylistBandSessions();
        var active = SelectedSession;
        foreach (var session in sessions)
        {
            RemovePlaylistSession(session);
        }

        var indices = new int[sessions.Count];
        BeginAppendActivateDefer();
        try
        {
            for (var i = 0; i < sessions.Count; i++)
            {
                indices[i] = AppendSessionCore(
                    sessions[i],
                    select: false,
                    refreshColumns: false,
                    manageActivateDefer: false,
                    placeBySort: true);
            }
        }
        finally
        {
            EndAppendActivateDefer();
        }

        if (selected.Length > 0)
        {
            var keep = active is not null && selected.Contains(active) ? active : selected[0];
            ApplyRowSelectionCore(keep, selected);
        }

        return indices;
    }

    private int AppendSessionCore(
        DocumentSession session,
        bool select,
        bool refreshColumns,
        bool manageActivateDefer,
        bool placeBySort)
    {
        var row = CreateRowWithDefaults(session);
        row.GroupKey = LibraryFileList.GroupLabel(row, _group);

        // 非選択追加では DataGrid の自動選択→SessionActivated を Loaded まで抑止する。
        // 連続追加は呼び出し側で一度だけ抑止する（manageActivateDefer=false）。
        var deferActivate = manageActivateDefer && !select;
        if (deferActivate)
        {
            BeginAppendActivateDefer();
        }

        try
        {
            if (_grid.ItemsSource is null || _rows.Count == 0)
            {
                BeginColumnOrderCommitGate();
                try
                {
                    _rows = [row];
                    BeginRowSync();
                    try
                    {
                        BindRowsCore(select ? session : null, select ? [session] : null);
                    }
                    finally
                    {
                        EndRowSync();
                    }

                    if (refreshColumns)
                    {
                        RefreshEffectiveColumns();
                    }
                }
                finally
                {
                    EndColumnOrderCommitGate();
                }

                return 0;
            }

            var insertAt = _items.Count;
            var rowIndex = _rows.Count;
            if (placeBySort && (_sortColumn is not null || _group != LibraryFileGroup.None))
            {
                var sortColumn = _sortColumn ?? LibraryFileColumn.Name;
                var sortDirection = _sortColumn is null
                    ? LibrarySortDirection.Ascending
                    : _sortDirection;
                insertAt = 0;
                while (insertAt < _items.Count
                    && LibraryFileList.Compare(
                        _items[insertAt],
                        row,
                        sortColumn,
                        sortDirection,
                        _group) <= 0)
                {
                    insertAt++;
                }

                rowIndex = 0;
                while (rowIndex < _rows.Count
                    && LibraryFileList.Compare(
                        _rows[rowIndex],
                        row,
                        sortColumn,
                        sortDirection,
                        _group) <= 0)
                {
                    rowIndex++;
                }
            }

            BeginColumnOrderCommitGate();
            try
            {
                BeginRowSync();
                try
                {
                    var nextRows = new LibraryFileRow[_rows.Count + 1];
                    for (var i = 0; i < rowIndex; i++)
                    {
                        nextRows[i] = _rows[i];
                    }

                    nextRows[rowIndex] = row;
                    for (var i = rowIndex; i < _rows.Count; i++)
                    {
                        nextRows[i + 1] = _rows[i];
                    }

                    _rows = nextRows;
                    if (PlaylistRowMatches(row))
                    {
                        _items.Insert(insertAt, row);
                        if (select)
                        {
                            ApplyRowSelectionCore(session, [session]);
                        }
                    }
                }
                finally
                {
                    EndRowSync();
                }

                if (refreshColumns)
                {
                    RefreshEffectiveColumns();
                }
            }
            finally
            {
                EndColumnOrderCommitGate();
            }

            return rowIndex;
        }
        finally
        {
            if (deferActivate)
            {
                // EndRowSync の _syncing 解除（Loaded）より後で戻し、自動選択の窓を閉じる。
                EndAppendActivateDefer();
            }
        }
    }

    private void BeginAppendActivateDefer()
    {
        if (_appendActivateDeferDepth++ == 0)
        {
            _appendActivateDeferRestore = _deferActivate;
            _deferActivate = true;
        }
    }

    private void EndAppendActivateDefer()
    {
        // syncGeneration では破棄しない。連続追加の途中で世代が進んでも深さを落とす。
        Dispatcher.BeginInvoke(
            () =>
            {
                if (_appendActivateDeferDepth <= 0)
                {
                    return;
                }

                if (--_appendActivateDeferDepth > 0)
                {
                    return;
                }

                _appendActivateDeferDepth = 0;
                var restore = _appendActivateDeferRestore;
                _appendActivateDeferRestore = false;
                // 追加前から defer だったときも、そのあいだに Complete が先に走って
                // false になっているなら復活させない。旧実装の `_deferActivate = restore`
                // は解除コールバック消失後に true を戻し、起動直後のラウドネス差し替え＋
                // Append 競合で選択／クリックを固めていた。
                _deferActivate = restore && _deferActivate;
            },
            DispatcherPriority.ContextIdle);
    }

    /// <summary>テスト用。非選択追加のあとクリック不能になる _deferActivate 残留を検知する。</summary>
    internal bool IsActivateDeferred => _deferActivate;

    /// <summary>テスト用。DataGrid の素クリック相当で SelectedItem を変える。</summary>
    internal void SimulatePlaylistGridSelectForTests(DocumentSession session)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            if (_items[i].Tag is DocumentSession tagged && ReferenceEquals(tagged, session))
            {
                _grid.SelectedItem = _items[i];
                return;
            }
        }
    }

    public void FinishIncrementalSessionLoad()
    {
        RefreshEffectiveColumns();
        InvalidateGroupJackets();
        _ = EnsureGroupArtworkAsync();
        RefreshPlaylistWaveformSize(reschedule: true);
        SchedulePlaylistLoudness();
    }


    private void BindRows(
        DocumentSession? active,
        IReadOnlyList<DocumentSession>? selected,
        bool ensureVisible = true)
    {
        BeginRowSync();
        try
        {
            BindRowsCore(active, selected, ensureVisible);
        }
        finally
        {
            EndRowSync();
        }

        RequestFitColumns();
    }

    private void BindRowsCore(
        DocumentSession? active,
        IReadOnlyList<DocumentSession>? selected,
        bool ensureVisible = true)
    {
        // ItemsSource を外すとキーボードフォーカスがグリッドから落ちる。先に覚えて復元する。
        var keepFocus = _restoreListFocus || _grid.IsKeyboardFocusWithin;
        DetachBoundRows();
        _items.Clear();
        foreach (var row in _rows)
        {
            if (PlaylistRowMatches(row))
            {
                _items.Add(row);
            }
        }

        var view = new ListCollectionView(_items);
        if (!_browsePreviewActive && _group != LibraryFileGroup.None)
        {
            // SortRows 済みの _items をグループ初出順のまま使う（見出し＝名前順）。
            view.IsDataInGroupOrder = true;
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(LibraryFileRow.GroupKey)));
        }

        // 新規 ListCollectionView は CurrentItem が先頭を指す。選択適用前に外して、
        // WPF が先頭行へ IsSelected を寄せる足がかりを与えない。
        view.MoveCurrentToPosition(-1);
        _grid.ItemsSource = view;
        _playlistFilesSnapshot = null;
        _playlistForceEnsureVisible = ensureVisible;
        ApplyRowSelectionCore(active, selected, ensureVisible);
        if (_grid.SelectedItem is null && _items.Count > 0 && _playlistSearchGroups.Count > 0)
        {
            if (_items[0].Tag is DocumentSession first)
            {
                ApplyRowSelectionCore(first, [first], ensureVisible);
            }
        }

        if (keepFocus)
        {
            EnsureListFocused();
        }

        RefreshSortChrome();
        EnsurePlaylistEndPad();
    }

    /// <summary>
    /// DataGrid のグループ化 CollectionView を切る。ItemsSource を差し替えるだけでは
    /// グループと行コンテナが残り、フォルダを渡り歩くほど操作が重くなる。
    /// </summary>
    private void DetachBoundRows()
    {
        _playlistEndPadApplied = false;
        if (_grid.ItemsSource is ListCollectionView view)
        {
            _grid.ItemsSource = null;
            view.GroupDescriptions.Clear();
            view.DetachFromSourceCollection();
            return;
        }

        _grid.ItemsSource = null;
    }

    private void BeginRowSync()
    {
        _syncing = true;
        _syncGeneration++;
        _playlistScrollViewer = null;
    }

    private void EndRowSync()
    {
        var gen = _syncGeneration;
        Dispatcher.BeginInvoke(
            () =>
            {
                if (gen == _syncGeneration)
                {
                    _syncing = false;
                }
            },
            DispatcherPriority.Loaded);
    }

    private IReadOnlyList<LibraryFileRow> BoundRows =>
        _grid.ItemsSource is null ? _rows : _items;

    private void ApplyRowSelectionCore(
        DocumentSession? active,
        IReadOnlyList<DocumentSession>? selected,
        bool ensureVisible = true)
    {
        var held = _syncing;
        _syncing = true;
        SuspendPlaylistSelectionNotify();
        try
        {
            ApplyRowSelectionCoreCore(active, selected, ensureVisible);
            // SetSessions／クリア経路はここだけで選択が変わる。通知しないと和集合などが残る。
            NotePlaylistSelectionChanged();
        }
        finally
        {
            _syncing = held;
            ResumePlaylistSelectionNotify();
        }
    }

    private void ApplyRowSelectionCoreCore(
        DocumentSession? active,
        IReadOnlyList<DocumentSession>? selected,
        bool ensureVisible = true)
    {
        var keep = selected is { Count: > 0 }
            ? selected
            : active is null ? [] : (IReadOnlyList<DocumentSession>)[active];
        LibraryFileRow? current = null;
        ClearPlaylistRowSelectionFlags();
        foreach (var row in BoundRows)
        {
            if (row.Tag is not DocumentSession session)
            {
                continue;
            }

            var isKept = false;
            foreach (var item in keep)
            {
                if (ReferenceEquals(item, session))
                {
                    isKept = true;
                    break;
                }
            }

            if (!isKept)
            {
                continue;
            }

            SetPlaylistRowSelected(row, true);
            if (active is not null && ReferenceEquals(session, active))
            {
                current = row;
            }

            current ??= row;
        }

        if (current is null && active is not null)
        {
            foreach (var row in BoundRows)
            {
                if (ReferenceEquals(row.Tag, active))
                {
                    SetPlaylistRowSelected(row, true);
                    current = row;
                    break;
                }
            }
        }

        _playlistRangeCaretIndex = -1;
        if (current is not null)
        {
            // MoveSelection と同じく、ScrollIntoView 中は SelectionChanged にシアンを奪わせない。
            var heldDefer = _deferActivate;
            _deferActivate = true;
            try
            {
                SyncPlaylistCaretToGrid(current);
                // 複数帯を保つときは Shift 範囲の起点をキャレットへ寄せない
                // （プレビュー読込や Quiet 同期のあと、追加の Shift 選択が帯ごと消えるのを防ぐ）。
                if (keep.Count <= 1)
                {
                    SetPlaylistAnchorToRow(current);
                }
                else
                {
                    PreservePlaylistAnchorAfterMultiKeep(keep, current);
                }

                PinSelectionCurrent();
                // 内容だけの差し替えではスクロールしない（Alt+↑／↓ の表示位置を守る）。
                if (ensureVisible)
                {
                    EnsureRowVisible(current);
                }

                // 単一選択のクリア後再構築では帯も戻す。複数選択はキャレットだけ。
                if (_playlistSelectedRows.Count <= 1)
                {
                    ReassertPlaylistMoveSelection(current, extend: false);
                }
                else
                {
                    ReassertPlaylistCaretOnly(current);
                }
            }
            finally
            {
                _deferActivate = heldDefer;
            }

            SchedulePlaylistCaretReassert(current);
        }
        else
        {
            SyncPlaylistCaretToGrid(null);
            _anchorIndex = -1;
            PinSelectionCurrent();
        }
    }

    /// <summary>
    /// ItemsSource 張り直し直後の Loaded／レイアウトで SelectedItem が落ちても、
    /// 次のアイドルでキャレットを戻す（範囲選択は潰さない）。
    /// FocusList の EnsureRowVisible が進める ensure 世代では打ち消さない
    /// （既表示行の early-return だと再 assert が無く、カーソルが消えたままになる）。
    /// </summary>
    private void SchedulePlaylistCaretReassert(LibraryFileRow row)
    {
        var gen = _syncGeneration;
        Dispatcher.BeginInvoke(
            () =>
            {
                if (gen != _syncGeneration)
                {
                    return;
                }

                var bound = AsBoundPlaylistRow(row);
                if (bound is null)
                {
                    return;
                }

                // 既に別行へキャレットが移っていれば触らない。
                if (_playlistCaretRow is not null
                    && IsBoundPlaylistRow(_playlistCaretRow)
                    && !ReferenceEquals(_playlistCaretRow, bound)
                    && !ReferenceEquals(_playlistCaretRow.Tag, bound.Tag))
                {
                    return;
                }

                ReassertPlaylistCaretOnly(bound);
                // ヘッダ構造など他ペイン操作で選択だけ同期したときはフォーカスを奪わない。
                if (!_grid.IsKeyboardFocusWithin
                    && !IsHeaderStructureFocused
                    && !IsExplorerFocused
                    && !IsFavoritesFocused)
                {
                    EnsureListFocused();
                }
            },
            DispatcherPriority.ContextIdle);
    }

    /// <summary>
    /// Shift 範囲のアンカーをプレイリスト表示順のファイル番号へ載せる。
    /// DataGrid.SelectedIndex はグループ化や Replace 後に表示順とずれることがある。
    /// </summary>
    private void SetPlaylistAnchorToRow(LibraryFileRow? row)
    {
        _anchorIndex = PlaylistFileIndexOfRow(row);
    }

    /// <summary>
    /// Shift+↑↓／Shift+クリックの範囲起点。連続帯がありキャレットが端なら反対端を使う。
    /// Quiet 同期などでアンカーがキャレットへ寄っていても、追加選択で帯を消さない。
    /// </summary>
    private int ResolvePlaylistExtendAnchor(IReadOnlyList<LibraryFileRow> files, int targetIndex)
    {
        var caret = PlaylistFileIndexOfSelected(files);
        if (TryGetContiguousPlaylistSelectionSpan(files, out var lo, out var hi)
            && caret >= 0
            && (caret == lo || caret == hi))
        {
            var far = caret == lo ? hi : lo;
            // 既存アンカーが反対端ならそのまま。キャレットへ寄っていたら反対端へ戻す。
            if (_anchorIndex == far)
            {
                return far;
            }

            if (_anchorIndex == caret || _anchorIndex < 0 || _anchorIndex >= files.Count)
            {
                return far;
            }

            // 帯の内側など意図した起点が残っていれば尊重する。
            if (_anchorIndex >= lo && _anchorIndex <= hi)
            {
                return _anchorIndex;
            }

            return far;
        }

        if (_anchorIndex >= 0 && _anchorIndex < files.Count)
        {
            return _anchorIndex;
        }

        return caret >= 0 ? caret : targetIndex;
    }

    /// <summary>選択行がファイル表示順で途切れない帯ならその両端を返す。</summary>
    private bool TryGetContiguousPlaylistSelectionSpan(
        IReadOnlyList<LibraryFileRow> files,
        out int lo,
        out int hi)
    {
        lo = -1;
        hi = -1;
        if (_playlistSelectedRows.Count == 0 || files.Count == 0)
        {
            return false;
        }

        for (var i = 0; i < files.Count; i++)
        {
            if (!_playlistSelectedRows.Contains(files[i]))
            {
                continue;
            }

            if (lo < 0)
            {
                lo = i;
            }

            hi = i;
        }

        return lo >= 0 && _playlistSelectedRows.Count == hi - lo + 1;
    }

    /// <summary>
    /// 複数帯を保ったまま行を載せ替えたとき、有効な Shift 起点だけ残す。
    /// キャレットへ寄っていたら連続帯の反対端へ戻す。
    /// </summary>
    private void PreservePlaylistAnchorAfterMultiKeep(
        IReadOnlyList<DocumentSession> keep,
        LibraryFileRow current)
    {
        var files = SnapshotPlaylistFiles();
        var caret = PlaylistFileIndexOfRow(current);
        if (TryGetContiguousPlaylistSelectionSpan(files, out var lo, out var hi)
            && caret >= 0
            && (caret == lo || caret == hi))
        {
            var far = caret == lo ? hi : lo;
            if (_anchorIndex == far)
            {
                return;
            }

            if (_anchorIndex == caret || _anchorIndex < 0 || _anchorIndex >= files.Count)
            {
                _anchorIndex = far;
                return;
            }

            if (_anchorIndex >= lo
                && _anchorIndex <= hi
                && files[_anchorIndex].Tag is DocumentSession inward
                && KeepContainsSession(keep, inward))
            {
                return;
            }

            _anchorIndex = far;
            return;
        }

        if (_anchorIndex >= 0
            && _anchorIndex < files.Count
            && files[_anchorIndex].Tag is DocumentSession anchored
            && KeepContainsSession(keep, anchored))
        {
            return;
        }

        SetPlaylistAnchorToRow(current);
    }

    private static bool KeepContainsSession(
        IReadOnlyList<DocumentSession> keep,
        DocumentSession session)
    {
        for (var i = 0; i < keep.Count; i++)
        {
            if (ReferenceEquals(keep[i], session))
            {
                return true;
            }
        }

        return false;
    }

    private int PlaylistFileIndexOfRow(LibraryFileRow? row)
    {
        if (row is null)
        {
            return -1;
        }

        var files = SnapshotPlaylistFiles();
        for (var i = 0; i < files.Count; i++)
        {
            if (ReferenceEquals(files[i], row))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// DataGrid の CurrentItem はキャレット（なければ選択行）へ揃える。
    /// CollectionView の currency は<strong>選択行だけ</strong>に載せる。
    /// 未選択キャレットへ MoveCurrentTo すると WPF が IsSelected を先頭へ寄せ、
    /// シアンが1行目へ飛ぶ。
    /// </summary>
    private void PinSelectionCurrent()
    {
        var caret = ResolvePlaylistCaretRow();
        var selected = _grid.SelectedItem;
        var gridCurrent = caret ?? selected;
        if (gridCurrent is not null && !ReferenceEquals(_grid.CurrentItem, gridCurrent))
        {
            _grid.CurrentItem = gridCurrent;
        }

        // CollectionView は選択中の行のみ。キャレットが未選択なら SelectedItem へ。
        object? currency = null;
        if (caret is not null
            && (_playlistRangeCaretIndex >= 0 || caret.IsPlaylistSelected))
        {
            currency = caret;
        }
        else if (selected is not null)
        {
            currency = selected;
        }

        PinCollectionViewCurrent(currency);
    }

    /// <summary>
    /// グループ化 <see cref="ListCollectionView"/> の CurrentItem は既定で先頭（行1）を指す。
    /// 行の差し替え（UpdateSessionRow の Replace）やレイアウト更新のたびに WPF が
    /// この CurrentItem を手がかりに IsSelected を先頭へ寄せ、シアンが1行目へ飛ぶ。
    /// 選択中の行へ CurrentItem を固定し、未選択なら外す。再生追従や強制復帰はしない。
    /// </summary>
    private void PinCollectionViewCurrent(object? current)
    {
        if (_grid.ItemsSource is not ICollectionView view)
        {
            return;
        }

        if (current is null)
        {
            if (view.CurrentItem is not null || view.CurrentPosition >= 0)
            {
                view.MoveCurrentToPosition(-1);
            }

            return;
        }

        if (!ReferenceEquals(view.CurrentItem, current))
        {
            view.MoveCurrentTo(current);
        }
    }

    private void SyncGroupChrome()
    {
        _grid.HeadersVisibility = _rows.Count > 0 || _columnChromeFadingOut
            ? DataGridHeadersVisibility.Column
            : DataGridHeadersVisibility.None;
        var showJackets = ShowsGroupJackets;
        if (!_columnChromeFadingOut)
        {
            _groupSpacer.Visibility = showJackets ? Visibility.Visible : Visibility.Collapsed;
            _grid.FrozenColumnCount = showJackets ? 1 : 0;
            SetPlaylistBandLeft(_grid, showJackets ? GroupJacketColumnWidth : 0);
        }

        if (!KeepsColumnLayoutWhileEmpty())
        {
            ApplyColumnDisplayOrder(_visibleColumns);
        }
    }

    internal void EnsureGroupScrollHook()
    {
        if (_gridScrollHooked)
        {
            return;
        }

        if (FindDataGridScrollViewer() is not { } scroll)
        {
            return;
        }

        scroll.ScrollChanged += GridScroll_Changed;
        EnsurePlaylistBringIntoViewHook(scroll);
        _grid.SizeChanged += (_, _) => QueueGroupViewportChanged();
        EnsurePlaylistEndPad();
        _gridScrollHooked = true;
        GroupViewportChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// ScrollContentPresenter で RequestBringIntoView を握る。
    /// DataGrid への AddHandler では ScrollViewer が先に縦スクロールしてしまう。
    /// </summary>
    private void EnsurePlaylistBringIntoViewHook(ScrollViewer scroll)
    {
        if (_playlistBringIntoViewHooked)
        {
            return;
        }

        if (FindDescendant<ScrollContentPresenter>(scroll) is not { } presenter)
        {
            // テンプレート展開前は見つからない。次のレイアウトで再試行。
            Dispatcher.BeginInvoke(
                () =>
                {
                    if (_playlistBringIntoViewHooked
                        || FindDataGridScrollViewer() is not { } later)
                    {
                        return;
                    }

                    EnsurePlaylistBringIntoViewHook(later);
                },
                DispatcherPriority.Loaded);
            return;
        }

        presenter.RequestBringIntoView += Grid_RequestBringIntoView;
        _playlistBringIntoViewHooked = true;
    }

    /// <summary>
    /// ScrollUnit.Item だと末尾行がビュー下端に見切れるので、ItemsPresenter に下余白を足す。
    /// </summary>
    private void EnsurePlaylistEndPad()
    {
        if (_playlistEndPadApplied)
        {
            return;
        }

        if (FindDescendant<ItemsPresenter>(_grid) is not { } presenter)
        {
            // 仮想化前は見つからないことがある。次のレイアウトで再試行。
            if (!_playlistEndPadRetryQueued)
            {
                _playlistEndPadRetryQueued = true;
                Dispatcher.BeginInvoke(
                    () =>
                    {
                        _playlistEndPadRetryQueued = false;
                        EnsurePlaylistEndPad();
                    },
                    DispatcherPriority.Loaded);
            }

            return;
        }

        var pad = DesignMetrics.LibraryPlaylistEndPad;
        var margin = presenter.Margin;
        if (margin.Bottom + 0.5 < pad)
        {
            presenter.Margin = new Thickness(margin.Left, margin.Top, margin.Right, pad);
        }

        _playlistEndPadApplied = true;
    }

    private void GridScroll_Changed(object sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalChange == 0
            && e.ViewportHeightChange == 0
            && e.ExtentHeightChange == 0
            && e.HorizontalChange == 0
            && e.ViewportWidthChange == 0
            && e.ExtentWidthChange == 0)
        {
            return;
        }

        // グループ化 Item スクロールが Alt 位置を戻したら、次のディスパッチで張り直す。
        // Alt 押し中は Apply 側の Repin に任せ、ここでの再スケジュールはしない（重い）。
        if (_playlistViewportBrowse
            && _playlistPinnedOffset is not null
            && e.VerticalChange != 0
            && _playlistScrollIntentDepth == 0
            && !_playlistAltScrollChromeActive)
        {
            if (Math.Abs(e.VerticalChange) >= 0.5)
            {
                _playlistPinnedOffset = null;
                _playlistRepinGeneration++;
                _playlistRepinQueued = false;
                _playlistRepinReleasePinWhenIdle = false;
            }
            else
            {
                SchedulePlaylistViewportRepin();
            }
        }

        // 連打中は sticky／反射を後回し。止まったあとの Idle で一度だけ合わせる。
        _playlistLastScrollTickMs = Environment.TickCount64;
        _playlistScrollBurstCount++;
        if (e.VerticalChange != 0 || e.HorizontalChange != 0)
        {
            SetPlaylistJacketLiteChrome(true);
        }

        if (IsPlaylistNavigationKeyHeld()
            || (_playlistAltScrollChromeActive && IsPlaylistAltScrollKeyHeld())
            || _playlistSuppressGroupViewportQueue)
        {
            _playlistGroupViewportDirty = true;
        }
        else
        {
            QueueGroupViewportChanged();
        }
    }

    /// <summary>
    /// sticky はスクロール静止後に一度。連打中の 5ms×毎フレームをやめる。
    /// ContextIdle の再キューは Flush が止まらなくなるので、連打時は Timer で待つ。
    /// </summary>
    private void QueueGroupViewportChanged()
    {
        _playlistGroupViewportDirty = true;
        var gen = ++_playlistStickyFlushGeneration;
        if (_playlistScrollBurstCount > 1)
        {
            ScheduleStickyFlushTimer(gen);
            return;
        }

        Dispatcher.BeginInvoke(() => TryFlushSticky(gen), DispatcherPriority.ContextIdle);
    }

    private void ScheduleStickyFlushTimer(int gen)
    {
        _playlistStickyFlushTimerGen = gen;
        _playlistStickyFlushTimer ??= CreateStickyFlushTimer();
        _playlistStickyFlushTimer.Stop();
        _playlistStickyFlushTimer.Interval = TimeSpan.FromMilliseconds(40);
        _playlistStickyFlushTimer.Start();
    }

    private DispatcherTimer CreateStickyFlushTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            TryFlushSticky(_playlistStickyFlushTimerGen);
        };
        return timer;
    }

    private void TryFlushSticky(int gen)
    {
        if (gen != _playlistStickyFlushGeneration)
        {
            return;
        }

        if (IsPlaylistNavigationKeyHeld()
            || (_playlistAltScrollChromeActive && IsPlaylistAltScrollKeyHeld()))
        {
            _playlistGroupViewportDirty = true;
            return;
        }

        // 連打がまだ続いていればタイマーを振り直す（Idle 再キューはしない）。
        if (_playlistScrollBurstCount > 1
            && Environment.TickCount64 - _playlistLastScrollTickMs < 40)
        {
            ScheduleStickyFlushTimer(gen);
            return;
        }

        _playlistScrollBurstCount = 0;
        FlushDeferredGroupViewportIfNeeded();
    }

    /// <summary>
    /// Alt 閲覧中の引き戻し、および Page 移動中の SelectedItem 同期による
    /// 「選択行をビュー最上段へ」を握る。スクロールは相対 offset 追従だけにする。
    /// ScrollContentPresenter にも同じハンドラを付け、ScrollViewer より前で止める。
    /// </summary>
    private void Grid_RequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        if (_suppressPlaylistBringIntoView
            || _playlistViewportBrowse
            || _playlistPageNavLiteArmed
            || _playlistMoveLiteScrollPending
            || _playlistLiteScrollCatchUp)
        {
            e.Handled = true;
        }
    }

    internal double RowsViewportTop()
    {
        if (FindDescendant<DataGridColumnHeadersPresenter>(_grid) is { } headers
            && headers.ActualHeight > 0)
        {
            try
            {
                var top = headers.TransformToAncestor(_grid).Transform(new Point(0, 0)).Y;
                return top + headers.ActualHeight;
            }
            catch (InvalidOperationException)
            {
            }
        }

        return _grid.ColumnHeaderHeight > 0 && !double.IsNaN(_grid.ColumnHeaderHeight)
            ? _grid.ColumnHeaderHeight
            : 28;
    }

    /// <summary>行が見える下端。横スクロールバー分は除く。</summary>
    internal double RowsViewportBottom()
    {
        var bottom = _grid.ActualHeight;
        if (FindDataGridScrollViewer() is not { } scroll
            || scroll.ComputedHorizontalScrollBarVisibility != Visibility.Visible)
        {
            return bottom;
        }

        foreach (var bar in EnumerateScrollBars(scroll))
        {
            if (bar.Orientation == Orientation.Horizontal && bar.ActualHeight > 1)
            {
                return Math.Max(RowsViewportTop() + 1, bottom - bar.ActualHeight);
            }
        }

        return Math.Max(RowsViewportTop() + 1, bottom - DesignMetrics.SettingsScrollBarWidth);
    }

    private static IEnumerable<ScrollBar> EnumerateScrollBars(DependencyObject root)
    {
        if (root is ScrollBar bar)
        {
            yield return bar;
            yield break;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            foreach (var child in EnumerateScrollBars(VisualTreeHelper.GetChild(root, i)))
            {
                yield return child;
            }
        }
    }

    internal double GroupHorizontalOffset() =>
        FindDataGridScrollViewer()?.HorizontalOffset ?? 0;

    private static T? FindDescendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            var nested = FindDescendant<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static T? FindAncestor<T>(DependencyObject? origin)
        where T : DependencyObject
    {
        while (origin is not null)
        {
            if (origin is T match)
            {
                return match;
            }

            origin = origin is Visual
                ? VisualTreeHelper.GetParent(origin)
                : LogicalTreeHelper.GetParent(origin);
        }

        return null;
    }


    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // マウスや通常キーの選択にキャレットを追従。
        // プログラム側の選択変更中（_syncing）やキー移動の ScrollIntoView 中（_deferActivate）
        // は上書きしない。仮想化レイアウトが SelectedItem を先頭へ寄せてもシアンを奪われない。
        if (!_syncing && !_deferActivate && _grid.SelectedItem is LibraryFileRow selected)
        {
            _playlistCaretRow = selected;
            // Single モードの素クリックは DataGrid が SelectedItem だけ変える。
            // すでに帯選択内なら複数選択を崩さない（再生追従の Quiet など）。
            if ((Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Control)) == 0
                && !selected.IsPlaylistSelected)
            {
                ClearPlaylistRowSelectionFlags();
                SetPlaylistRowSelected(selected, true);
                _playlistRangeCaretIndex = -1;
            }
        }

        NotePlaylistSelectionChanged();
        if (_syncing || _deferActivate || SelectedSession is not { } session)
        {
            return;
        }

        // 複数帯のキャレット追従ではアンカーを動かさない。素の単一選択のときだけ起点を更新。
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0
            && _playlistSelectedRows.Count <= 1
            && _grid.SelectedItem is LibraryFileRow selectedRow)
        {
            SetPlaylistAnchorToRow(selectedRow);
        }

        RefreshGroupJacketsForActiveRow();
        SessionActivated?.Invoke(this, session);
    }

    /// <summary>
    /// メニュー閉鎖直後の dismiss 貫通を、グリッド以外（検索・ツリー境界など）でも握りつぶす。
    /// メニュー本体が開いているあいだは触らない（ポップアップ外のこのビューへの Down はグリッド側で処理）。
    /// </summary>
    private void LibraryBrowser_PreviewMouseLeftButtonDownForDismissGuard(
        object sender,
        MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left
            || HasOpenContextMenu
            || !_contextMenuDismissGuard)
        {
            return;
        }

        AbandonPlaylistPendingClick();
        _suppressPlaylistPlainPressComplete = true;
        e.Handled = true;
    }

    private void Grid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left
            || e.OriginalSource is not DependencyObject origin)
        {
            return;
        }

        // 右クリックメニューを外側クリックで閉じる dismiss は「閉じるだけ」。
        // この貫通クリックが DataGrid の既定選択 → SessionActivated（＝別トラックへ切替・再生）や
        // DnD を起こすと、プレイヤーで選択以外のトラックが消える不具合になる。
        // dismiss クリックはメニューが閉じた直後に届くので _grid.ContextMenu.IsOpen だけでは拾えない。
        // 閉じた同じ左クリックが上がるまで立つ dismiss ガードも見て握りつぶす。
        if (_grid.ContextMenu is { IsOpen: true } || IsContextMenuDismissGuardActive)
        {
            AbandonPlaylistPendingClick();
            ReleasePlaylistMouseCapture();
            _suppressPlaylistPlainPressComplete = true;
            e.Handled = true;
            return;
        }

        // チェックボックスは選択ハンドラに吸わせず、そのままトグルさせる。
        if (FindAncestor<CheckBox>(origin) is not null)
        {
            return;
        }

        if (IsPlaylistSelectionChrome(origin)
            || FindPlaylistRow(origin) is not { } row)
        {
            // 余白・列ヘッダ・グループ見出しでもプレイリストをアクティブにする。
            ActivatePlaylistPaneFromClick();
            return;
        }

        RememberPlaylistClickFocus();
        var modifiers = Keyboard.Modifiers;
        var control = (modifiers & ModifierKeys.Control) != 0;
        var shift = (modifiers & ModifierKeys.Shift) != 0;
        if (!control && !shift)
        {
            BeginPlaylistPlainPress(row, e.ClickCount);
            _playlistDragStart = e.GetPosition(null);
            if (_playlistPendingSingleSelect is not null)
            {
                e.Handled = true;
                CaptureMouse();
                return;
            }

            // セル外（末列右の余白＝行帯）は DataGrid 既定の SelectedItem 更新が走らない。
            // 素のセルクリックと同じく、その行へ単一選択を移す。
            if (FindAncestor<DataGridCell>(origin) is null)
            {
                e.Handled = true;
                CaptureMouse();
                if (!row.IsPlaylistSelected || _playlistSelectedRows.Count != 1)
                {
                    SelectOnlyPlaylistRow(row);
                }

                EnsureListFocused();
            }

            return;
        }

        ClearPlaylistDrag();

        var index = PlaylistFileIndexOfRow(row);
        if (index < 0)
        {
            return;
        }

        e.Handled = true;
        ApplyPlaylistModifierClick(index, shift, control);
        EnsureListFocused();
    }

    private void PlaylistHost_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_playlistDragBusy
            || _playlistDragStart is null
            || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var delta = e.GetPosition(null) - _playlistDragStart.Value;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var paths = _playlistDragPaths.Length > 0
            ? _playlistDragPaths
            : SelectedPlaylistCopyPaths();
        if (paths.Length == 0)
        {
            return;
        }

        ClearPlaylistDrag();
        CancelPlaylistFocusRestore();
        _playlistDragBusy = true;
        ReleasePlaylistMouseCapture();
        if (Mouse.Captured is not null)
        {
            Mouse.Capture(null);
        }

        // DataGrid の選択ドラッグと同じマウス処理から同期で入れると、
        // OLE が即キャンセルされる。フォーカス復帰の Loaded も入れ子ループで走る。
        Dispatcher.BeginInvoke(
            () =>
            {
                try
                {
                    if (Mouse.LeftButton != MouseButtonState.Pressed)
                    {
                        return;
                    }

                    if (Mouse.Captured is not null)
                    {
                        Mouse.Capture(null);
                    }

                    BeginFileCopyDrag(this, paths);
                }
                finally
                {
                    _playlistDragBusy = false;
                }
            },
            DispatcherPriority.Input);
    }

    private void PlaylistHost_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // メニュー外クリックで閉じた直後の MouseUp で、保留中の単一選択確定が走らないようにする。
        // HasOpenContextMenu だけでは閉じた直後を拾えないので dismiss ガードも見る。
        if (HasOpenContextMenu
            || IsContextMenuDismissGuardActive
            || _suppressPlaylistPlainPressComplete)
        {
            AbandonPlaylistPendingClick();
            ReleasePlaylistMouseCapture();
            return;
        }

        CompletePlaylistPlainPress();
    }

    private void ClearPlaylistDrag()
    {
        _playlistDragStart = null;
        _playlistDragPaths = [];
        _playlistPendingSingleSelect = null;
    }

    internal void AbandonPlaylistPendingClick() => _playlistPendingSingleSelect = null;

    private void ReleasePlaylistMouseCapture()
    {
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
    }

    internal void BeginPlaylistPlainPress(LibraryFileRow row, int clickCount)
    {
        _playlistDragPaths = PlaylistCopyPathsFromRow(row);
        _playlistPendingSingleSelect = ShouldHoldPlaylistMultiSelect(row, clickCount)
            ? row
            : null;
    }

    internal void CompletePlaylistPlainPress()
    {
        ReleasePlaylistMouseCapture();
        var pending = _playlistPendingSingleSelect;
        var busy = _playlistDragBusy;
        ClearPlaylistDrag();
        if (pending is null || busy)
        {
            return;
        }

        SelectOnlyPlaylistRow(pending);
    }

    internal bool ShouldHoldPlaylistMultiSelect(LibraryFileRow row, int clickCount) =>
        clickCount == 1
        && _playlistSelectedRows.Count > 1
        && row.IsPlaylistSelected;

    internal void SelectOnlyPlaylistRow(LibraryFileRow row)
    {
        if (_browsePreviewActive && row.IsBrowsePreview)
        {
            SelectOnlyBrowsePreviewRow(row);
            return;
        }

        if (row.Tag is not DocumentSession session)
        {
            return;
        }

        _syncing = true;
        try
        {
            ApplyRowSelectionCore(session, [session]);
        }
        finally
        {
            _syncing = false;
        }

        RefreshGroupJacketsForActiveRow();
        SessionActivated?.Invoke(this, session);
    }

    internal string[] PlaylistCopyPathsFromRow(LibraryFileRow row)
    {
        // 簡易表示はドラッグによるファイルコピーもしない。
        if (_browsePreviewActive)
        {
            return [];
        }

        if (row.Tag is not DocumentSession clicked)
        {
            return [];
        }

        var selectedSessions = SelectedSessions;
        DocumentSession[] sessions = selectedSessions.Contains(clicked) && selectedSessions.Length > 0
            ? selectedSessions
            : [clicked];
        return LibraryShellFiles.ExistingPaths(sessions.Select(session => session.Document.SourcePath));
    }

    internal void ApplyPlaylistModifierClick(int index, bool shift, bool control)
    {
        _deferActivate = true;
        try
        {
            var files = SnapshotPlaylistFiles();
            if ((uint)index >= (uint)files.Count)
            {
                return;
            }

            if (shift)
            {
                var from = ResolvePlaylistExtendAnchor(files, index);
                _anchorIndex = from;
                SelectPlaylistFileRange(from, index, files);
            }
            else if (control)
            {
                ToggleSelectionAt(index, files);
            }
        }
        finally
        {
            _deferActivate = false;
        }

        RefreshGroupJacketsForActiveRow();
    }

    private void ToggleSelectionAt(int index, IReadOnlyList<LibraryFileRow>? files = null)
    {
        files ??= SnapshotPlaylistFiles();
        if ((uint)index >= (uint)files.Count)
        {
            return;
        }

        var fileRow = files[index];
        if (fileRow.Tag is not DocumentSession
            && !(_browsePreviewActive && fileRow.IsBrowsePreview))
        {
            return;
        }

        _syncing = true;
        SuspendPlaylistSelectionNotify();
        try
        {
            SetPlaylistRowSelected(fileRow, !fileRow.IsPlaylistSelected);
            SetPlaylistAnchorToRow(fileRow);
            _playlistRangeCaretIndex = -1;
            if (fileRow.IsPlaylistSelected)
            {
                SyncPlaylistCaretToGrid(fileRow);
            }
            else if (_playlistSelectedRows.Count > 0)
            {
                LibraryFileRow? next = null;
                foreach (var row in _playlistSelectedRows)
                {
                    next = row;
                    break;
                }

                SyncPlaylistCaretToGrid(next);
            }
            else
            {
                SyncPlaylistCaretToGrid(null);
            }

            // DataGrid の CurrentItem だけキャレットへ。CollectionView.MoveCurrentTo はしない
            // （未選択行へ載せるとシアンが1行目へ飛ぶ）。
            if (_playlistCaretRow is not null
                && !ReferenceEquals(_grid.CurrentItem, _playlistCaretRow))
            {
                _grid.CurrentItem = _playlistCaretRow;
            }
        }
        finally
        {
            _syncing = false;
            ResumePlaylistSelectionNotify();
        }
    }

    private void SuspendPlaylistSelectionNotify() => _playlistSelectionNotifyDepth++;

    private void ResumePlaylistSelectionNotify()
    {
        if (_playlistSelectionNotifyDepth > 0)
        {
            _playlistSelectionNotifyDepth--;
        }

        if (_playlistSelectionNotifyDepth != 0)
        {
            return;
        }

        RefreshPlaylistSelectionBandEdges();
        if (!_playlistSelectionNotifyPending)
        {
            return;
        }

        _playlistSelectionNotifyPending = false;
        RevealPlaylistScrollIfSelectionChanged();
        PlaylistSelectionChanged?.Invoke(this, EventArgs.Empty);
        RequestHeaderStructureRefresh();
    }

    private void NotePlaylistSelectionChanged()
    {
        if (_playlistSelectionNotifyDepth > 0)
        {
            _playlistSelectionNotifyPending = true;
            return;
        }

        RefreshPlaylistSelectionBandEdges();
        RevealPlaylistScrollIfSelectionChanged();
        PlaylistSelectionChanged?.Invoke(this, EventArgs.Empty);
        RequestHeaderStructureRefresh();
    }

    private void RevealPlaylistScrollIfSelectionChanged()
    {
        var stamp = ComputePlaylistSelectionStamp();
        if (stamp == _playlistScrollRevealSelectionStamp)
        {
            return;
        }

        _playlistScrollRevealSelectionStamp = stamp;
        LibraryScrollReveal.RevealTemporarily(_grid);
    }

    private int ComputePlaylistSelectionStamp()
    {
        var hash = new HashCode();
        foreach (var row in BoundRows)
        {
            if (!row.IsPlaylistSelected || row.Tag is not DocumentSession session)
            {
                continue;
            }

            hash.Add(session);
        }

        if (_playlistCaretRow?.Tag is DocumentSession caret)
        {
            hash.Add(caret);
        }

        return hash.ToHashCode();
    }

    /// <summary>
    /// 連続選択の先頭／末尾だけ角丸。グループ見出しなど非ファイル行は帯を切る。
    /// </summary>
    private void RefreshPlaylistSelectionBandEdges()
    {
        var seen = new HashSet<LibraryFileRow>();
        var run = new List<LibraryFileRow>();
        void Flush()
        {
            for (var i = 0; i < run.Count; i++)
            {
                var row = run[i];
                row.SelectionBandEdge = SelectionBandCorners.EdgeAt(i, run.Count);
                seen.Add(row);
            }

            run.Clear();
        }

        foreach (var item in _grid.Items)
        {
            if (item is not LibraryFileRow row)
            {
                Flush();
                continue;
            }

            if (row.IsPlaylistSelected)
            {
                run.Add(row);
                continue;
            }

            Flush();
            if (row.SelectionBandEdge != SelectionBandEdge.None)
            {
                row.SelectionBandEdge = SelectionBandEdge.None;
            }
        }

        Flush();
        foreach (var row in _playlistSelectedRows)
        {
            if (!seen.Contains(row))
            {
                row.SelectionBandEdge = SelectionBandEdge.Solo;
            }
        }
    }

    private static LibraryFileRow? FindPlaylistRow(DependencyObject origin)
    {
        while (origin is not null)
        {
            if (origin is DataGridRow { Item: LibraryFileRow row })
            {
                return row;
            }

            if (origin is DataGrid)
            {
                return null;
            }

            origin = VisualTreeHelper.GetParent(origin);
        }

        return null;
    }

    private static bool IsPlaylistSelectionChrome(DependencyObject origin)
    {
        while (origin is not null)
        {
            if (origin is DataGridColumnHeader or Thumb or LibraryGroupHeader or LibraryGroupJacketImage)
            {
                return true;
            }

            if (origin is DataGrid)
            {
                return false;
            }

            origin = VisualTreeHelper.GetParent(origin);
        }

        return false;
    }

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_browsePreviewActive)
        {
            BrowsePreviewPlayRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (SelectedSession is { } session)
        {
            SessionPlayRequested?.Invoke(this, session);
        }
    }


    /// <summary>設定のラウドネスターゲット。列の青／黄／赤をやり直す。</summary>
    public void ApplyLoudnessTarget(double targetLufs)
    {
        var target = LoudnessMeterEngine.ClampTargetLufs(targetLufs);
        var seen = new HashSet<LibraryFileRow>();
        PaintLoudnessTones(_rows, target, seen);
        PaintLoudnessTones(_items, target, seen);
    }

    private static void PaintLoudnessTones(
        IEnumerable<LibraryFileRow> rows,
        double target,
        HashSet<LibraryFileRow> seen)
    {
        foreach (var row in rows)
        {
            if (!seen.Add(row))
            {
                continue;
            }

            row.LoudnessTone = LibraryFileRow.ToneFor(row.IntegratedLufs, target);
        }
    }

    /// <summary>設定の既定 Wave フォーマット。違うレート／ビット／Ch をオレンジにする基準。</summary>
    public void SetDefaultAudioFormat(DefaultAudioFormat.Spec format)
    {
        var rate = format.SampleRate;
        var bits = format.BitsPerSample;
        var channels = format.Channels;
        if (_defaultSampleRate == rate
            && _defaultBitsPerSample == bits
            && _defaultChannels == channels)
        {
            return;
        }

        _defaultSampleRate = rate;
        _defaultBitsPerSample = bits;
        _defaultChannels = channels;
        if (_rows.Count == 0)
        {
            return;
        }

        var active = SelectedSession;
        var selected = PlaylistBandSessions();
        var rows = new LibraryFileRow[_rows.Count];
        for (var i = 0; i < _rows.Count; i++)
        {
            rows[i] = _rows[i].Tag is DocumentSession session
                ? CreateRowWithDefaults(session)
                : _rows[i];
        }

        _rows = SortRows(rows);
        LibraryFileList.ApplyGroupKeys(_rows, _group);
        BindRows(active, selected);
    }

    internal static AudioFileTags HydrateIntegratedLufsFromCache(AudioDocument document)
    {
        var tags = document.Tags;
        if (!AudioCodec.IsUncompressedPcm(document.SourceKind))
        {
            return tags;
        }

        if (document.SourcePath is not { Length: > 0 } path)
        {
            return tags;
        }

        if (tags.HasFileLoudness && LibraryMediaCache.TryGetFileLoudness(path, out _))
        {
            return tags;
        }

        if (tags.HasFileLoudness)
        {
            tags = tags.WithoutFileLoudness();
            document.ApplyTags(tags);
        }

        if (LibraryMediaCache.TryGetFileLoudness(path, out var loudness))
        {
            document.ApplyTags(tags.WithFileLoudness(loudness));
            return document.Tags;
        }

        if (tags.IntegratedLufs is not null
            || !LibraryMediaCache.TryGetLoudness(path, out var lufs))
        {
            return tags;
        }

        document.ApplyTags(tags.WithIntegratedLufs(lufs));
        return document.Tags;
    }

    /// <summary>
    /// PCM 世代が変わったあと、Tags／.lufs の古い LKFS を捨てて測り直し待ちにする。
    /// 保存時に PutFileLoudness が旧値を新 size/mtime へ載せ替えるのを防ぐ。
    /// </summary>
    internal static void InvalidateFileLoudness(AudioDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var tags = document.Tags;
        if (tags.HasFileLoudness || tags.IntegratedLufs is not null)
        {
            document.ApplyTags(tags.WithoutFileLoudness());
        }

        if (document.SourcePath is { Length: > 0 } path)
        {
            LibraryMediaCache.DeleteLoudness(path);
        }
    }

    internal static string FormatKind(AudioFileKind kind) => LibraryPlaylistSearchTexts.FormatKind(kind);


    private static byte[] ReadEmbeddedArtwork(AudioFileKind kind, string path)
    {
        if (kind == AudioFileKind.M4a)
        {
            return M4aArtwork.TryRead(path, out var art) ? art : [];
        }

        if (LibraryArtworkScan.IsVideoKind(kind))
        {
            return VideoArtwork.TryRead(path, out var frame) ? frame : [];
        }

        return Id3Artwork.TryRead(path, out var mp3) ? mp3 : [];
    }

    private void CopyPathTexts(string[] paths, bool fullPath)
    {
        var text = fullPath
            ? DocumentFileNames.ClipboardFullPaths(paths)
            : DocumentFileNames.ClipboardFileNames(paths);
        if (text.Length == 0)
        {
            return;
        }

        SystemClipboard.TrySetText(text, Window.GetWindow(this));
    }

    /// <summary>簡易表示（Browse Preview）で選択中の実在ディスクパス一覧。</summary>
    public string[] SelectedBrowsePreviewPaths() =>
        _browsePreviewActive
            ? LibraryShellFiles.ExistingPaths(SelectedBrowsePreviewDiskPaths())
            : [];

    private void CopyGoogleDriveLinks(string[] paths, bool fullPath)
    {
        var text = GoogleDriveLinks.ClipboardLinks(paths, fullPath);
        if (text.Length == 0)
        {
            return;
        }

        SystemClipboard.TrySetText(text, Window.GetWindow(this));
    }

    private void BindLibraryCopyCommand(UIElement target, LibraryPane pane)
    {
        target.CommandBindings.Add(new CommandBinding(
            ApplicationCommands.Copy,
            (_, e) =>
            {
                CopyPaths(CopyPathsFor(pane));
                e.Handled = true;
            },
            (_, e) =>
            {
                e.CanExecute = pane != LibraryPane.ThisPc && CopyPathsFor(pane).Length > 0;
                e.Handled = true;
            }));
    }

    private string[] SelectedExplorerTransferPaths()
    {
        var paths = SelectedExplorerFolders;
        if (paths.Length == 0)
        {
            return [];
        }

        var walk = SnapshotExplorerPlaylistWalk();
        if (walk.Active)
        {
            paths = LibrarySearchQuery.CollectPlaylistFiles(
                paths,
                walk.Groups,
                walk.Visible,
                walk.Roots,
                walk.TagTexts);
        }

        return LibraryShellFiles.ExistingPaths(paths);
    }

    private string[] SelectedColorPaths()
    {
        var sessions = SelectedSessions;
        if (sessions.Length == 0)
        {
            return [];
        }

        var paths = new List<string>(sessions.Length);
        foreach (var session in sessions)
        {
            if (session.Document.SourcePath is { Length: > 0 } path)
            {
                paths.Add(path);
            }
        }

        return [.. paths];
    }

    private string[] SelectedPlaylistCopyPaths()
    {
        // 簡易表示のコピー／切り取りは CopyPathsFor 側。ドラッグの元にはしない。
        if (_browsePreviewActive)
        {
            return [];
        }

        var sessions = SelectedSessions;
        if (sessions.Length == 0)
        {
            return [];
        }

        var paths = new string[sessions.Length];
        for (var i = 0; i < sessions.Length; i++)
        {
            paths[i] = sessions[i].Document.SourcePath ?? string.Empty;
        }

        return LibraryShellFiles.ExistingPaths(paths);
    }

    private static void BeginFileCopyDrag(DependencyObject source, string[] paths)
    {
        var data = LibraryShellFiles.CreateOleCopyData(paths);
        if (data is null)
        {
            return;
        }

        DragDrop.DoDragDrop(source, data, DragDropEffects.Copy);
    }


}

/// <summary>
/// 列見出し。▼▲ を自分で持つ。DataGrid の SortDirection トリガーは読み込みで消える。
/// </summary>
internal sealed class LibrarySortHeader : StackPanel
{
    internal const double MarkWidth = 6;
    internal const double MarkMargin = 3;
    internal const double MarksGap = 4;

    private readonly TextBlock _label;
    private readonly StackPanel _marks;
    private readonly System.Windows.Shapes.Path _down;
    private readonly System.Windows.Shapes.Path _up;

    public LibrarySortHeader(string label)
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        _label = new TextBlock
        {
            Text = label,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true,
        };
        // 背面グロー／動画プレビューが動くと ClearType の色付きフリンジが
        // 背景色に追従して約 1px 揺れて見える。グレースケールで止める。
        TextOptions.SetTextRenderingMode(_label, TextRenderingMode.Grayscale);
        TextOptions.SetTextFormattingMode(_label, TextFormattingMode.Display);
        _marks = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(MarksGap, 0, 0, 0),
        };
        _down = CreateMark("ArrowDown", "M0,0 L8,0 L4,6 Z");
        _up = CreateMark("ArrowUp", "M0,6 L8,6 L4,0 Z");
        _marks.Children.Add(_down);
        _marks.Children.Add(_up);
        Children.Add(_label);
        Children.Add(_marks);
        ShowSort(active: false, ascending: true);
    }

    public string Label
    {
        get => _label.Text;
        set => _label.Text = value;
    }

    public void ShowSort(bool active, bool ascending)
    {
        var show = active ? Visibility.Visible : Visibility.Collapsed;
        _marks.Visibility = show;
        _down.Visibility = show;
        _up.Visibility = show;
        if (!active)
        {
            return;
        }

        _up.SetResourceReference(
            System.Windows.Shapes.Shape.FillProperty,
            ascending ? "AccentCyanBrush" : "PrimaryForeBrush");
        _down.SetResourceReference(
            System.Windows.Shapes.Shape.FillProperty,
            ascending ? "PrimaryForeBrush" : "AccentCyanBrush");
        _up.Opacity = 1;
        _down.Opacity = 1;
    }

    private static System.Windows.Shapes.Path CreateMark(string name, string data) =>
        new()
        {
            Name = name,
            Data = Geometry.Parse(data),
            Width = MarkWidth,
            Height = 5,
            Stretch = Stretch.Fill,
            Margin = new Thickness(MarkMargin, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
}

/// <summary>ジャケット下の床映り込み（同寸の上下反転＋接点側が濃く下へフェード）。</summary>
internal static class LibraryJacketReflection
{
    /// <summary>鏡面の見える高さ（元画像に対する比率）。</summary>
    internal const double HeightFactor = 0.28;
    /// <summary>本体と鏡面のすき間（DIP）。</summary>
    internal const double GapDip = 1;
}

internal sealed class LibraryJacketReflectionView : Border
{
    private readonly Image _image = new();

    public LibraryJacketReflectionView(double faceSize)
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        ClipToBounds = true;
        Margin = new Thickness(0, LibraryJacketReflection.GapDip, 0, 0);
        Padding = new Thickness(0);
        BorderThickness = new Thickness(0);
        OpacityMask = GetOpacityMask();

        _image.Stretch = Stretch.Uniform;
        _image.SnapsToDevicePixels = true;
        _image.VerticalAlignment = VerticalAlignment.Top;
        _image.HorizontalAlignment = HorizontalAlignment.Center;
        // レイアウト上は同寸のまま反転し、上端クリップで床側だけ見せる。
        _image.LayoutTransform = new ScaleTransform(1, -1);
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        Child = _image;
        SyncFaceSize(faceSize, faceSize);
    }

    public ImageSource? Source
    {
        get => _image.Source;
        set => _image.Source = value;
    }

    public void SyncFaceSize(double faceWidth, double faceHeight)
    {
        faceWidth = Math.Max(1, faceWidth);
        faceHeight = Math.Max(1, faceHeight);
        Width = faceWidth;
        Height = faceHeight * LibraryJacketReflection.HeightFactor;
        _image.Width = faceWidth;
        _image.Height = faceHeight;
    }

    internal static void FitWithin(
        double maxEdge,
        int pixelWidth,
        int pixelHeight,
        out double width,
        out double height)
    {
        maxEdge = Math.Max(1, maxEdge);
        pixelWidth = Math.Max(1, pixelWidth);
        pixelHeight = Math.Max(1, pixelHeight);
        var scale = Math.Min(maxEdge / pixelWidth, maxEdge / pixelHeight);
        width = pixelWidth * scale;
        height = pixelHeight * scale;
    }

    private static Brush? _cachedOpacityMask;

    internal static void InvalidateOpacityMaskCache() => _cachedOpacityMask = null;

    internal static Brush GetOpacityMask() => _cachedOpacityMask ??= CreateOpacityMask();

    internal static Brush CreateOpacityMask()
    {
        var peak = Theme.Get("PlayerJacketReflectionBrush");
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
        };
        brush.GradientStops.Add(new GradientStop(peak, 0));
        brush.GradientStops.Add(new GradientStop(
            Color.FromArgb((byte)(peak.A * 0.45), peak.R, peak.G, peak.B), 0.35));
        brush.GradientStops.Add(new GradientStop(
            Color.FromArgb((byte)(peak.A * 0.12), peak.R, peak.G, peak.B), 0.72));
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        brush.Freeze();
        return brush;
    }
}

/// <summary>グループ時の各動画／PDF 行ジャケット。音楽グループは左の1枚のまま。</summary>
internal sealed class LibraryRowJacketImage : Image
{
    public LibraryRowJacketImage()
    {
        var width = DesignMetrics.LibraryVisualJacketWidth;
        var height = DesignMetrics.LibraryVisualJacketHeight;
        Width = width;
        Height = height;
        MaxWidth = width;
        MaxHeight = height;
        MinWidth = width;
        Stretch = Stretch.Uniform;
        Margin = new Thickness(8, 2, 8, 2);
        SnapsToDevicePixels = true;
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        DataContextChanged += (_, _) => Reload();
        Loaded += (_, _) => Reload();
    }

    private void Reload()
    {
        if (DataContext is not LibraryFileRow row
            || !LibraryColumnFilter.IsVisualFamilyKind(LibraryColumnFilter.EffectiveKind(row)))
        {
            Source = null;
            MinHeight = 0;
            Height = 0;
            Visibility = Visibility.Collapsed;
            return;
        }

        MinHeight = DesignMetrics.LibraryVisualJacketHeight;
        Height = DesignMetrics.LibraryVisualJacketHeight;
        Visibility = Visibility.Visible;
        if (row.Tag is DocumentSession session
            && session.Document.Artwork is { Length: > 0 } bytes)
        {
            var decoded = LibraryBrowserView.TryCreateBitmap(bytes, 256);
            if (decoded is not null)
            {
                Source = decoded;
                return;
            }
        }

        Source = null;
        MinHeight = 0;
        Height = 0;
        Visibility = Visibility.Collapsed;
    }
}

internal sealed class LibraryGroupJacketImage : StackPanel
{
    private readonly Image _face = new();
    private readonly LibraryJacketReflectionView _reflection;
    private readonly TranslateTransform _stick = new();
    private readonly LibraryGroupHorizontalPin _pin;
    private LibraryBrowserView? _owner;
    private double _contentHeight;
    private string? _boundGroupKey;

    public LibraryGroupJacketImage()
    {
        _pin = new LibraryGroupHorizontalPin(_stick);
        Orientation = Orientation.Vertical;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Margin = new Thickness(8, 0, 8, 0);
        Width = DesignMetrics.LibraryGroupJacketSize;
        IsHitTestVisible = false;
        RenderTransform = _stick;

        var size = DesignMetrics.LibraryGroupJacketSize;
        _face.MaxWidth = size;
        _face.MaxHeight = size;
        _face.Width = double.NaN;
        _face.Height = double.NaN;
        _face.HorizontalAlignment = HorizontalAlignment.Center;
        // 非正方形は切り抜かず最大正方形に収め、下端で反射と密着。
        _face.Stretch = Stretch.Uniform;
        _face.SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(_face, BitmapScalingMode.HighQuality);
        _face.SizeChanged += (_, _) => SyncReflectionSize();

        _reflection = new LibraryJacketReflectionView(size);
        Children.Add(_face);
        Children.Add(_reflection);

        DataContextChanged += (_, _) => Reload();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += (_, _) => UpdateSticky();
    }

    internal double StickyOffsetY => _stick.Y;

    /// <summary>
    /// レイアウト高はジャケット本体だけ。反射（影落とし）は曲行の上へ重ね、見切れ可。
    /// （反射まで入れると曲数が少ないときグループ間ギャップが広がる。）
    /// </summary>
    protected override Size MeasureOverride(Size constraint)
    {
        // Page 連打中はジャケットをレイアウトから外し、仮想化コストを下げる。
        if (_owner?.PlaylistJacketLiteChrome == true)
        {
            _contentHeight = 0;
            return new Size(0, 0);
        }

        var measured = base.MeasureOverride(constraint);
        _contentHeight = measured.Height;
        var faceHeight = _face.DesiredSize.Height;
        return new Size(measured.Width, faceHeight);
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var height = Math.Max(arrangeSize.Height, _contentHeight);
        base.ArrangeOverride(new Size(arrangeSize.Width, height));
        return arrangeSize;
    }

    private void SyncReflectionSize()
    {
        var w = _face.ActualWidth;
        var h = _face.ActualHeight;
        if (w < 1 || h < 1)
        {
            if (_face.Source is not BitmapSource bmp || bmp.PixelWidth < 1 || bmp.PixelHeight < 1)
            {
                return;
            }

            LibraryJacketReflectionView.FitWithin(
                DesignMetrics.LibraryGroupJacketSize,
                bmp.PixelWidth,
                bmp.PixelHeight,
                out w,
                out h);
        }

        _reflection.SyncFaceSize(w, h);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _owner = FindOwner();
        _owner?.EnsureGroupScrollHook();
        if (_owner is not null)
        {
            _owner.GroupArtworkChanged -= Reload;
            _owner.GroupArtworkChanged += Reload;
            _owner.GroupViewportChanged -= OnViewportChanged;
            _owner.GroupViewportChanged += OnViewportChanged;
        }

        Reload();
        // Page／連打中は sticky Transform を飛ばす（仮想化嵐の硬直要因）。
        if (_owner?.PlaylistJacketLiteChrome != true)
        {
            UpdateSticky();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_owner is not null)
        {
            _owner.GroupArtworkChanged -= Reload;
            _owner.GroupViewportChanged -= OnViewportChanged;
            _owner = null;
        }

        _stick.Y = 0;
        _pin.Reset();
    }

    private void OnViewportChanged(object? sender, EventArgs e)
    {
        if (_owner?.PlaylistJacketLiteChrome == true)
        {
            return;
        }

        UpdateSticky();
    }

    private void UpdateSticky()
    {
        var jacketH = Math.Max(_contentHeight, ActualHeight);
        if (_owner is null || Parent is not FrameworkElement stage || jacketH < 1)
        {
            return;
        }

        _owner.EnsureGroupScrollHook();
        ApplyReflectionChrome();

        try
        {
            var headerBottom = _owner.RowsViewportTopForSticky();
            var natural = TransformToAncestor(_owner.FileGrid).Transform(new Point(0, 0)).Y - _stick.Y;
            var max = Math.Max(0, stage.ActualHeight - jacketH);
            var offset = Math.Clamp(headerBottom - natural, 0, max);
            if (Math.Abs(_stick.Y - offset) > 0.5)
            {
                _stick.Y = offset;
            }

            _pin.Update(_owner, this);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void ApplyReflectionChrome()
    {
        if (_face.Source is null)
        {
            _reflection.Visibility = Visibility.Collapsed;
            return;
        }

        // 連打中は反射を消して合成を軽くする。止めれば sticky flush で戻る。
        _reflection.Visibility = _owner?.PlaylistJacketLiteChrome == true
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void Reload()
    {
        var owner = _owner ?? FindOwner();
        var group = DataContext as CollectionViewGroup;
        var groupKey = group?.Name?.ToString();
        // キャッシュ参照のみ（スクロール中はデコードしない）。出ない不具合の主因だった
        //「Alt 中に Reload 自体をスキップ」はしない。
        var art = owner?.ArtworkForGroup(group);
        if (art is null)
        {
            _face.Source = null;
            _reflection.Source = null;
            Visibility = Visibility.Collapsed;
            _boundGroupKey = null;
            return;
        }

        // Recycling で同じグループが再 Loaded されても、同じ Bitmap なら反射マスクまで作り直さない。
        if (ReferenceEquals(_face.Source, art)
            && string.Equals(_boundGroupKey, groupKey, StringComparison.Ordinal))
        {
            Visibility = Visibility.Visible;
            Opacity = 1;
            ApplyReflectionChrome();
            return;
        }

        _face.Source = art;
        _reflection.Source = art;
        Visibility = Visibility.Visible;
        Opacity = 1;
        _boundGroupKey = groupKey;
        ApplyReflectionChrome();
        // 連打中は反射サイズ計算も後回し（キー離しの sticky flush で揃う）。
        if (owner?.PlaylistJacketLiteChrome != true)
        {
            SyncReflectionSize();
        }
    }

    private LibraryBrowserView? FindOwner()
    {
        DependencyObject? current = this;
        while (current is not null)
        {
            if (current is LibraryBrowserView view)
            {
                return view;
            }

            current = VisualTreeHelper.GetParent(current)
                ?? LogicalTreeHelper.GetParent(current);
        }

        return null;
    }
}

/// <summary>
/// 横スクロール分だけ右へ戻し、グループ名とジャケットをビューポート左に残す。
/// </summary>
internal sealed class LibraryGroupHorizontalPin
{
    private readonly TranslateTransform _stick;
    private double? _restX;

    public LibraryGroupHorizontalPin(TranslateTransform stick) => _stick = stick;

    public void Reset()
    {
        _restX = null;
        _stick.X = 0;
    }

    public void Update(LibraryBrowserView owner, FrameworkElement element)
    {
        double natural;
        try
        {
            natural = element.TransformToAncestor(owner.FileGrid).Transform(new Point(0, 0)).X - _stick.X;
        }
        catch (InvalidOperationException)
        {
            return;
        }

        var scroll = owner.GroupHorizontalOffsetForSticky();
        if (scroll < 1)
        {
            _restX = natural;
        }
        else
        {
            _restX ??= natural + scroll;
        }

        var target = Math.Max(0, _restX.Value - natural);
        if (Math.Abs(_stick.X - target) > 0.5)
        {
            _stick.X = target;
        }
    }
}

internal sealed class LibraryGroupHeader : TextBlock
{
    private readonly TranslateTransform _stick = new();
    private readonly LibraryGroupHorizontalPin _pin;
    private LibraryBrowserView? _owner;

    public LibraryGroupHeader()
    {
        _pin = new LibraryGroupHorizontalPin(_stick);
        SetBinding(TextProperty, new Binding("Name"));
        FontWeight = FontWeights.SemiBold;
        FontSize = LibraryBrowserView.LibraryListFontSize;
        Margin = new Thickness(8, 8, 8, 4);
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Left;
        SetResourceReference(ForegroundProperty, "PrimaryForeBrush");
        RenderTransform = _stick;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _owner = FindOwner();
        _owner?.EnsureGroupScrollHook();
        if (_owner is not null)
        {
            _owner.GroupViewportChanged -= OnViewportChanged;
            _owner.GroupViewportChanged += OnViewportChanged;
        }

        UpdatePin();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_owner is not null)
        {
            _owner.GroupViewportChanged -= OnViewportChanged;
            _owner = null;
        }

        _pin.Reset();
    }

    private void OnViewportChanged(object? sender, EventArgs e) => UpdatePin();

    private void UpdatePin()
    {
        if (_owner is null)
        {
            return;
        }

        _owner.EnsureGroupScrollHook();
        _pin.Update(_owner, this);
    }

    private LibraryBrowserView? FindOwner()
    {
        DependencyObject? current = this;
        while (current is not null)
        {
            if (current is LibraryBrowserView view)
            {
                return view;
            }

            current = VisualTreeHelper.GetParent(current)
                ?? LogicalTreeHelper.GetParent(current);
        }

        return null;
    }
}
