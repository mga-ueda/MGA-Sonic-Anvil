using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.Editing;

namespace MgaSonicAnvil.UI;

public partial class MainWindow : Window
{
    private readonly AudioPlayer _player = new();
    private readonly DocumentWorkspace _workspace = new();
    private readonly EditHistory _idleHistory = new();
    private List<DocumentSession> _sessions => _workspace.Sessions;
    private DocumentSession? _activeSession
    {
        get => _workspace.Active;
        set => _workspace.Active = value;
    }
    private EditHistory _history => _activeSession?.History ?? _idleHistory;
    private readonly LevelMeterEngine _meter = new();
    private readonly Stopwatch _meterClock = Stopwatch.StartNew();
    private bool _meterRendering;
    private DispatcherTimer? _meterReleaseTimer;
    private TimeSpan _lastRenderingTime;
    private long _lastPlaybackVisualStamp;
    private readonly DispatcherTimer _playTimer;
    private readonly DispatcherTimer _visualPlayheadTimer;
    private readonly DispatcherTimer _markerDigitTimer;
    private readonly DispatcherTimer _markerNudgeTimer;
    private readonly DispatcherTimer _placeRepeatTimer;
    private readonly DispatcherTimer _boostNudgeTimer;
    private readonly DispatcherTimer _seekNudgeTimer;
    private readonly DispatcherTimer _videoFrameStepTimer;
    private int _seekNudgeDirection;
    private bool _seekNudgeRepeatStarted;
    private long _seekNudgeLastAt;
    private int _videoFrameStepDirection;
    private bool _videoFrameStepRepeatStarted;
    private PlaceRepeatKind _placeRepeatKind;
    private bool _placeRepeatStarted;
    private int _boostNudgeDirection;
    private bool _boostRepeatStarted;
    private bool _placeSessionOpen;
    private MarkerSnapshot[] _placeMarkersBefore = [];
    private WaveRegion[] _placeRegionsBefore = [];
    private int _markerNudgeDirection;
    private int _playbackShuttleDirection;
    /// <summary>シャトル中の絶対速度（3／0.5／0.25）。</summary>
    private double _playbackShuttleMagnitude = PlaybackSampleProvider.FastSpeed;
    /// <summary>Shift＋J／K の選択伸長付きシーク中。</summary>
    private bool _transportSelectionExtend;
    /// <summary>
    /// 範囲を選んでから再生を開始したときだけ true。選択終端で停止する。
    /// 再生中の選択変更／ダブルクリックでは false（選択はループ）。
    /// </summary>
    private bool _selectionPlayOneShot;
    /// <summary>押し中の選択付きシーク（J＝7、K＝9）。離すか他キーで -1。</summary>
    private int _transportSelectionDigit = -1;
    /// <summary>停止中に早送り／早戻しを始めたとき。キーを離したらその位置で停止のままにする。</summary>
    private bool _shuttleStartedWhileStopped;
    private bool _shuttleRestoreImmersivePause;
    private bool _nudgeAtPlayhead;
    private bool _nudgeRepeatStarted;
    private bool _timelineNudgeOpen;
    private bool _timelineNudgeIsLayerMusic;
    private MarkerSnapshot[] _timelineNudgeMarkersBefore = [];
    private WaveRegion[] _timelineNudgeRegionsBefore = [];
    private WaveSelection _timelineNudgeLoopBefore;
    private PlayerScratchSnapshot? _timelineNudgeScratchBefore;
    private (DocumentSession Session, MarkerSnapshot[] Markers, WaveSelection Loop)[] _layerTimelineNudgeBefore = [];
    private int _markerNumber;
    private int _regionNumber;
    private int _pdfPageDigit;
    private AudioDocument? _document => _activeSession?.Document;
    private RangeDivideState? _markerDivide;
    private RangeDivideState? _regionDivide;
    /// <summary>範囲等分クリックのユーザー設定。既定オフ。自動ではオンにしない。</summary>
    private bool _rangeClickEnabled;
    private AudioClip? _clipboard;
    private AudioOutputSettings _outputSettings;
    private long _lastPlaybackStart;
    private bool _syncingScroll;
    private bool _syncingChrome;
    private bool _syncingSpeakers;
    private WaveformMaximizeMode _waveformMaximizeMode;

    /// <summary>F9–F12 で選んだレイアウト枠。未選択はエディタ既定。</summary>
    private WindowLayoutSlot? _activeLayoutSlot;

    /// <summary>アクティブスロットの全画面がいまオンか（Toggle の反転先）。</summary>
    private bool _layoutFullscreenOn;

    /// <summary>
    /// Toggle スロットごとの全画面状態（起動後セッション内）。未登録＝トグル開始を使う初回。
    /// </summary>
    private readonly Dictionary<WindowLayoutSlot, bool> _layoutToggleFullscreenBySlot = new();

    /// <summary>
    /// レイアウト切替中は SizeChanged 等からの Persist を止め、離脱スロットの寸法を
    /// 次スロットへ書き込まない（F9↔F10 の位置共有を防ぐ）。
    /// </summary>
    private bool _suppressLayoutPlacementPersist;
    private WindowState _windowStateBeforeWaveformMax;
    private WindowStyle _windowStyleBeforeWaveformMax;
    private ResizeMode _resizeModeBeforeWaveformMax;
    private Rect _boundsBeforeWaveformMax;
    private bool _minimalBeforeWaveformMax;
    private double _meterColumnPreferred;
    private int _playbackGeneration;
    private int _editorPlayAfterPcmTicket;
    private bool _didRestoreLastDocument;
    private bool _startupRestoreCompleted;
    private TransportIconButton? _waapiToggle;
    private System.Windows.Controls.ContextMenu? _fadeMenu;
    private System.Windows.Controls.ContextMenu? _formatMenu;
    private System.Windows.Controls.ContextMenu? _volumeMenu;
    private System.Windows.Controls.ContextMenu? _timeStretchMenu;
    private System.Windows.Controls.ContextMenu? _silenceMenu;
    private System.Windows.Controls.ContextMenu? _silenceSelectionMenu;
    private long _silenceInsertFrame;
    private System.Windows.Controls.ContextMenu? _waveMenu;
    private FormatConvertKind _formatKind;
    private FormatSizePreview? _formatSizePreview;
    private readonly EffectPreviewState _formatPreview = new();
    private readonly EffectPreviewState _fadePreview = new();
    private bool _fadePromptIsIn;
    private bool _fadeReplayOnHighlight;
    private readonly EffectPreviewState _volumePreview = new();
    private readonly EffectPreviewState _pitchPreview = new();
    private readonly EffectPreviewState _timeStretchPreview = new();
    private bool _resumeAfterScrub;
    private bool _simpleSeekScrubActive;
    private bool _resumeAfterSimpleSeek;
    private long _playlistVideoScrubFrame = -1;
    private long _playlistVideoScrubLastMs;
    private DispatcherTimer? _playlistVideoScrubTimer;

    /// <summary>DXGI スクラブで粗い絵だけ出していて、まだ正確に出し直していないフレーム（無ければ -1）。</summary>
    private long _playlistVideoScrubPreviewFrame = -1;

    /// <summary>DXGI スクラブの静止判定。最後の要求から <see cref="LibraryPlayerMode.VideoScrubExactIdleMs"/> で正確な絵を 1 回出す。</summary>
    private DispatcherTimer? _playlistVideoScrubExactTimer;
    private bool _closing;
    /// <summary>Acrylic モーダル表示中。波形へキーボードが残らないよう Focusable を切る。</summary>
    private bool _contentFocusSuspendedForDialog;
    private bool _exitAfterFlush;
    private bool _bindingWorkspace;
    /// <summary>動画ファイルの引数／関連付け起動。専用サイズ（原寸）と位置記憶。</summary>
    private bool _videoLaunchPlacement;
    /// <summary>動画ミニ窓の原寸に対する倍率（F8／引数起動中）。</summary>
    private double _videoLaunchScale = LibraryVideoWindowScale.Native;
    private bool _videoLaunchScaleLatched;
    private readonly AcrylicToastHost _videoLaunchScaleToast = new();
    private readonly AcrylicToastHost _centerStatusToast = new();
    private readonly AcrylicToastHost _playlistPdfPageNumberToast = new();
    private readonly AcrylicToastHost _playlistTrackIndexToast = new();
    private readonly AcrylicGlassPopup _playlistVideoTimecodeHost = AcrylicGlassPopup.CreateTimecode();
    private readonly TextBlock PlaylistVideoNowEndText = new();
    private readonly TextBlock PlaylistVideoSelText = new();
    private bool _videoLaunchScaleApplying;
    /// <summary>動画起動で映像が開くまでウィンドウを出さないための待ち。</summary>
    private TaskCompletionSource<bool>? _videoLaunchShowReady;
    private DispatcherTimer? _videoLaunchPlacementSaveTimer;
    /// <summary>T でファイル名を出したあと、フェード完了後にラウドネス回避をやり直す。</summary>
    private DispatcherTimer? _playlistVideoFileNamePlaceTimer;
    /// <summary>直前にトーストした位置キー（同じ曲では再フラッシュしない）。</summary>
    private string? _playlistTrackIndexToastKey;
    private int _autoSpeakerSeenChannels = int.MinValue;
    private int _autoSpeakerSeenMask = int.MinValue;
    private TimeScrollBar TimeScroll => TimeScrollStrip.Bar;
    private WaveformView Waveform => _tileActiveView ?? PrimaryWaveform;

    public MainWindow()
    {
        InitializeComponent();
        LayerMusicChecker.AttachLaneControlsHost(LayerMusicLaneControlsHost);
        BindLayerMusicFadeBox();
        InitStatusOptionLatches();
        BindAcrylicToasts();
        ApplyRememberedVideoChrome();
        EditHistory.CommandApplying += ResetPlaybackPitchForEdit;
        LibraryBrowser.BindWaveformGlow(PlayerWaveGlowHost);
        LibraryBrowser.BindWindowVisual(PlayerVisualHost);
        // エディタもプレイヤーと同じウォッシュ。モード切替（F11／F12）を待たない。
        LibraryBrowser.UseWindowFallbackWash();
        LibraryBrowser.ApplyWallpaper(
            AppStorage.Settings.ResolvedWallpaperPath(),
            AppStorage.Settings.ResolvedWallpaperOpacity());
        LibraryBrowser.SessionActivated += LibraryBrowser_SessionActivated;
        LibraryBrowser.PlaylistSelectionChanged += (_, _) => OnLibraryPlaylistSelectionChanged();
        LibraryBrowser.SessionPlayRequested += LibraryBrowser_SessionPlayRequested;
        LibraryBrowser.BrowsePreviewPlayRequested += LibraryBrowser_BrowsePreviewPlayRequested;
        LibraryBrowser.PlaylistVisualEnded += LibraryBrowser_PlaylistVisualEnded;
        LibraryBrowser.PlaylistVisualOpened += LibraryBrowser_PlaylistVisualOpened;
        LibraryBrowser.PlaylistVisualOpenFailed += LibraryBrowser_PlaylistVisualOpenFailed;
        LibraryBrowser.PlaylistVisualStateChanged += (_, _) => SyncPlaylistVideoChromeFade();
        LibraryBrowser.VisibleColumnPresetsChanged += LibraryBrowser_VisibleColumnPresetsChanged;
        LibraryBrowser.GroupChanged += LibraryBrowser_GroupChanged;
        LibraryBrowser.FileNameColorsChanged += (_, _) =>
        {
            RefreshTabHeaders();
            RefreshPlaylistVideoFileName();
            RefreshTransportCommandsEnabled();
        };
        LibraryBrowser.SortChanged += LibraryBrowser_SortChanged;
        LibraryBrowser.ExplorerFolderChanged += LibraryBrowser_ExplorerFolderChanged;
        LibraryBrowser.SideNavFocusGained += LibraryBrowser_SideNavFocusGained;
        LibraryBrowser.ExplorerExpandedChanged += LibraryBrowser_ExplorerExpandedChanged;
        LibraryBrowser.ExplorerFolderOpened += LibraryBrowser_ExplorerFolderOpened;
        LibraryBrowser.ExplorerFoldersOpened += LibraryBrowser_ExplorerFoldersOpened;
        LibraryBrowser.ExplorerWidthChanged += LibraryBrowser_ExplorerWidthChanged;
        LibraryBrowser.FavoritesSplitChanged += LibraryBrowser_FavoritesSplitChanged;
        LibraryBrowser.ThisPcExpandedChanged += LibraryBrowser_ThisPcExpandedChanged;
        LibraryBrowser.ExplorerRootsChanged += LibraryBrowser_ExplorerRootsChanged;
        LibraryBrowser.ShuffleChanged += LibraryBrowser_ShuffleChanged;
        LibraryBrowser.AutoPlayChanged += LibraryBrowser_AutoPlayChanged;
        LibraryBrowser.AutoPlayNextChanged += LibraryBrowser_AutoPlayNextChanged;
        LibraryBrowser.AutoLoopChanged += LibraryBrowser_AutoLoopChanged;
        // 購読前に復元する。Changed が RebuildMainMenuBar → IsPlaybackActive を呼び、
        // この時点ではまだ _playTimer が無い。
        LibraryBrowser.HeaderStructureVisible = AppStorage.Settings.LibraryShowHeaderStructure;
        LibraryBrowser.HeaderStructureVisibleChanged += LibraryBrowser_HeaderStructureVisibleChanged;
        LibraryBrowser.HeaderRepairedAsCopy += LibraryBrowser_HeaderRepairedAsCopy;
        LibraryBrowser.HeaderRepairedInPlace += LibraryBrowser_HeaderRepairedInPlace;
        LibraryBrowser.CheckSelectModeChanged += LibraryBrowser_CheckSelectModeChanged;
        LibraryBrowser.ExplorerReplacePlaylistRequested += (_, _) => ReplaceLibraryFromExplorerFolder();
        LibraryBrowser.ClearPlaylistRequested += LibraryBrowser_ClearPlaylistRequested;
        LibraryBrowser.PlaylistWaveMenuRequested += (_, command) => ExecuteWaveMenu(command);
        LibraryBrowser.ResolvePlaylistWaveMenuModel = () => CaptureWaveMenuModel(CaptureMenuBarHit());
        LibraryBrowser.LibraryCatalogRebuildRequested += (_, _) => RebuildLibraryCatalog();
        LibraryBrowser.LibraryPasteRequested += (_, pane) => PasteLibraryFromMenu(pane);
        LibraryBrowser.LibraryRenameRequested += (_, pane) => RenameLibraryFromMenu(pane);
        LibraryBrowser.LibraryDeleteRequested += (_, pane) => DeleteLibraryFromMenu(pane);
        LibraryBrowser.LibraryNewFolderRequested += (_, _) => CreateExplorerFolderFromMenu();
        LibraryBrowser.ListContextMenuOpened += LibraryBrowser_ListContextMenuOpened;
        LibraryBrowser.ListContextMenuClosed += LibraryBrowser_ListContextMenuClosed;
        LibraryBrowser.SetVisibleColumnPresets(
            AppStorage.Settings.ResolvedLibraryListColumnsWave(),
            AppStorage.Settings.ResolvedLibraryListColumnsMp3(),
            AppStorage.Settings.ResolvedLibraryListColumnsMixed(),
            mixedCustomized: AppStorage.Settings.LibraryListColumnsMixed.Length > 0,
            videoColumns: AppStorage.Settings.ResolvedLibraryListColumnsVideo());
        LibraryBrowser.SetPlaylistWaveformOptions(
            AppStorage.Settings.ResolvedLibraryPlaylistWaveformSizeWave(),
            AppStorage.Settings.ResolvedLibraryPlaylistWaveformSizeMp3());
        LibraryBrowser.SetDefaultAudioFormat(AppStorage.Settings.ResolvedDefaultAudioFormat());
        LibraryBrowser.SetGroup(AppStorage.Settings.ResolvedLibraryListGroup());
        LibraryBrowser.SetSort(AppStorage.Settings.ResolvedLibraryListSort());
        MigrateLibraryFavoritesIntoRoots();
        LibraryBrowser.SetExplorerRoots(AppStorage.Settings.ResolvedLibraryExplorerRoots());
        ScheduleLibraryCatalogPrune();
        LibraryBrowser.SetExplorerExpanded(AppStorage.Settings.ResolvedLibraryExplorerExpanded());
        LibraryBrowser.SetThisPcExpanded(AppStorage.Settings.ResolvedLibraryThisPcExpanded());
        LibraryBrowser.SetExplorerFolder(AppStorage.Settings.ResolvedLibraryExplorerPath());
        LibraryBrowser.SetExplorerWidth(AppStorage.Settings.LibraryExplorerWidth);
        // 高さ比と開閉は分離。既定は開いた状態。フラグが true のときだけ畳む（ユーザーが閉じた記憶）。
        LibraryBrowser.SetFavoritesSplit(AppStorage.Settings.LibraryFavoritesSplit);
        if (AppStorage.Settings.LibraryThisPcPaneCollapsed)
        {
            LibraryBrowser.SetThisPcCollapsed(collapsed: true, moveFocus: false);
        }

        LibraryBrowser.AutoPlayEnabled = AppStorage.Settings.LibraryAutoPlay;
        LibraryBrowser.ShuffleEnabled = AppStorage.Settings.LibraryShuffle;
        LibraryBrowser.AutoPlayNextEnabled = AppStorage.Settings.LibraryAutoPlayNext;
        LibraryBrowser.AutoLoopEnabled = AppStorage.Settings.LibraryAutoLoop;
        UipiFileDrop.Attach(this, OnUipiFilesDropped);
        DeviceChangeWatch.Attach(this, () => LibraryBrowser.NotifyThisPcDeviceEnvironmentChanged());
        if (LaunchFiles.StartupHasVideo())
        {
            BeginVideoLaunchSession();
            WindowStartupLocation = WindowStartupLocation.Manual;
            WindowState = WindowState.Normal;
        }
        else if (!WindowPlacement.TryApply(this, AppStorage.Settings))
        {
            WindowPlacement.ApplyFirstLaunch(this);
        }
        _outputSettings = AppStorage.Settings.ToAudioOutputSettings();
        ApplyMeterColumnWidth(AppStorage.Settings.MeterColumnWidth);
        DarkWindowChrome.ApplyImmersiveDarkTitleBar(this);
        // 動画の関連付け起動はミニプレイヤーへ切り替えてから出す（エディタが一瞬見えないように）。
        // ファイル無しのプレイヤー起動も、出す前にプレイヤーへ切り替える。
        WindowPaintReveal.Attach(
            this,
            OnStartupRevealed,
            autoReveal: !_videoLaunchPlacement && !HoldsRevealForStartupMode());
        // 編集履歴はその他ウィンドウと同じ扱いで等倍にする（ルートの表示倍率を打ち消す）。
        HistoryOverlay.LayoutTransform = UiScaleService.CreateCounterTransform();
        ApplyStatusFieldChrome();
        UiThemeService.Changed += (_, _) =>
        {
            ApplyStatusFieldChrome();
            Dispatcher.BeginInvoke(ApplyUiColors);
        };
        UiScaleService.Changed += (_, _) => Dispatcher.BeginInvoke(OnUiScaleChanged);
        AlwaysOnTopLatch.IsLatched = AppStorage.Settings.AlwaysOnTop;
        Topmost = AppStorage.Settings.AlwaysOnTop;
        SilentSkipLatch.IsLatched = AppStorage.Settings.SilentSkip;
        AutoLoopLatch.IsLatched = AppStorage.Settings.LibraryAutoLoop;
        Mp3Gapless.Enabled = AppStorage.Settings.GaplessPlayback;
        ApplyMonitorMixFromSettings();
        ApplySilentSkipFromSettings();

        Transport.CommandInvoked += (_, command) => ExecuteTransport(command);
        StatusTimes.CurrentCommitted += (_, frame) =>
        {
            if (_bindingWorkspace)
            {
                return;
            }

            if (IsLayerMusicCheckerActive)
            {
                SeekLayerMusicToFrame(frame);
                return;
            }

            SeekFrame(frame);
            Waveform.CenterViewOnPlayhead();
        };
        StatusTimes.SelectionCommitted += (_, range) =>
        {
            if (_bindingWorkspace)
            {
                return;
            }

            if (IsLayerMusicCheckerActive)
            {
                LayerMusicChecker.SetPreviewSelection(range);
                return;
            }

            Waveform.SetSelection(range);
        };
        StatusTimes.RequestWaveformFocus += (_, _) => FocusTimeEditReturnSurface();
        StatusTimes.SelectionCopyState = () =>
        {
            var items = CaptureSelectionClipboardItems();
            return (SelectionClipboardText.CanCopy(items), HasTabSelection);
        };
        StatusTimes.CopySelectionTimeRequested += (_, pathKind) => CopySelectionTimes(pathKind);
        StatusTimes.ShowSamplesChanged += (_, _) =>
        {
            ApplyWaveformShowSamples(StatusTimes.ShowSamples);
            SyncTransportPosition();
        };
        ApplyWaveformShowSamples(StatusTimes.ShowSamples);
        ApplyEditorPositionTimecodeWidth();
        BindEditorPositionTimecodeMenu();
        UiStrings.LanguageChanged += (_, _) => Dispatcher.BeginInvoke(RefreshLocalizedText);
        HookWaveformEvents(PrimaryWaveform);
        HookCrossfadePanel();
        Transport.SetAnalysisView(Waveform.AnalysisView);
        Overview.ViewStartChanged += (_, start) =>
        {
            if (IsLayerMusicCheckerActive)
            {
                LayerMusicChecker.SetViewStartExternal(start);
                return;
            }

            Waveform.PanViewStart(start);
        };
        Overview.DragEnded += (_, _) =>
        {
            if (IsLayerMusicCheckerActive)
            {
                return;
            }

            ApplyOverviewViewToWaveform();
        };
        TimeScroll.ValueChanged += (_, _) =>
        {
            var centerLocked = IsLayerMusicCheckerActive
                ? LayerMusicChecker.CenterLocked
                : Waveform.CenterLocked && !Waveform.SeekAndSelectOnly;
            if (_syncingScroll || TimeScroll.IsRangeResizing || centerLocked)
            {
                return;
            }

            if (IsLayerMusicCheckerActive)
            {
                LayerMusicChecker.SetViewStartExternal(TimeScroll.Value);
                return;
            }

            Waveform.SetViewStartExternal(TimeScroll.Value);
        };
        TimeScroll.RangeChanged += (_, range) =>
        {
            if (IsLayerMusicCheckerActive)
            {
                LayerMusicChecker.SetVisibleRange(range.ViewStart, range.ViewSpan);
                if (LayerMusicChecker.CenterLocked)
                {
                    LayerMusicChecker.CenterViewOnPlayhead();
                }

                return;
            }

            Waveform.SetVisibleRange(range.ViewStart, range.ViewSpan);
            if (Waveform.CenterLocked && !Waveform.SeekAndSelectOnly)
            {
                Waveform.CenterViewOnPlayhead();
            }
        };
        TimeScrollStrip.AmpZoomIn += (_, _) =>
        {
            if (IsLayerMusicCheckerActive)
            {
                LayerMusicChecker.ZoomAmpIn();
            }
            else
            {
                Waveform.ZoomAmpIn();
            }
        };
        TimeScrollStrip.AmpZoomOut += (_, _) =>
        {
            if (IsLayerMusicCheckerActive)
            {
                LayerMusicChecker.ZoomAmpOut();
            }
            else
            {
                Waveform.ZoomAmpOut();
            }
        };
        TimeScrollStrip.TimeZoomIn += (_, _) =>
        {
            if (IsLayerMusicCheckerActive)
            {
                LayerMusicChecker.ZoomTimeIn(anchorPlayhead: false);
            }
            else
            {
                Waveform.ZoomTimeIn(anchorPlayhead: false);
            }
        };
        TimeScrollStrip.TimeZoomOut += (_, _) =>
        {
            if (IsLayerMusicCheckerActive)
            {
                LayerMusicChecker.ZoomTimeOut(anchorPlayhead: false);
            }
            else
            {
                Waveform.ZoomTimeOut(anchorPlayhead: false);
            }
        };
        TimeScrollStrip.ScrollLeft += (_, _) =>
        {
            if (IsLayerMusicCheckerActive)
            {
                LayerMusicChecker.PanByVisibleFraction(-TimeScrollRange.ScrollStepFraction);
            }
            else
            {
                Waveform.PanByVisibleFraction(-TimeScrollRange.ScrollStepFraction);
            }
        };
        TimeScrollStrip.ScrollRight += (_, _) =>
        {
            if (IsLayerMusicCheckerActive)
            {
                LayerMusicChecker.PanByVisibleFraction(TimeScrollRange.ScrollStepFraction);
            }
            else
            {
                Waveform.PanByVisibleFraction(TimeScrollRange.ScrollStepFraction);
            }
        };

        _player.PlaybackEnded += (_, generation) => Dispatcher.BeginInvoke(() => OnPlaybackEnded(generation));
        _player.Diagnostic += (_, message) => Dispatcher.BeginInvoke(() =>
            OwnerCenteredMessageBox.Show(this, message, UiStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Warning));
        AppStorage.Settings.EnsureSpeakerPresets();
        _outputSettings = AppStorage.Settings.ToAudioOutputSettings();
        _player.ApplyOutputSettings(_outputSettings);
        Spectrum.Player = _player;
        LoudnessMeter.Player = _player;
        MonitorToggles.Player = _player;
        Waveform.LoudnessTargetLufs = AppStorage.Settings.ResolvedLoudnessTargetLufs();
        Overview.SeekTrailSource = Waveform;
        VectorScope.Player = _player;

        // 優先度は Input が唯一安全：Render だと追従描画が入力を飢餓させ操作不能になり
        // （深い拡大のスペクトログラム追従で実際に発生）、Background だと逆に
        // マウス移動がタイマーを飢餓させ再生ヘッドがカクつく。
        // Input はマウス入力と同列 FIFO で処理されるため、どちらの飢餓も起きない。
        ApplyPlayerRoute();
        RefreshSpeakerMenu();
        _recordTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(50),
        };
        _recordTimer.Tick += (_, _) => OnRecordTimerTick();
        _playTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _playTimer.Tick += (_, _) => OnPlayTick();
        // CaptureWaveMenuModel → IsPlaybackActive が _playTimer を参照するため、タイマー生成後に組み立てる。
        EnsureMainMenuBar();
        _visualPlayheadTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _visualPlayheadTimer.Tick += (_, _) => OnVisualPlayheadTick();
        _markerDigitTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
        _markerDigitTimer.Tick += (_, _) => ResetMarkerDigitEntry();
        _markerNudgeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(TimelineNudgeRepeatDelayMs) };
        _markerNudgeTimer.Tick += (_, _) => OnMarkerNudgeTick();
        _placeRepeatTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(TimelineNudgeRepeatDelayMs) };
        _placeRepeatTimer.Tick += (_, _) => OnPlaceRepeatTick();
        _boostNudgeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(TimelineNudgeRepeatDelayMs) };
        _boostNudgeTimer.Tick += (_, _) => OnSpectrogramBoostNudgeTick();
        _seekNudgeTimer = new DispatcherTimer(LibraryPlayerMode.SeekNudgeTimerPriority)
        {
            Interval = TimeSpan.FromMilliseconds(LibraryPlayerMode.SeekNudgeRepeatDelayMs),
        };
        _seekNudgeTimer.Tick += (_, _) => OnSeekNudgeTick();
        _videoFrameStepTimer = new DispatcherTimer(LibraryPlayerMode.SeekNudgeTimerPriority)
        {
            Interval = TimeSpan.FromMilliseconds(LibraryPlayerMode.VideoFrameStepRepeatDelayMs),
        };
        _videoFrameStepTimer.Tick += (_, _) => OnVideoFrameStepTick();

        Deactivated += (_, _) =>
        {
            StopMarkerNudge();
            StopPlaceRepeat();
            StopSpectrogramBoostNudge();
            StopPlaybackShuttle();
            StopSeekNudge();
            StopVideoFrameStep();
            CloseEditHistory(commit: true);
            // 全画面の Topmost／シェル全画面を外し、他アプリを前面に出せるようにする。
            SyncShellFullscreen();
        };
        PreviewKeyDown += MainWindow_PreviewKeyDown;
        // クラスハンドラが先に Handled にしても、Alt 解放直後のテンキーを見る。
        AddHandler(PreviewKeyUpEvent, new KeyEventHandler(MainWindow_PreviewKeyUp), handledEventsToo: true);
        AttachNumpadMessageFilter();
        _mediaKeyHook = MediaKeyHook.TryStart(Dispatcher, OnGlobalMediaKey);
        PreviewMouseDown += MainWindow_PreviewMouseDown;
        PreviewMouseDoubleClick += MainWindow_PreviewMouseDoubleClick;
        PreviewMouseWheel += MainWindow_PreviewMouseWheel;
        PreviewDrop += MainWindow_Drop;
        PreviewDragOver += MainWindow_DragOver;
        Closing += MainWindow_Closing;
        Activated += (_, _) => SyncShellFullscreen();
        PreviewMouseMove += OnPlaylistVideoSimpleSeekPointerMove;
        PlaylistVideoSimpleSeek.InteractionEnded += (_, _) => OnPlaylistVideoSimpleSeekInteractionEnded();
        SizeChanged += (_, _) =>
        {
            SyncBusyGlassOverlayBounds();
            RememberVideoLaunchPlacementIfNeeded();
            SyncVideoLaunchScaleAfterUserResize();
            SyncWindowProportionalOverlayScale();
            SchedulePlaylistVideoFileNamePlacement();
            // 全画面に加え、F9／F10 等のレイアウト枠も移動・リサイズで覚える。
            if (_activeLayoutSlot is not null || IsFullscreenMaximizeMode(_waveformMaximizeMode))
            {
                PersistCurrentWindowPlacement();
            }
        };
        LocationChanged += (_, _) =>
        {
            RememberVideoLaunchPlacementIfNeeded();
            // Acrylic Popup（タイムコード等）は親窓移動に自動追従しない。
            AcrylicGlassPopup.RefreshOpenPlacements();
            if (_activeLayoutSlot is not null || IsFullscreenMaximizeMode(_waveformMaximizeMode))
            {
                PersistCurrentWindowPlacement();
            }
        };
        VideoLaunchAspectResize.Attach(this, TryGetVideoLaunchAspectConstraints);
        Closed += (_, _) =>
        {
            ActivationClassBeacon.Stop();
            EditHistory.CommandApplying -= ResetPlaybackPitchForEdit;
            StopMeterRendering();
            _meterReleaseTimer?.Stop();
            _playTimer.Stop();
            _visualPlayheadTimer.Stop();
            _recordTimer.Stop();
            _recorder.Dispose();
            _waapiPollTimer.Stop();
            StopMarkerNudge();
            StopPlaceRepeat();
            StopSpectrogramBoostNudge();
            StopPlaybackShuttle();
            StopSeekNudge();
            StopVideoFrameStep();
            ResetMarkerDigitEntry();
            // 本再生中に閉じると OverrideCursor が残るのを防ぐ。
            Mouse.OverrideCursor = null;
            // Closing で既に破棄済みでも安全（冪等）。
            DisposeAllWaveforms();
            _player.Dispose();
        };

        BindWorkspace(null);
        PlaceWaapiToggle();
        ApplyLibraryWashChrome(true);
        InitializeWaapi();
        InitializeVolumeCurveBar();
        InitializePitchCurveBar();
        RefreshLocalizedText();
        // 表示前にフルスクリーンへ入れる。出したあとに最大化を外すと作業領域のままタスクバーが残る。
        // タブ復元があるときは復元後に EnterStartupMode（クローク中）。無いときだけここで入れる。
        if (!LaunchFiles.StartupHasVideo() && !HasRestorableOpenDocuments())
        {
            EnterStartupMode();
        }
        MgaSonicAnvil.SingleInstance.StartWatch(() =>
            Dispatcher.BeginInvoke(ActivateFromOtherInstance, DispatcherPriority.Send));
        ActivationClassBeacon.Start(this);
    }

    private void ActivateFromOtherInstance()
    {
        if (_closing)
        {
            // 終了中の窓は出さない。パスはキューに残し、引き継いだプロセスが読む。
            SingleInstance.NotifyActivated();
            return;
        }

        var canReveal = LaunchFiles.ShouldRevealOnExternalActivation(_startupRestoreCompleted);
        if (canReveal)
        {
            if (Opacity < 1 || WindowPaintReveal.IsPending(this))
            {
                WindowPaintReveal.Reveal(this);
            }

            ForegroundActivation.BringToFront(this);
        }

        SingleInstance.NotifyActivated();
        var pending = SingleInstance.TakePendingPaths();
        if (pending.Length == 0)
        {
            return;
        }

        if (!_didRestoreLastDocument)
        {
            LaunchFiles.SetStartup(MergeLaunchPaths(LaunchFiles.TakeStartup(), pending));
            return;
        }

        if (!_startupRestoreCompleted)
        {
            AppendPendingLaunchPaths(pending);
            return;
        }

        OpenLaunchPaths(pending);
    }

    private void OnStartupRevealed()
    {
        // クローク中（動画起動の遅延表示）は前面化しない。Reveal 後に行う。
        if (LaunchFiles.HasStartup && !WindowPaintReveal.IsPending(this))
        {
            ForegroundActivation.BringToFront(this);
        }

        // 動画起動はクロークのままミニプレイヤーへ先に入れる（アイドル待ちのあいだもエディタを残さない）。
        if (_videoLaunchPlacement && LaunchFiles.HasStartup)
        {
            var peek = LaunchFiles.PeekStartup();
            if (LaunchFiles.ContainsVideo(peek))
            {
                EnterLibraryPlayerIfLaunchHasMp3(peek);
                UpdateLayout();
            }
        }
        else if (HoldsRevealForStartupMode() && !HasRestorableOpenDocuments())
        {
            // タブ無し: クローク中に起動モードへ入れてから出す。
            EnterStartupMode();
            UpdateLayout();
            Dispatcher.BeginInvoke(
                () => Dispatcher.BeginInvoke(RevealStartupMode, DispatcherPriority.ContextIdle),
                DispatcherPriority.Render);
        }

        // タブ復元ありはクロークのまま Restore → 起動モード → Reveal。
        // 動画起動は映像が開くまでクロークを維持する。
        Dispatcher.BeginInvoke(RestoreLastDocumentAfterReveal, DispatcherPriority.ApplicationIdle);
        Dispatcher.BeginInvoke(() => _ = StartWaapiAsync(), DispatcherPriority.ApplicationIdle);
        // 初回右クリックの ContextMenu テンプレ展開をアイドル中に済ませる。
        Dispatcher.BeginInvoke(() => ContextMenuWarmup.Run(this), DispatcherPriority.ApplicationIdle);
        _ = CheckForAppUpdateAsync();
    }

    private async void RestoreLastDocumentAfterReveal()
    {
        var startedLaunchPlayback = false;
        try
        {
            var launch = MergeLaunchPaths(LaunchFiles.TakeStartup(), SingleInstance.TakePendingPaths());
            var videoLaunch = LaunchFiles.ContainsVideo(launch);
            if (videoLaunch)
            {
                BeginVideoLaunchSession();
                _videoLaunchShowReady = new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                EnterLibraryPlayerIfLaunchHasMp3(launch);
                UpdateLayout();
                // 前回ドキュメントを戻すとエディタが一瞬見えるので、関連付け動画起動ではスキップする。
                _didRestoreLastDocument = true;
                // DWM クローク中は Opacity を戻して MediaElement を描けるようにする（画面には出ない）。
                if (Opacity < 1)
                {
                    Opacity = 1;
                }

                if (launch.Length > 0)
                {
                    await OpenLaunchPathsAsync(launch, awaitPlaybackStart: true).ConfigureAwait(true);
                    startedLaunchPlayback = IsLibraryMaximized;
                    await DrainPendingLaunchPathsDuringStartupAsync(startedLaunchPlayback)
                        .ConfigureAwait(true);
                    var ready = _videoLaunchShowReady.Task;
                    var finished = await Task.WhenAny(ready, Task.Delay(3_000)).ConfigureAwait(true);
                    if (finished == ready)
                    {
                        await Dispatcher.InvokeAsync(static () => { }, DispatcherPriority.Render);
                    }
                }

                _videoLaunchShowReady = null;
                NotifySettingsRecreatedIfNeeded();
                UpdateLayout();
                if (WindowPaintReveal.IsPending(this))
                {
                    WindowPaintReveal.Reveal(this);
                    ForegroundActivation.BringToFront(this);
                }

                return;
            }

            var launchSlot = AppStorage.Settings.ResolvedLaunchMode();
            var arglessStartup = launch.Length == 0;
            var playerLaunch = arglessStartup && WindowLayoutPreset.IsPlayerLayoutSlot(launchSlot);
            var editorLaunch = arglessStartup && !WindowLayoutPreset.IsPlayerLayoutSlot(launchSlot);

            // プレイヤー起動: 復元中はプラグイン実体を作らない（モード適用は復元のあと）。
            // 未保存が無いタブは遅延スタブで戻し、フル PCM は再生／エディタ進入まで読まない。
            // 未保存があるときはエディタ起動と同じフル復元（波形を出す）。
            // ※モードを先に入れるとプレイリスト未同期のまま復元され、タブが欠ける。
            var restoredDocs = DocumentSessionStore.ResolveOpenDocuments(AppStorage.Settings);
            var deferPlayerRestore = DocumentSessionStore.ShouldDeferStartupRestoreForPlayer(
                playerLaunch,
                restoredDocs);
            if (deferPlayerRestore)
            {
                _startupPlayerVstBypass = true;
                _startupPlayerDeferredRestore = true;
            }
            else if (playerLaunch)
            {
                _startupDeferVstSync = true;
            }

            // エディタ起動: 復元中の自動 Sync を抑え、表示後にすりガラスで載せる。
            if (editorLaunch)
            {
                _startupDeferVstSync = true;
            }

            try
            {
                await TryRestoreLastDocumentAsync().ConfigureAwait(true);
            }
            finally
            {
                _startupPlayerDeferredRestore = false;
            }
            EnterLibraryPlayerIfLaunchHasMp3(launch);
            var enteredStartupMode = false;
            if (launch.Length > 0)
            {
                _startupPlayerVstBypass = false;
                _startupDeferVstSync = false;
                await OpenLaunchPathsAsync(launch, awaitPlaybackStart: true).ConfigureAwait(true);
                startedLaunchPlayback = IsLibraryMaximized;
                await DrainPendingLaunchPathsDuringStartupAsync(startedLaunchPlayback)
                    .ConfigureAwait(true);
            }
            else
            {
                // 引数なし: クローク中に起動モードを載せてから出す。
                // 未保存タブがあるとき F9/F10 へ入れると保存確認が必要。クローク中の
                // ShowDialog は操作不能になるので、プレイヤー起動モードは後回しにする。
                var dirtyRestored = false;
                foreach (var session in _sessions)
                {
                    if (session.Document.IsDirty)
                    {
                        dirtyRestored = true;
                        break;
                    }
                }

                if (playerLaunch && dirtyRestored)
                {
                    // クローク中の保存確認を避けるため F9／F10 は入らず、エディタと同じ波形付きで出す。
                    ApplyLayoutPreset(WindowLayoutSlot.F12, forceReapply: true);
                    _startupPlayerVstBypass = false;
                    enteredStartupMode = true;
                    launchSlot = WindowLayoutSlot.F12;
                }
                else
                {
                    EnterStartupMode();
                    _startupPlayerVstBypass = false;
                    enteredStartupMode = true;
                }
            }

            NotifySettingsRecreatedIfNeeded();
            UpdateLayout();
            Waveform.Refresh();
            Overview.InvalidateVisual();
            // プラグイン読み込みより先にメイン窓を出す。
            if (WindowPaintReveal.IsPending(this))
            {
                if (IsWaveformMaximized)
                {
                    RefreshWaveformFullscreenFrame();
                }

                WindowPaintReveal.Reveal(this);
                ForegroundActivation.BringToFront(this);
                SyncShellFullscreen();
            }

            // F9–F12 ショートカットと同じく、起動モード名トーストを出す。
            if (enteredStartupMode)
            {
                _editorEnterToastEpochBaseline = _layoutModeToastEpoch;
                ShowLayoutModeToast(launchSlot);
                var dirtyForVst = false;
                if (playerLaunch)
                {
                    foreach (var session in _sessions)
                    {
                        if (session.Document.IsDirty)
                        {
                            dirtyForVst = true;
                            break;
                        }
                    }
                }

                if (editorLaunch || dirtyForVst)
                {
                    await WaitForLayoutModeToastToSettleAsync().ConfigureAwait(true);
                    await LoadStartupVstInsertsWithBusyGlassAsync().ConfigureAwait(true);
                }
            }
        }
        finally
        {
            _startupRestoreCompleted = true;
            var tail = SingleInstance.TakePendingPaths();
            if (tail.Length > 0)
            {
                AppendPendingLaunchPaths(tail);
            }

            if (_pendingLaunchPaths.Count > 0 && !_launchDrainInProgress)
            {
                _ = DrainLaunchPathsAsync(startedLaunchPlayback);
            }
        }
    }

    /// <summary>エディタ起動時のプラグイン実体ロード（プレイヤー→エディタと同じすりガラス）。</summary>
    private async Task LoadStartupVstInsertsWithBusyGlassAsync()
    {
        try
        {
            var needsLoad = StartupHasVstInsertsToLoad();
            if (!needsLoad)
            {
                _startupDeferVstSync = false;
                SyncVstInsertEngine();
                return;
            }

            // defer 解除より先に busy を立てる（Load 内）。隙間の fire-and-forget Sync を防ぐ。
            _startupDeferVstSync = false;
            await LoadVstInsertsWithDeferredBusyGlassAsync().ConfigureAwait(true);
        }
        finally
        {
            _startupDeferVstSync = false;
        }
    }

    private void SignalVideoLaunchShowReady() =>
        _videoLaunchShowReady?.TrySetResult(true);

    private void NotifySettingsRecreatedIfNeeded()
    {
        var reset = AppStorage.SettingsReset;
        if (reset is SettingsFileReset.None)
        {
            return;
        }

        AppStorage.AcknowledgeSettingsReset();
        var text = reset == SettingsFileReset.Outdated
            ? UiStrings.SettingsFileRecreatedOutdated
            : UiStrings.SettingsFileRecreatedInvalid;
        OwnerCenteredMessageBox.Show(
            this,
            text,
            UiStrings.AppName,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void BindWorkspace(DocumentSession? session)
    {
        SyncPlayerMeterFade();
        if (session is not null
            && (session.Document.IsDeferredLoad
                || (!IsLibraryMaximized && session.Document.IsStreamPlayback)))
        {
            BindSingleWorkspace(session);
            // プレイヤー起動復元中はフル展開しない（EnterStartupMode 後の再生／ストリームに任せる）。
            if (!_startupPlayerDeferredRestore)
            {
                _ = EnsureLibrarySessionLoadedAsync(session);
            }

            return;
        }

        if (IsLibraryMaximized)
        {
            BindSingleWorkspace(session);
            return;
        }

        if (_tileMode)
        {
            if (session is null)
            {
                ExitWaveformTileMode(bindPrimary: false);
                BindSingleWorkspace(null);
                return;
            }

            if (_sessions.Count < 2)
            {
                ExitWaveformTileMode(bindPrimary: false);
                BindSingleWorkspace(session);
                return;
            }

            if (TryBindTiledWorkspace(session, resetInteraction: true))
            {
                TryApplyAutoSpeaker();
                return;
            }

            // タイル表示中に新規タブなどを足した直後はペインがまだ無い。
            // タブバーだけ更新して return するとタイルに載らないので、欠けているペインを組み立てる。
            _activeSession = session;
            RebuildTabBar();
            NotifyWaveformSessionsChanged();
            TryApplyAutoSpeaker();
            return;
        }

        BindSingleWorkspace(session);
    }

    private void BindSingleWorkspace(DocumentSession? session)
    {
        _bindingWorkspace = true;
        try
        {
            var sessionChanged = !ReferenceEquals(_activeSession, session);
            if (sessionChanged)
            {
                CancelCrossfadeEditMode();
            }

            ResetWorkspaceInteraction();
            _activeSession = session;
            if (IsLibraryMaximized && sessionChanged)
            {
                Waveform.ClearPlayerScratchAll();
            }

            Waveform.Document = _document;
            Overview.Document = _document;
            if (IsLibraryMaximized)
            {
                SyncPlayerScratchEnabled();
            }
            if (_recording && _recordSession is not null && ReferenceEquals(session, _recordSession))
            {
                Waveform.SetLiveRecording(true);
            }
            ApplyChannelSolo();
            if (session is not null)
            {
                if (IsLibraryMaximized)
                {
                    Waveform.SetAnalysisView(WaveformAnalysisView.Waveform);
                    Waveform.ResetTimeZoom();
                    Waveform.ResetAmpZoom();
                    Waveform.PlayheadFrame = 0;
                    Waveform.LoopEnabled = session.LoopEnabled;
                }
                else
                {
                    if (session.AnalysisView is { } mode)
                    {
                        Waveform.SetAnalysisView(mode);
                    }

                    Waveform.ApplyPersistedView(
                        session.TimeZoom,
                        session.AmpZoom,
                        session.ViewStart,
                        session.PlayheadFrame);
                    Waveform.RestoreSelectedMarkers(session.SelectedMarkerFrames);
                    Waveform.LoopEnabled = session.LoopEnabled;
                }

                Overview.SetSelectedMarkerFrames(Waveform.SelectedMarkerFrames);
                SyncOverviewPlayhead();
                Transport.SetAnalysisView(Waveform.AnalysisView);
            }
            else
            {
                Overview.SetSelectedMarkerFrames(null);
                Waveform.LoopEnabled = true;
                // 表示対象が無いのにスペクトログラム／ラウドネスだけ残ると空の解析モードになる。
                Waveform.ExitAnalysisView();
                Transport.SetAnalysisView(WaveformAnalysisView.Waveform);
                SyncOverviewPlayhead();
            }

            Transport.SetPlaying(false);
            RefreshTransportCommandsEnabled();
            ExtinguishMeter();
            SyncMonitorLayout();
            // F3 は全レーンのミックスを出す。後追いの再バインドで 1 ファイル計測へ戻さない。
            if (!IsLayerMusicCheckerActive)
            {
                LoudnessMeter.Document = IsLibraryMaximized ? null : _document;
                LoudnessMeter.ResetLive();
            }
            if (IsLibraryMaximized)
            {
                CancelFileNameEdit();
            }
            else
            {
                // 4／6 連打ではタブを作り直さずヘッダだけ更新（RefreshTitle → RefreshTabHeaders）。
                SyncTabBar();
            }

            RefreshTitle();
            SyncViewChrome();
            RefreshStatus();
            RefreshHistoryStrip();
            TryApplyAutoSpeaker();
            SyncRangeClicks();
            SyncVstInsertEngine();
        }
        finally
        {
            _bindingWorkspace = false;
        }
    }

    private void ResetWorkspaceInteraction()
    {
        StatusTimes.CancelEdit();
        Overview.CancelDrag();
        if (Waveform.IsScrubbing)
        {
            Waveform.CancelScrub();
        }

        if (LayerMusicChecker.IsScrubbing)
        {
            LayerMusicChecker.CancelScrub();
        }

        _player.Stop();
        _playTimer.Stop();
        if (!LibraryPlayerMode.PreservesVisualPlayheadOnBind(IsLibraryMaximized))
        {
            _visualPlayheadTimer.Stop();
            StopMeterRendering();
        }

        CloseFadeCurvePicker();
        CloseFormatConvertPicker();
        CloseVolumeGainPicker();
        CloseTimeStretchPicker();
        CloseInsertSilencePicker();
        CloseEditHistory(commit: true);
        _resumeAfterScrub = false;
        StopMarkerNudge();
        StopSpectrogramBoostNudge();
        StopPlaybackShuttle();
        StopSeekNudge();
        StopVideoFrameStep();
        ResetMarkerDigitEntry();
        ClearSeekTrails();
    }

    private void ClearSeekTrails()
    {
        ForEachWaveform(view =>
        {
            view.ExitPlayheadFrame = -1;
            view.SetTrailRecording(false);
        });
        LayerMusicChecker.SetTrailRecording(false, 0);
        Overview.InvalidateVisual();
    }

    private void RefreshLocalizedText()
    {
        AlwaysOnTopLatch.LatchLabel = UiStrings.LabelAlwaysOnTop;
        AlwaysOnTopLatch.FitToLabel();
        SilentSkipLatch.LatchLabel = UiStrings.LabelSilentSkip;
        SilentSkipLatch.FitToLabel();
        AutoLoopLatch.LatchLabel = UiStrings.LabelLibraryAutoLoop;
        AutoLoopLatch.FitToLabel();
        CenterLockLatch.LatchLabel = UiStrings.LabelCenterLock;
        CenterLockLatch.FitToLabel();
        MarkerClickLatch.LatchLabel = UiStrings.LabelMarkerClick;
        MarkerClickLatch.FitToLabel();
        ApplyStatusOptionLatchToolTips();
        TransportToolTip.Attach(TabNew, UiStrings.TooltipNew);
        StatusTimes.ApplyLocalizedText();
        TimeScrollStrip.ApplyLocalizedText();
        Transport.ApplyLocalizedText();
        Transport.SetMaximizeMode(_waveformMaximizeMode, _activeLayoutSlot);
        RefreshCrossfadeLocalizedText();
        SpeakerMenuIcon.ApplyLocalizedText();
        RefreshSpeakerMenu();
        if (_waapiToggle is not null)
        {
            _waapiToggle.InvalidateVisual();
        }

        ForEachWaveform(view => view.ApplyLocalizedText());
        WaapiBar.ApplyLocalizedText();
        RefreshWaapiStatusDisplay();
        HistoryOverlay.ApplyLocalizedText();
        if (HistoryOpen)
        {
            RefreshHistoryOverlay();
        }
        else
        {
            RefreshHistoryStrip();
        }

        RefreshStatus();
        LevelMeter.InvalidateVisual();
        LoudnessMeter.ApplyLocalizedText();
        MonitorToggles.ApplyLocalizedText();
        VstInsertRack.ApplyTheme();
        _colorDevPanel?.ApplyLocalizedText();
        _tabTimeTable?.ApplyLocalizedText();
        LibraryBrowser.ApplyLocalizedText();
        ApplyEditorHeaderDetailSideLocalizedText();
        RebuildMainMenuBar();
    }

    private void RefreshTitle()
    {
        Title = AppVersion.FormTitleWithFile(_document?.SourcePath);
        RefreshTabHeaders();
    }

    private void SyncViewChrome()
    {
        if (_syncingChrome)
        {
            return;
        }

        _syncingChrome = true;
        try
        {
            if (IsLayerMusicCheckerActive)
            {
                var frames = Math.Max(0, _layerMixer.TimelineFrames);
                if (!TimeScroll.IsRangeResizing)
                {
                    _syncingScroll = true;
                    TimeScroll.Sync(
                        LayerMusicChecker.ViewStart,
                        LayerMusicChecker.ViewSpanFrames,
                        frames);
                    _syncingScroll = false;
                }

                SyncLayerMusicOverviewView();
            }
            else
            {
                var frames = _document?.FrameCount ?? 0;
                if (!TimeScroll.IsRangeResizing)
                {
                    _syncingScroll = true;
                    TimeScroll.Sync(Waveform.ViewStart, Waveform.ViewSpanFrames, frames);
                    _syncingScroll = false;
                }

                Overview.SetView(Waveform.ViewStart, Waveform.ViewSpanFrames);
            }

            // テープスクラブ中は _playTimer を止め、音声ヘッド追従が SyncTransport する。
            // ここで再同期すると ViewChanged のたびに連続コールになる。

            if (!_playTimer.IsEnabled
                && !(_player.IsScrubbing && _player.UsesTapeScrub))
            {

                SyncTransportPosition();
            }
        }
        finally
        {
            _syncingChrome = false;
        }
    }

    private void RefreshStatus()
    {
        StatusMeta.Inlines.Clear();
        if (_openStatusText is not null)
        {
            StatusMeta.Inlines.Add(new Run(_openStatusText)
            {
                Foreground = WpfControlHelpers.FrozenBrush(Theme.Get("StatusBarDetailForeBrush")),
            });
            StatusOpenProgress.Visibility = Visibility.Visible;
            StatusOpenProgress.Value = _openStatusRatio;
            RefreshStatusPluginLatency();
            RefreshExportEnabled();
            RefreshTitle();
            return;
        }

        StatusOpenProgress.Visibility = Visibility.Collapsed;
        StatusOpenProgress.Value = 0;
        if (_document is null)
        {
            RefreshStatusPluginLatency();
            RefreshExportEnabled();
            SyncTransportPosition(0);
            RefreshTitle();
            return;
        }

        var normal = WpfControlHelpers.FrozenBrush(Theme.Get("StatusBarDetailForeBrush"));
        var edited = WpfControlHelpers.FrozenBrush(Theme.Get("StatusBarErrorDetailForeBrush"));
        var mismatch = WpfControlHelpers.FrozenBrush(
            Theme.Get(LibraryPlayerMode.FormatMismatchForeBrushKey));

        // 冒頭: 複数選択中は「Selected n / m」（位置は動かないので省略）。
        // 単一選択時だけ「位置 / 全体 Files」（プレイヤーは表示順）。
        var fileCount = IsLibraryMaximized ? DisplayedPlaylistCount() : _sessions.Count;
        var statusSelection = ResolveStatusSelectionSessions();
        if (statusSelection.Length >= 2)
        {
            var selectionLabel = LibraryPlayerMode.FormatStatusSelectionCount(
                statusSelection.Length,
                fileCount);
            if (selectionLabel is not null)
            {
                AppendStatusRun(selectionLabel, normal);
            }
        }
        else if (fileCount >= 2)
        {
            var index = IsLibraryMaximized
                ? DisplayedPlaylistIndex(_activeSession)
                : _activeSession is null ? -1 : _sessions.IndexOf(_activeSession);
            var position = index < 0 ? 0 : index + 1;
            AppendStatusRun(
                LibraryPlayerMode.FormatStatusFileCount(position, fileCount),
                normal);
        }

        if (statusSelection.Length >= 2)
        {
            AppendStatusSelectionUnion(statusSelection, normal, mismatch);
        }
        else
        {
            AppendStatusActiveDocument(normal, edited, mismatch);
        }

        RefreshStatusPluginLatency();

        RefreshExportEnabled();
        SyncTransportPosition();
        RefreshTitle();
    }

    /// <summary>
    /// センターロック左。エディタで処理中の挿入プラグインがあるとき PDC を ms 表示。
    /// プレイヤー／バイパス中は隠す。
    /// </summary>
    private void RefreshStatusPluginLatency()
    {
        if (!IsVstInsertUiEnabled()
            || _player.VstInserts.PlayerBypass
            || _activeSession is null
            || !_activeSession.VstInserts.HasProcessableSlot)
        {
            StatusPluginLatency.Visibility = Visibility.Collapsed;
            StatusPluginLatency.Text = string.Empty;
            return;
        }

        var frames = _player.VstInserts.RefreshActiveLatency();
        var rate = _player.OutputSampleRate;
        if (rate < 1000)
        {
            rate = _document?.SampleRate ?? 48000;
        }

        StatusPluginLatency.Text = UiStrings.FormatPluginLatency(frames, rate);
        StatusPluginLatency.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// ステータスの複数選択対象。プレイヤーはプレイリスト選択、エディタはタブ選択。
    /// 2 件未満なら空（アクティブ 1 件表示へ）。
    /// </summary>
    private DocumentSession[] ResolveStatusSelectionSessions()
    {
        if (IsLibraryMaximized)
        {
            var selected = LibraryBrowser.SelectedSessions;
            return selected.Length >= 2 ? selected : [];
        }

        return HasMultipleTabSelection ? SelectedTabsInOrder() : [];
    }

    private void AppendStatusActiveDocument(Brush normal, Brush edited, Brush mismatch)
    {
        var document = _document;
        if (document is null)
        {
            return;
        }

        // 遅延読込のプレースホルダ（48kHz/1ch）や動画ダミーをステータスに出さない。
        AudioTagProbe.Ensure(document);
        LibraryPlaylistDocuments.ResolveDisplayAudioFormat(
            document,
            out var rate,
            out var bits,
            out var channels);
        // プレースホルダ／タグ表示中は「編集中」色にしない（Committed はダミーのまま）。
        var compareCommitted = !document.IsDeferredLoad
            && !LibraryPlaylistDocuments.IsVideo(document);
        var defaults = AppStorage.Settings.ResolvedDefaultAudioFormat();
        var kind = LibraryPlayerMode.FormatStatusSourceKind(document.SourceKind);
        var estimateRate = rate;
        if (_formatSizePreview is { } preview)
        {
            switch (preview.Kind)
            {
                case FormatConvertKind.SampleRate when FormatConvert.IsValidSampleRate(preview.Value):
                    rate = preview.Value;
                    // ヘッダのみ変更はフレーム数が変わらないので、容量見積もりは現行レートのまま。
                    estimateRate = preview.HeaderOnly
                        ? document.SampleRate
                        : preview.Value;
                    break;
                case FormatConvertKind.BitDepth when FormatConvert.IsValidBitDepth(preview.Value):
                    bits = preview.Value;
                    break;
                case FormatConvertKind.Channels
                    when preview.Value is >= 1 and <= ChannelLayout.MaxChannels:
                    channels = preview.Value;
                    break;
            }
        }

        var estimatedBytes = document.EstimateFileBytesFor(
            estimateRate > 0 ? estimateRate : document.SampleRate,
            bits > 0 ? bits : document.BitsPerSample,
            channels > 0 ? channels : document.Channels);
        var sizeEdited = estimatedBytes != document.CommittedFileBytes;

        if (rate > 0)
        {
            AppendStatusFormatRun(
                UiStrings.FormatSampleRate(rate),
                compareCommitted && rate != document.CommittedSampleRate,
                LibraryPlayerMode.HighlightsFormatValue(rate, defaults.SampleRate),
                normal,
                edited,
                mismatch);
        }

        if (bits > 0)
        {
            AppendStatusFormatRun(
                UiStrings.FormatBitDepth(bits),
                compareCommitted && bits != document.CommittedBitsPerSample,
                LibraryPlayerMode.HighlightsFormatValue(bits, defaults.BitsPerSample),
                normal,
                edited,
                mismatch);
        }

        if (channels > 0)
        {
            AppendStatusFormatRun(
                UiStrings.FormatChannels(channels),
                compareCommitted && channels != document.CommittedChannels,
                LibraryPlayerMode.HighlightsFormatValue(channels, defaults.Channels),
                normal,
                edited,
                mismatch);
        }

        AppendStatusRun(kind, normal);
        if (document.SourceKind is AudioFileKind.Mp3 or AudioFileKind.M4a)
        {
            var bitRate = UiStrings.FormatBitRate(document.CompressedBitRateKbps);
            if (bitRate.Length > 0)
            {
                AppendStatusRun(bitRate, normal);
            }
        }

        AppendStatusRun(
            UiStrings.FormatFileBytes(sizeEdited ? estimatedBytes : document.FileBytes),
            sizeEdited ? edited : normal);
    }

    /// <summary>
    /// 複数選択時のステータス。レート／ビット／ch／種別／ビットレートは和集合、容量は合計。
    /// </summary>
    private void AppendStatusSelectionUnion(
        IReadOnlyList<DocumentSession> sessions,
        Brush normal,
        Brush mismatch)
    {
        var rates = new List<int>(sessions.Count);
        var bits = new List<int>(sessions.Count);
        var channels = new List<int>(sessions.Count);
        var kinds = new List<string>(sessions.Count);
        var bitRates = new List<string>(sessions.Count);
        var byteValues = new long[sessions.Count];
        for (var i = 0; i < sessions.Count; i++)
        {
            var document = sessions[i].Document;
            // 遅延のままの 48kHz/1ch と、再生済みの実フォーマットが混ざるのを防ぐ。
            AudioTagProbe.Ensure(document);
            LibraryPlaylistDocuments.ResolveDisplayAudioFormat(
                document,
                out var rate,
                out var depth,
                out var ch);
            if (AudioCodec.IsPlausibleAudioSampleRate(rate))
            {
                rates.Add(rate);
            }

            if (depth > 0)
            {
                bits.Add(depth);
            }

            if (ch > 0)
            {
                channels.Add(ch);
            }

            kinds.Add(LibraryPlayerMode.FormatStatusSourceKind(document.SourceKind));
            byteValues[i] = document.FileBytes;
            if (document.SourceKind is AudioFileKind.Mp3 or AudioFileKind.M4a)
            {
                var bitRate = UiStrings.FormatBitRate(document.CompressedBitRateKbps);
                if (bitRate.Length > 0)
                {
                    bitRates.Add(bitRate);
                }
            }
        }

        var defaults = AppStorage.Settings.ResolvedDefaultAudioFormat();
        AppendStatusUnionRun(
            LibraryPlayerMode.FormatStatusUnionSorted(rates, UiStrings.FormatSampleRate),
            LibraryPlayerMode.HighlightsAnyFormatValue(rates, defaults.SampleRate),
            normal,
            mismatch);
        AppendStatusUnionRun(
            LibraryPlayerMode.FormatStatusUnionSorted(bits, UiStrings.FormatBitDepth),
            LibraryPlayerMode.HighlightsAnyFormatValue(bits, defaults.BitsPerSample),
            normal,
            mismatch);
        AppendStatusUnionRun(
            LibraryPlayerMode.FormatStatusUnionSorted(channels, UiStrings.FormatChannels),
            LibraryPlayerMode.HighlightsAnyFormatValue(channels, defaults.Channels),
            normal,
            mismatch);
        AppendStatusUnionRun(
            LibraryPlayerMode.FormatStatusUnion(kinds),
            mismatch: false,
            normal,
            mismatch);
        AppendStatusUnionRun(
            LibraryPlayerMode.FormatStatusUnion(bitRates),
            mismatch: false,
            normal,
            mismatch);
        AppendStatusRun(
            LibraryPlayerMode.FormatStatusTotalFileBytes(
                LibraryPlayerMode.SumStatusFileBytes(byteValues)),
            normal);
    }

    private void AppendStatusUnionRun(string text, bool mismatch, Brush normal, Brush mismatchBrush)
    {
        if (text.Length == 0)
        {
            return;
        }

        AppendStatusRun(text, mismatch ? mismatchBrush : normal);
    }

    /// <summary>
    /// フォーマット項目の色。未保存の編集（赤）を優先し、次に既定フォーマット相違（オレンジ）。
    /// </summary>
    private void AppendStatusFormatRun(
        string text,
        bool edited,
        bool mismatch,
        Brush normal,
        Brush editedBrush,
        Brush mismatchBrush) =>
        AppendStatusRun(
            text,
            edited ? editedBrush : mismatch ? mismatchBrush : normal);

    private void AppendStatusRun(string text, Brush foreground)
    {
        if (StatusMeta.Inlines.Count > 0)
        {
            StatusMeta.Inlines.Add(new Run(" "));
        }

        StatusMeta.Inlines.Add(new Run(text)
        {
            Foreground = foreground,
        });
    }
    private void ApplyWaveformShowSamples(bool showSamples)
    {
        PrimaryWaveform.ShowSamples = showSamples;
        ForEachWaveform(view => view.ShowSamples = showSamples);
    }

    private void SyncTransportPosition(long? frame = null)
    {
        if (IsLayerMusicCheckerActive)
        {
            return;
        }

        if (_document is null)
        {
            // 遅延 ViewChanged が古い PlayheadFrame を sampleRate=0 で載せないよう、常に空表示へ戻す。
            StatusTimes.SetState(0, WaveSelection.Empty, 0, 0, hasDocument: false);
            // ビッグタイムコードはフェードアウト中も数字を残し、Collapse 完了時に消す。
            if (EditorPositionTimecodeHost.Visibility != Visibility.Visible)
            {
                EditorPositionTimecode.Clear();
            }

            PlaylistVideoNowEndText.Text = "00:00.00 / 00:00.00";
            PlaylistVideoSelText.Visibility = Visibility.Collapsed;
            return;
        }

        var now = frame ?? Waveform.PlayheadFrame;

        StatusTimes.SetState(
            now,
            _document.Selection,
            _document.FrameCount,
            _document.SampleRate,
            hasDocument: true);
        EditorPositionTimecode.SetDisplay(
            UiStrings.FormatStatusTime(now, _document.SampleRate, StatusTimes.ShowSamples));
        RefreshPlaylistVideoTimecode(
            now,
            _document.Selection,
            _document.FrameCount,
            _document.SampleRate);
    }

    private void ApplyEditorPositionTimecodeWidth()
    {
        var ratio = DesignMetrics.EditorPositionTimecodeWidthRatio;
        var side = Math.Max(0, (1d - ratio) * 0.5);
        EditorPositionSlot.ColumnDefinitions[0].Width = new GridLength(side, GridUnitType.Star);
        EditorPositionSlot.ColumnDefinitions[1].Width = new GridLength(ratio, GridUnitType.Star);
        EditorPositionSlot.ColumnDefinitions[2].Width = new GridLength(side, GridUnitType.Star);
    }

    private void BindEditorPositionTimecodeMenu()
    {
        var menu = new ContextMenu();
        var timeItem = new MenuItem { IsCheckable = true };
        var sampleItem = new MenuItem { IsCheckable = true };
        timeItem.Click += (_, _) => StatusTimes.SetShowSamples(false);
        sampleItem.Click += (_, _) => StatusTimes.SetShowSamples(true);
        menu.Items.Add(timeItem);
        menu.Items.Add(sampleItem);
        menu.Opened += (_, _) =>
        {
            timeItem.Header = UiStrings.MenuShowTime;
            sampleItem.Header = UiStrings.MenuShowSamples;
            timeItem.IsChecked = !StatusTimes.ShowSamples;
            sampleItem.IsChecked = StatusTimes.ShowSamples;
        };
        menu.Closed += (_, _) => RestoreDefaultContentFocusAfterOverlay();
        EditorPositionTimecodeHost.ContextMenu = menu;
        EditorPositionTimecode.ContextMenu = menu;
        EditorPositionTimecode.SetDisplay("00:00.000");
    }

    private void SyncEditorPositionTimecodeVisibility() => SyncEditorChromeFade();

    private void RefreshPlaylistVideoTimecode(
        long nowFrame,
        WaveSelection selection,
        long endFrame,
        int sampleRate)
    {
        // 分：秒はそのまま、小数点以下だけフレーム（既定 30 fps。ステータスバーの ms 表示とは別）。
        var fps = LibraryPlayerMode.VideoTimecodeFramesPerSecond;
        var now = UiStrings.FormatTimecodeWithFrames(nowFrame, sampleRate, fps);
        var end = UiStrings.FormatTimecodeWithFrames(endFrame, sampleRate, fps);
        PlaylistVideoNowEndText.Text = now + " / " + end;
        if (!PlaylistVideoSimpleSeek.IsDragging)
        {
            PlaylistVideoSimpleSeek.Ratio = LibraryPlayerMode.SeekRatioAtFrame(nowFrame, endFrame);
        }
        if (selection.IsEmpty)
        {
            PlaylistVideoSelText.Visibility = Visibility.Collapsed;
            return;
        }

        var selStart = UiStrings.FormatTimecodeWithFrames(selection.StartFrame, sampleRate, fps);
        var selEnd = UiStrings.FormatTimecodeWithFrames(selection.EndFrame, sampleRate, fps);
        PlaylistVideoSelText.Text = selStart + " / " + selEnd;
        PlaylistVideoSelText.Visibility = Visibility.Visible;
    }

    private void ApplyOverviewViewToWaveform()
    {
        Waveform.SetViewStartExternal(Overview.ViewStart);
        Waveform.CommitPannedView();
    }

    private WaveSelection ActiveRange()
    {
        if (IsLayerMusicCheckerActive)
        {
            var timeline = Math.Max(0, _layerMixer.TimelineFrames);
            if (timeline <= 0)
            {
                return WaveSelection.Empty;
            }

            var selection = LayerMusicChecker.PreviewSelection.Clamp(timeline);
            return selection.IsEmpty ? new WaveSelection(0, timeline) : selection;
        }

        if (_document is null)
        {
            return WaveSelection.Empty;
        }

        return _document.Selection.IsEmpty
            ? new WaveSelection(0, _document.FrameCount)
            : _document.Selection;
    }

    private bool DeletesWholeFile(WaveSelection range) =>
        _document is not null
        && range.StartFrame <= 0
        && range.EndFrame >= _document.FrameCount
        && !ChannelSamples.IsScoped(EditMask(), _document.Channels);

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_exitAfterFlush)
        {
            return;
        }

        // Ctrl+F5 カタログ温め中は CTS を止め、終了を通す（すりガラスだけが IsUiBusy のとき
        // Ctrl+Q が無視される経路）。本処理の Format／Export 等の busy は従来どおり拒否。
        if (_libraryCatalogWarmupBusy)
        {
            _libraryCatalogWarmupCts?.Cancel();
        }

        if (IsUiBusy && !_libraryCatalogWarmupBusy)
        {
            e.Cancel = true;
            return;
        }

        e.Cancel = true;
        _closing = true;

        // 終了が重いときでも「即消えた」ように見せる。VST Dispose・録音確定・配置保存より先に
        // トースト／子窓／本体を画面から外す（たまに遅延して見える経路の主因だった）。
        HideAllAcrylicOverlays();
        HideTransientWindowsForExit();
        HideFromTaskAndFocus();

        // 終了中はメディアキーをほかのアプリへ返す。
        _mediaKeyHook?.Dispose();
        _mediaKeyHook = null;
        WindowPlacement.SetShellFullscreen(this, false);
        SingleInstance.MarkExiting();
        // 未保存の録音 WAV 書き出しより先に実音を止める。保存を先にすると長く鳴り続ける。
        _player.BeginShutdownFlush();
        // 録音確定は画面を消したあと（長い take でも窓が残らないように）。
        StopRecording();
        if (_videoLaunchPlacement && IsLibraryMaximized && !_playlistVideoFullscreen)
        {
            WindowPlacement.CaptureVideoLaunchPosition(this, AppStorage.Settings);
        }
        else if (IsWaveformMaximized)
        {
            if (!IsLayerMusicCheckerActive)
            {
                WindowPlacement.Capture(this, AppStorage.Settings, CurrentPlacementKind());
            }

            WindowPlacement.Capture(
                _boundsBeforeWaveformMax,
                _windowStateBeforeWaveformMax == WindowState.Maximized,
                AppStorage.Settings);
        }
        else
        {
            PersistCurrentWindowPlacement();
        }

        // 表示は既に消してある。ここで本当に閉じ／プラグインを破棄する。
        CloseToolWindowsForExit();
        try
        {
            CloseAllVstEditorsForAppExit();
        }
        catch
        {
        }

        StopMeterRendering();
        VectorScope.StopTicks();
        Spectrum.StopTicks();
        MonitorToggles.StopTicks();
        _playTimer.Stop();
        _visualPlayheadTimer.Stop();
        StopMarkerNudge();
        StopSpectrogramBoostNudge();
        StopPlaybackShuttle();
        StopSeekNudge();
        StopVideoFrameStep();
        _ = FinishExitAfterFlushAsync();
    }

    /// <summary>終了時に DWM Acrylic のトースト／タイムコード Popup を即閉じる。</summary>
    private void HideAllAcrylicOverlays()
    {
        _centerStatusToast.Hide(instant: true);
        _videoLaunchScaleToast.Hide(instant: true);
        _playlistPdfPageNumberToast.Hide(instant: true);
        _playlistTrackIndexToast.Hide(instant: true);
        _playlistVideoTimecodeHost.IsOpen = false;
        LibraryBrowser.HideAcrylicToasts();
    }

    /// <summary>
    /// 本体終了時に開いているツール窓をまとめて閉じる。
    /// クロスフェード／無音・ヒット検出／色設定／設定 など Owner 付き子。
    /// </summary>
    private void CloseToolWindowsForExit()
    {
        try
        {
            CancelCrossfadeEditMode();
            if (_crossfadeWindow is not null)
            {
                _crossfadeWindow.ForceCloseFromHost();
                _crossfadeWindow = null;
            }
        }
        catch
        {
            // 終了処理は止めない。
        }

        try
        {
            if (_colorDevPanel is not null)
            {
                _colorDevPanel.Close();
                _colorDevPanel = null;
            }
        }
        catch
        {
        }

        // OwnedWindows: 無音検出・ヒット検出・AudioSettings などのモーダル／子。
        Window[] owned;
        try
        {
            owned = OwnedWindows.OfType<Window>().ToArray();
        }
        catch
        {
            return;
        }

        foreach (var child in owned)
        {
            try
            {
                if (ReferenceEquals(child, this))
                {
                    continue;
                }

                child.Close();
            }
            catch
            {
            }
        }
    }

    /// <summary>
    /// 終了時、本体より先に残るトースト以外の一時窓を即画面外へ。
    /// Dispose／Close は後段の <see cref="CloseToolWindowsForExit"/> 等に任せる。
    /// </summary>
    private void HideTransientWindowsForExit()
    {
        try
        {
            if (_crossfadeWindow is not null)
            {
                CloakAndHideWindow(_crossfadeWindow);
            }
        }
        catch
        {
        }

        try
        {
            if (_colorDevPanel is not null)
            {
                CloakAndHideWindow(_colorDevPanel);
            }
        }
        catch
        {
        }

        Window[] owned;
        try
        {
            owned = OwnedWindows.OfType<Window>().ToArray();
        }
        catch
        {
            owned = [];
        }

        foreach (var child in owned)
        {
            if (ReferenceEquals(child, this))
            {
                continue;
            }

            try
            {
                CloakAndHideWindow(child);
            }
            catch
            {
            }
        }

        try
        {
            HideAllVstEditorsVisuallyForExit();
        }
        catch
        {
        }
    }

    private static void CloakAndHideWindow(Window window)
    {
        DarkWindowChrome.TrySetCloaked(window, true);
        try
        {
            window.ShowInTaskbar = false;
        }
        catch
        {
        }

        try
        {
            if (window.IsVisible)
            {
                window.Hide();
            }
        }
        catch
        {
        }
    }

    private void HideFromTaskAndFocus()
    {
        // DWM クロークは WPF Hide の合成待ちより先に画面から外す。
        DarkWindowChrome.TrySetCloaked(this, true);
        ShowInTaskbar = false;
        try
        {
            Hide();
        }
        catch
        {
        }

        // Hide より先に Topmost を外すと、最前面解除が一瞬見えてしまう。
        Topmost = false;
    }

    private async Task FinishExitAfterFlushAsync()
    {
        try
        {
            // Hide を描画してからセッション保存。洗い流しは Closing で開始済み。
            await Dispatcher.InvokeAsync(static () => { }, DispatcherPriority.Render);
            RememberDocumentState();
            AppStorage.Settings.ApplyAudioOutput(_outputSettings);
            AppStorage.Settings.MeterColumnWidth = _meterColumnPreferred;
            PersistWaapiSettings();
            AppStorage.Save();
        }
        catch
        {
            // 保存失敗でもプロセスは終える。
        }

        SingleInstance.ReleaseForHandoff();
        try
        {
            await _player.DisposeAsync().ConfigureAwait(true);
        }
        catch
        {
            // 破棄失敗でもプロセスは終える。
        }

        DisposeAllWaveforms();
        _exitAfterFlush = true;
        Close();
    }

    /// <summary>
    /// ファイル／フォルダのドロップ。F10 / F11 / F12 / 通常表示を問わず同じ。
    /// </summary>
    /// <summary>
    /// 管理者起動時など OLE が拒否されても、WM_DROPFILES 経由で来るドロップ。
    /// </summary>
    private void OnUipiFilesDropped(string[] paths)
    {
        if (paths.Length == 0 || IsUiBusy)
        {
            return;
        }

        // WndProc からでも UI スレッドで処理する。
        Dispatcher.BeginInvoke(() =>
        {
            if (IsUiBusy)
            {
                return;
            }

            var screen = GetCursorScreenPoint();
            if (IsLibraryMaximized)
            {
                if (LibraryBrowser.IsScreenPointOverExplorer(screen)
                    || LibraryBrowser.IsScreenPointOverThisPc(screen))
                {
                    // このPC帯への外部ドロップもライブラリールートへ登録。
                    LibraryBrowser.AddExplorerRootPaths(paths);
                    return;
                }
            }

            if (!IsLibraryMaximized)
            {
                OpenPaths(paths);
                return;
            }

            LibraryPlayerMode.ResolvePlaylistFolderDrop(
                DragDropKeyStates.None,
                Keyboard.Modifiers,
                out var clearPlaylist,
                out var recursive);
            OpenPaths(
                paths,
                folderRecursive: recursive,
                clearLibraryPlaylist: clearPlaylist,
                libraryPlay: clearPlaylist && LibraryBrowser.AutoPlayEnabled);
        });
    }

    private static Point GetCursorScreenPoint()
    {
        GetCursorPos(out var p);
        return new Point(p.X, p.Y);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    private void MainWindow_DragOver(object sender, DragEventArgs e)
    {
        if (IsUiBusy)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        // ツリー: ルート並び替え／エクスプローラーからのフォルダ登録。
        // Preview で Effects を付けないと禁止カーソルのままになる。
        // Explorer は同ドライブ等で Move のみ許可することがあり、Copy 固定だと禁止になる。
        if (IsLibraryMaximized && LibraryBrowser.IsPointerOverExplorer(e))
        {
            if (LibraryBrowser.TryAcceptExplorerRootReorder(e))
            {
                return;
            }

            e.Effects = CanAcceptDroppedFolders(e)
                ? PickDropEffect(e.AllowedEffects)
                : DragDropEffects.None;
            e.Handled = true;
            return;
        }

        if (IsLibraryMaximized
            && e.OriginalSource is System.Windows.DependencyObject favoritesOrigin
            && LibraryBrowser.IsFavoritesOrigin(favoritesOrigin))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
            return;
        }

        e.Effects = CanAcceptDroppedAudio(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void MainWindow_Drop(object sender, DragEventArgs e)
    {
        if (IsUiBusy)
        {
            e.Handled = true;
            return;
        }

        // ツリー: 並び替え、または外部フォルダのルート登録。プレイリストへは足さない。
        if (IsLibraryMaximized && LibraryBrowser.IsPointerOverExplorer(e))
        {
            if (LibraryBrowser.TryDropExplorerRootReorder(e))
            {
                return;
            }

            e.Handled = true;
            if (TryGetDroppedFolders(e, out var folders))
            {
                LibraryBrowser.AddExplorerRootPaths(folders);
            }

            return;
        }

        // お気に入りへのドロップは登録だけ。プレイリストへは足さない。
        if (IsLibraryMaximized
            && e.OriginalSource is System.Windows.DependencyObject favoritesOrigin
            && LibraryBrowser.IsFavoritesOrigin(favoritesOrigin))
        {
            return;
        }

        if (TryGetDroppedAudio(e, out var paths, out var clearPlaylist, out var recursive))
        {
            if (IsLibraryMaximized)
            {
                OpenPaths(
                    paths,
                    folderRecursive: false,
                    clearLibraryPlaylist: clearPlaylist,
                    libraryPlay: clearPlaylist && LibraryBrowser.AutoPlayEnabled);
            }
            else
            {
                OpenPaths(paths);
            }
        }
    }

    private bool CanAcceptDroppedAudio(DragEventArgs e)
    {
        if (!TryReadDroppedPaths(e, out var files))
        {
            return false;
        }

        return IsLibraryMaximized
            ? AudioCodec.CanAcceptPlayerDrop(files)
            : AudioCodec.CanAcceptDrop(files);
    }

    /// <summary>
    /// 登録は複製ではないが、DnD 効果は Copy / Move / Link のどれかがあれば受ける。
    /// </summary>
    private static DragDropEffects PickDropEffect(DragDropEffects allowed)
    {
        if ((allowed & DragDropEffects.Copy) != 0)
        {
            return DragDropEffects.Copy;
        }

        if ((allowed & DragDropEffects.Move) != 0)
        {
            return DragDropEffects.Move;
        }

        if ((allowed & DragDropEffects.Link) != 0)
        {
            return DragDropEffects.Link;
        }

        return DragDropEffects.None;
    }

    private static bool CanAcceptDroppedFolders(DragEventArgs e)
    {
        // DragOver 中の GetData は失敗することがある。FileDrop があれば一旦許可し、Drop でフォルダだけ取る。
        try
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                return true;
            }

            // シェルが FileDrop 以外で渡す場合。
            foreach (var format in e.Data.GetFormats(autoConvert: true))
            {
                if (format.Contains("FileName", StringComparison.OrdinalIgnoreCase)
                    || format.Contains("FileDrop", StringComparison.OrdinalIgnoreCase)
                    || format.Contains("FileGroupDescriptor", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool TryGetDroppedFolders(DragEventArgs e, out string[] folders)
    {
        folders = [];
        if (!TryReadDroppedPaths(e, out var files))
        {
            return false;
        }

        folders = LibraryExplorerPaths.ExistingFolders(files);
        return folders.Length > 0;
    }

    private bool TryGetDroppedAudio(
        DragEventArgs e,
        out string[] paths,
        out bool clearPlaylist,
        out bool recursive)
    {
        paths = [];
        clearPlaylist = true;
        recursive = false;
        if (!TryReadDroppedPaths(e, out var files))
        {
            return false;
        }

        if (IsLibraryMaximized)
        {
            LibraryPlayerMode.ResolvePlaylistFolderDrop(
                e.KeyStates,
                Keyboard.Modifiers,
                out clearPlaylist,
                out recursive);
            // 展開済みパスを返すので、OpenPaths 側の再帰は不要。
            paths = AudioCodec.CollectPlayerOpenable(files, recursive);
        }
        else
        {
            paths = AudioCodec.CollectOpenable(files);
        }

        return paths.Length > 0;
    }

    private static bool TryReadDroppedPaths(DragEventArgs e, out string[] files)
    {
        files = [];
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)
            || e.Data.GetData(DataFormats.FileDrop) is not string[] dropped
            || dropped.Length == 0)
        {
            return false;
        }

        files = dropped;
        return true;
    }

    private void MeterColumnSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        PersistMeterColumnWidth();
    }

    private void ApplyMeterColumnWidth(double preferred)
    {
        _meterColumnPreferred = DesignMetrics.ClampMeterColumnWidth(preferred);
        // F8／F9 ミニマムではメーター列を空けたままにしない（Bind / SyncMonitorLayout で幅が戻るのを防ぐ）。
        // F9 だけメーター列を畳む。F8 動画ミニはアナライザを出す。
        if (_libraryMinimalChrome && !_videoLaunchPlacement)
        {
            CollapseMeterColumnWidth();
            return;
        }

        // 旧 F11（プリセット無し Waveform）は列を畳む前提で幅計算をスキップ。
        // プリセット F11 はメーターあり Waveform 全画面なので、ここで倍率付き幅を当てる。
        if (_waveformMaximizeMode == WaveformMaximizeMode.Waveform
            && ActiveLayoutPresetOrNull() is null)
        {
            return;
        }

        // レイアウトで列オフのときは幅を戻さない（SyncMonitorLayout がプレイリスト幅を潰すのを防ぐ）。
        if (!IsMeterColumnEnabledByLayout())
        {
            CollapseMeterColumnWidth();
            return;
        }

        var channels = _document?.Channels ?? 2;
        var max = LevelMeterSurroundLayout.FilledColumnWidth(channels);
        var width = Math.Min(_meterColumnPreferred, max);
        var scale = AnalyzerLayoutScale;
        var (colMin, colMax, colWidth) = LibraryPlayerMode.VideoMiniMeterColumnWidths(width, max, scale);
        MeterColumnDef.MinWidth = colMin;
        MeterColumnDef.MaxWidth = colMax;
        MeterColumnDef.Width = new GridLength(colWidth);
        var canResize = max > DesignMetrics.LevelMeterWidth + 0.5;
        MeterColumnSplitter.IsEnabled = canResize;
        MeterColumnSplitter.Cursor = canResize ? Cursors.SizeWE : Cursors.Arrow;
    }

    private double ReadMeterColumnWidth()
    {
        var raw = MeterColumnDef.ActualWidth > 0
            ? MeterColumnDef.ActualWidth
            : MeterColumnDef.Width.Value;
        var scale = AnalyzerLayoutScale;
        if (Math.Abs(scale - 1d) > 0.0001)
        {
            raw /= scale;
        }

        return DesignMetrics.ClampMeterColumnWidth(raw, _document?.Channels ?? 2);
    }

    private void PersistMeterColumnWidth()
    {
        if (_waveformMaximizeMode == WaveformMaximizeMode.Waveform)
        {
            return;
        }

        // F8／F9 中はメーター列幅を触らない（空のデッドスペースになる）。
        if (_libraryMinimalChrome)
        {
            return;
        }

        ApplyMeterColumnWidth(ReadMeterColumnWidth());
        AppStorage.Settings.MeterColumnWidth = _meterColumnPreferred;
        AppStorage.Save();
    }

    /// <summary>メニューと同じ DWM Acrylic オーバーレイを PlaybackScene 基準で配置する。</summary>
    private void BindAcrylicToasts()
    {
        _centerStatusToast.PlacementTarget = PlaybackScene;
        _centerStatusToast.CustomPopupPlacementCallback = PlaceCenterToast;

        _videoLaunchScaleToast.PlacementTarget = PlaybackScene;
        _videoLaunchScaleToast.CustomPopupPlacementCallback = PlaceCenterToast;

        _playlistPdfPageNumberToast.PlacementTarget = PlaybackScene;
        _playlistPdfPageNumberToast.CustomPopupPlacementCallback = PlacePdfPageNumberToast;

        _playlistTrackIndexToast.PlacementTarget = PlaybackScene;
        _playlistTrackIndexToast.CustomPopupPlacementCallback = PlaceTrackIndexToast;

        BindPlaylistVideoTimecodeHost();
    }

    private void BindPlaylistVideoTimecodeHost()
    {
        PlaylistVideoNowEndText.Height = DesignMetrics.PlaylistVideoTimecodeLineHeight;
        PlaylistVideoNowEndText.FontFamily = new System.Windows.Media.FontFamily("Consolas");
        PlaylistVideoNowEndText.FontSize = DesignMetrics.PlaylistVideoTimecodeFontSize;
        PlaylistVideoNowEndText.FontWeight = FontWeights.Normal;
        PlaylistVideoNowEndText.TextAlignment = TextAlignment.Center;
        PlaylistVideoNowEndText.TextWrapping = TextWrapping.NoWrap;
        PlaylistVideoNowEndText.SetResourceReference(
            System.Windows.Controls.TextBlock.ForegroundProperty,
            "PrimaryForeBrush");
        PlaylistVideoNowEndText.Text = "00:00.00 / 00:00.00";

        PlaylistVideoSelText.Height = DesignMetrics.PlaylistVideoTimecodeLineHeight;
        PlaylistVideoSelText.Margin = new Thickness(0, DesignMetrics.PlaylistVideoTimecodeLineGap, 0, 0);
        PlaylistVideoSelText.FontFamily = new System.Windows.Media.FontFamily("Consolas");
        PlaylistVideoSelText.FontSize = DesignMetrics.PlaylistVideoTimecodeFontSize;
        PlaylistVideoSelText.FontWeight = FontWeights.Normal;
        PlaylistVideoSelText.TextAlignment = TextAlignment.Center;
        PlaylistVideoSelText.TextWrapping = TextWrapping.NoWrap;
        PlaylistVideoSelText.Visibility = Visibility.Collapsed;
        PlaylistVideoSelText.SetResourceReference(
            System.Windows.Controls.TextBlock.ForegroundProperty,
            "PrimaryForeBrush");
        PlaylistVideoSelText.Text = "00:00.00 / 00:00.00";

        _playlistVideoTimecodeHost.Padding = DesignMetrics.PlaylistVideoTimecodePadding;
        _playlistVideoTimecodeHost.Content = new StackPanel
        {
            Children =
            {
                PlaylistVideoNowEndText,
                PlaylistVideoSelText,
            },
        };
        _playlistVideoTimecodeHost.PlacementTarget = PlaybackScene;
        _playlistVideoTimecodeHost.CustomPopupPlacementCallback = PlaceVideoTimecode;
    }

    private static System.Windows.Controls.Primitives.CustomPopupPlacement[] PlaceCenterToast(
        Size popupSize,
        Size targetSize,
        Point offset)
    {
        var x = (targetSize.Width - popupSize.Width) / 2;
        var y = (targetSize.Height - popupSize.Height) / 2;
        return
        [
            new System.Windows.Controls.Primitives.CustomPopupPlacement(
                new Point(x, y),
                System.Windows.Controls.Primitives.PopupPrimaryAxis.None),
        ];
    }

    private static System.Windows.Controls.Primitives.CustomPopupPlacement[] PlaceVideoTimecode(
        Size popupSize,
        Size targetSize,
        Point offset)
    {
        var margin = DesignMetrics.PlaylistVideoTimecodeMargin;
        var x = (targetSize.Width - popupSize.Width) / 2;
        var y = margin.Top;
        return
        [
            new System.Windows.Controls.Primitives.CustomPopupPlacement(
                new Point(x, y),
                System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal),
        ];
    }

    private static System.Windows.Controls.Primitives.CustomPopupPlacement[] PlacePdfPageNumberToast(
        Size popupSize,
        Size targetSize,
        Point offset)
    {
        var margin = DesignMetrics.PlaylistPdfPageNumberMargin;
        var x = (targetSize.Width - popupSize.Width) / 2;
        var y = targetSize.Height - popupSize.Height - margin.Bottom;
        return
        [
            new System.Windows.Controls.Primitives.CustomPopupPlacement(
                new Point(x, y),
                System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal),
        ];
    }

    private static System.Windows.Controls.Primitives.CustomPopupPlacement[] PlaceTrackIndexToast(
        Size popupSize,
        Size targetSize,
        Point offset)
    {
        var margin = DesignMetrics.PlaylistTrackIndexMargin;
        var x = margin.Left;
        var y = targetSize.Height - popupSize.Height - margin.Bottom;
        return
        [
            new System.Windows.Controls.Primitives.CustomPopupPlacement(
                new Point(x, y),
                System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal),
        ];
    }

    private void InitStatusOptionLatches()
    {
        foreach (var latch in new[]
                 {
                     CenterLockLatch,
                     MarkerClickLatch,
                     SilentSkipLatch,
                     AutoLoopLatch,
                     AlwaysOnTopLatch,
                 })
        {
            latch.UseLatchToggleTheme = true;
            latch.FitToLabel();
        }

        ApplyStatusOptionLatchToolTips();
        SyncEditorOnlyStatusLatches();
    }

    private void SetOptionLatchWashThrough(bool wash)
    {
        foreach (var latch in new[]
                 {
                     CenterLockLatch,
                     MarkerClickLatch,
                     SilentSkipLatch,
                     AutoLoopLatch,
                     AlwaysOnTopLatch,
                 })
        {
            latch.WashThrough = wash;
            latch.RefreshAppearance();
        }

        WaapiBar.SetOptionLatchWashThrough(wash);
        LibraryBrowser.SetOptionLatchWashThrough(wash);
    }

    private void ApplyStatusOptionLatchToolTips()
    {
        TransportToolTip.Attach(CenterLockLatch, UiStrings.TipOptionCenterLock);
        TransportToolTip.Attach(MarkerClickLatch, UiStrings.TipOptionMarkerClick);
        TransportToolTip.Attach(SilentSkipLatch, UiStrings.TipOptionSilentSkip);
        TransportToolTip.Attach(AutoLoopLatch, UiStrings.TipLibraryAutoLoop);
        TransportToolTip.Attach(AlwaysOnTopLatch, UiStrings.TipOptionAlwaysOnTop);
    }

    /// <summary>センターロック／マーカークリックはエディタと F3。プレイヤーではステータスから隠す。</summary>
    private void SyncEditorOnlyStatusLatches()
    {
        var show = LibraryPlayerMode.ShowsEditorOnlyStatusLatches(IsLibraryMaximized);
        var visibility = show ? Visibility.Visible : Visibility.Collapsed;
        CenterLockLatch.Visibility = visibility;
        MarkerClickLatch.Visibility = visibility;
        CenterLockLatch.IsEnabled = show;
        MarkerClickLatch.IsEnabled = show;
        var locked = IsLayerMusicCheckerActive
            ? LayerMusicChecker.CenterLocked
            : Waveform.CenterLocked;
        CenterLockLatch.IsLatched = locked;
        MarkerClickLatch.IsLatched = _rangeClickEnabled;
        CenterLockLatch.RefreshAppearance();
        MarkerClickLatch.RefreshAppearance();
        var layerMusic = IsLayerMusicCheckerActive;
        SilentSkipLatch.IsEnabled = !layerMusic;
        SilentSkipLatch.IsLatched = layerMusic ? false : AppStorage.Settings.SilentSkip;
        SilentSkipLatch.RefreshAppearance();
        Transport.SetSilentSkip(!layerMusic && SilentSkipLatch.IsLatched);
        Transport.SetCenterLock(show && locked);
    }

    private void CenterLockLatch_Click(object sender, RoutedEventArgs e)
    {
        if (IsLibraryMaximized)
        {
            SyncEditorOnlyStatusLatches();
            return;
        }

        ToggleCenterLock();
    }

    private void MarkerClickLatch_Click(object sender, RoutedEventArgs e)
    {
        if (IsLibraryMaximized)
        {
            SyncEditorOnlyStatusLatches();
            return;
        }

        ToggleRangeClick();
    }

    private void AlwaysOnTopLatch_Click(object sender, RoutedEventArgs e)
    {
        AlwaysOnTopLatch.IsLatched = !AlwaysOnTopLatch.IsLatched;
        ApplyAlwaysOnTopFromLatch(showToast: IsLoaded);
    }

    private void SilentSkipLatch_Click(object sender, RoutedEventArgs e)
    {
        if (IsLayerMusicCheckerActive
            && BlocksLayerMusicTransport(TransportCommand.SilentSkip))
        {
            SyncEditorOnlyStatusLatches();
            return;
        }

        SilentSkipLatch.IsLatched = !SilentSkipLatch.IsLatched;
        ApplySilentSkipFromLatch(showToast: IsLoaded);
    }

    private void AutoLoopLatch_Click(object sender, RoutedEventArgs e)
    {
        AutoLoopLatch.IsLatched = !AutoLoopLatch.IsLatched;
        if (!IsLoaded)
        {
            return;
        }

        if (LibraryBrowser.AutoLoopEnabled != AutoLoopLatch.IsLatched)
        {
            LibraryBrowser.AutoLoopEnabled = AutoLoopLatch.IsLatched;
        }
    }

    private void ApplyAlwaysOnTopFromLatch(bool showToast)
    {
        var enabled = AlwaysOnTopLatch.IsLatched;
        ApplyWindowTopmost();
        Transport.SetAlwaysOnTop(enabled);
        if (!showToast)
        {
            return;
        }

        AppStorage.Settings.AlwaysOnTop = enabled;
        AppStorage.Save();
        ShowOptionToggleToast(UiStrings.LabelAlwaysOnTop, enabled);
    }

    private void ApplySilentSkipFromLatch(bool showToast)
    {
        ApplySilentSkipFromSettings();
        Transport.SetSilentSkip(SilentSkipLatch.IsLatched);
        if (!showToast)
        {
            return;
        }

        var enabled = SilentSkipLatch.IsLatched;
        AppStorage.Settings.SilentSkip = enabled;
        AppStorage.Save();
        ShowOptionToggleToast(UiStrings.LabelSilentSkip, enabled);
    }

    /// <summary>ショートカット／メニューから Always on Top を反転する。</summary>
    private void ToggleAlwaysOnTopLatch()
    {
        AlwaysOnTopLatch.IsLatched = !AlwaysOnTopLatch.IsLatched;
        ApplyAlwaysOnTopFromLatch(showToast: IsLoaded);
    }

    /// <summary>ショートカット／メニューから Silent Skip を反転する。</summary>
    private void ToggleSilentSkipLatch()
    {
        if (IsLayerMusicCheckerActive
            && BlocksLayerMusicTransport(TransportCommand.SilentSkip))
        {
            return;
        }

        SilentSkipLatch.IsLatched = !SilentSkipLatch.IsLatched;
        ApplySilentSkipFromLatch(showToast: IsLoaded);
    }

    private void ApplyMonitorMixFromSettings()
    {
        var settings = AppStorage.Settings;
        _player.SetMonitorDimDb(settings.ResolvedMonitorDimDb());
        _player.SetMonitorLowCutHz(settings.ResolvedMonitorLowCutHz());
        MonitorToggles.ApplyLocalizedText();
    }

    private void ApplySilentSkipFromSettings()
    {
        var enabled = SilentSkipLatch.IsLatched
            && !IsLayerMusicCheckerActive
            && !LibraryPlayerMode.IgnoresSilentSkipForVideo(
                IsLibraryMaximized,
                LibraryBrowser.PlaylistVisualIsVideo);
        var thresholdDb = AppStorage.Settings.ResolvedSilentSkipThresholdDb();
        _player.SetSilentSkip(enabled, thresholdDb);
        _recorder.SetSilentSkip(
            enabled,
            thresholdDb,
            AppStorage.Settings.ResolvedSilentSkipRecordPadMs());
    }

    private async Task CheckForAppUpdateAsync()
    {
        try
        {
            var update = await GitHubUpdateChecker.TryGetNewerReleaseAsync().ConfigureAwait(true);
            if (_closing || update is null)
            {
                return;
            }

            var remoteSemVer = update.Value.RemoteSemVer;
            var skipped = AppVersion.NormalizeTag(AppStorage.Settings.SkippedUpdateVersion);
            if (skipped.Length > 0
                && string.Equals(skipped, remoteSemVer, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var answer = OwnerCenteredMessageBox.Show(
                this,
                UiStrings.DialogUpdateAvailableBody(
                    AppVersion.Current,
                    remoteSemVer,
                    update.Value.IsPrerelease),
                UiStrings.DialogUpdateAvailableTitle,
                MessageBoxButton.OKCancel,
                MessageBoxImage.Information,
                MessageBoxResult.OK);

            if (answer == MessageBoxResult.OK)
            {
                try
                {
                    Process.Start(
                        new ProcessStartInfo(update.Value.ReleaseUrl)
                        {
                            UseShellExecute = true,
                        });
                }
                catch (Exception ex)
                {
                    OwnerCenteredMessageBox.Show(
                        this,
                        ex.Message,
                        UiStrings.DialogOpenGithubFailed,
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
            else
            {
                AppStorage.Settings.SkippedUpdateVersion = remoteSemVer;
                AppStorage.Save();
            }
        }
        catch
        {
            // オフライン・API 制限などは起動を妨げない。
        }
    }

    private static void TryOpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // ブラウザ起動失敗は無視する。
        }
    }
}
