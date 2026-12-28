using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.Editing;
using IoPath = System.IO.Path;

namespace MgaSonicAnvil.UI;

internal partial class LayerMusicCheckerView : UserControl
{
    private readonly SlotChrome[] _slots = new SlotChrome[LayerMusicMixer.MaxSlots];
    private readonly DispatcherTimer _fadeTimer;
    private readonly float?[] _fadeEffectiveSec = new float?[LayerMusicMixer.MaxSlots];
    private readonly float[] _fadeFrom = new float[LayerMusicMixer.MaxSlots];
    private readonly float[] _fadeTo = new float[LayerMusicMixer.MaxSlots];
    private readonly DateTime[] _fadeStartUtc = new DateTime[LayerMusicMixer.MaxSlots];
    private readonly bool[] _fadeActive = new bool[LayerMusicMixer.MaxSlots];
    private readonly DateTime[] _fadeToastHoldUntilUtc = new DateTime[LayerMusicMixer.MaxSlots];
    private readonly DispatcherTimer _fadeToastHoldTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(50),
    };
    private LayerMusicTimeLane? _timeLane;
    private Grid? _seekHost;
    private LayerMusicSpanOverlay? _spanOverlay;
    private readonly SeekPlaybackTrail _seekTrail;
    private long _seekTrailFrame = -1;
    private const double MouseGuideMoveEpsilonPx = 0.5;
    private readonly Rectangle _mouseGuideBar = new();
    private readonly TranslateTransform _mouseGuideTransform = new();
    private double? _pointerX;
    private double _appliedGuideX = double.NaN;
    private bool _guideOverSelection;
    private Brush? _mouseGuideBrush;
    private Brush? _mouseGuideOnSelectionBrush;
    private Grid? _laneHost;
    private Panel? _laneControlsHost;
    private LayerMusicMixer? _mixer;
    private bool _suppressVol;
    private int _volFocusSlot;
    private bool _laneSeeking;
    private bool _laneSelecting;
    private bool _scrubbing;
    private Grid? _scrubHost;
    private Cursor? _scrubHostIdleCursor;
    private double _centerScrubX;
    private long _scrubPointerFrame;
    private long _laneAnchorFrame;
    private double _laneDragStartX;
    private WaveSelection _pointerDownSelection = WaveSelection.Empty;
    private int _fadeSeconds = 10;
    private double _playRatio;
    private double _viewStart;
    private double _timeZoom = 1;
    private double _ampZoom = 1;
    private bool _centerLocked;
    private readonly LayerMusicScratchCues _scratch = new();
    private bool _pendingSelectionPrerollJump;
    private const int DragThresholdPx = 3;
    /// <summary>MIN（フェーダー 0）と同じ波形の濃さ。ミュート／ソロ外もここへ揃える。</summary>
    internal const double WaveMinOpacity = 0.22;
    private const double WaveMaxOpacity = 1;
    private readonly TimelineSelectionModel _markerSelection = new();
    private readonly HashSet<WaveSelection> _selectedRegions = [];
    private bool _markerDragging;
    private bool _markerDragMoved;
    private Point _markerDragStart;
    private long _markerDragPrimaryOrigin;
    private long[] _markerDragOrigins = [];
    private MarkerSnapshot[] _markerDragBefore = [];
    private WaveSelection _loopDragBefore = WaveSelection.Empty;
    private bool _loopDragStart;
    private bool _loopDragEnd;
    private long _markerDragLastDelta;
    private CrossfadeEditState? _crossfadeDraft;
    private WaveformView.CrossfadeDragPart _crossfadeDrag;
    private bool _crossfadeDragMoved;
    private bool _crossfadeDraftChangeDebounce;
    private readonly DispatcherTimer _crossfadeWaveDebounceTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(500),
    };

    public LayerMusicCheckerView()
    {
        InitializeComponent();
        _seekTrail = new SeekPlaybackTrail(
            () => _mixer?.SampleRate ?? 0,
            () => TimelineFrames,
            () => SeekPlaybackTrailPaint.FadeMs(
                _spanOverlay?.ActualWidth ?? 0,
                _mixer is { SampleRate: > 0 } mixer ? ViewSpanFrames / mixer.SampleRate : 0));
        Focusable = true;
        FocusVisualStyle = null;
        BuildSlots();
        _fadeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _fadeTimer.Tick += (_, _) => TickFades();
        _fadeToastHoldTimer.Tick += (_, _) => TickFadeToastHolds();
        _crossfadeWaveDebounceTimer.Tick += (_, _) => OnCrossfadeWaveDebounceTick();
    }

    /// <summary>
    /// 大きなタイムコード右の帯へレーン操作行を載せる。MainWindow のホストを渡す。
    /// </summary>
    public void AttachLaneControlsHost(Panel host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!ReferenceEquals(_laneControlsHost, host))
        {
            if (_laneControlsHost is not null)
            {
                _laneControlsHost.SizeChanged -= LaneControlsHost_SizeChanged;
            }

            _laneControlsHost = host;
            host.SizeChanged += LaneControlsHost_SizeChanged;
        }

        MountLaneControlsRows();
        FitLaneControlsToHost();
    }

    private void LaneControlsHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged || e.WidthChanged)
        {
            FitLaneControlsToHost();
        }
    }

    /// <summary>
    /// タイムコード右のレーン操作がトランスポート帯に収まるよう、見切れ時だけ縮小する。
    /// </summary>
    public void FitLaneControlsToHost()
    {
        if (_laneControlsHost is null)
        {
            return;
        }

        var visible = 0;
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            if (_slots[i].ControlsRow.Visibility == Visibility.Visible)
            {
                visible++;
            }
        }

        if (visible == 0 || _laneControlsHost.Visibility != Visibility.Visible)
        {
            if (!ReferenceEquals(_laneControlsHost.LayoutTransform, Transform.Identity))
            {
                _laneControlsHost.LayoutTransform = Transform.Identity;
            }

            return;
        }

        var available = 0.0;
        if (_laneControlsHost.Parent is FrameworkElement parent && parent.ActualHeight > 1)
        {
            available = parent.ActualHeight;
        }
        else if (_laneControlsHost.ActualHeight > 1)
        {
            available = _laneControlsHost.ActualHeight;
        }
        else
        {
            available = DesignMetrics.TransportChromeHeight;
        }

        var previous = _laneControlsHost.LayoutTransform;
        _laneControlsHost.LayoutTransform = Transform.Identity;
        _laneControlsHost.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var natural = _laneControlsHost.DesiredSize.Height;
        if (natural < 1)
        {
            natural = visible * (DesignMetrics.LayerMusicLaneButtonHeight + 2);
        }

        var scale = natural <= available + 0.5 ? 1.0 : available / natural;
        scale = Math.Clamp(scale, 0.45, 1.0);
        if (scale >= 0.999)
        {
            if (!ReferenceEquals(previous, Transform.Identity))
            {
                _laneControlsHost.LayoutTransform = Transform.Identity;
            }

            return;
        }

        if (previous is ScaleTransform existing
            && Math.Abs(existing.ScaleX - scale) < 0.002
            && Math.Abs(existing.ScaleY - scale) < 0.002)
        {
            _laneControlsHost.LayoutTransform = previous;
            return;
        }

        _laneControlsHost.LayoutTransform = new ScaleTransform(scale, scale);
    }

    public event EventHandler<double>? SeekRatioChanged;
    public event EventHandler<long>? ScrubStarted;
    public event EventHandler<long>? ScrubPreviewed;
    public event EventHandler<(long Frame, bool Commit)>? ScrubEnded;
    public event EventHandler<int>? FadeSecondsChanged;
    public event EventHandler? SlotStateChanged;

    /// <summary>レーン Vol. が変わったとき（停止中ラウドネス再計測用）。</summary>
    public event EventHandler? LaneVolumeChanged;
    public event EventHandler? CueChanged;
    public event EventHandler? SelectionChanged;
    public event EventHandler? ViewChanged;
    public event EventHandler? MarkerSelectionChanged;
    public event EventHandler? TimelineDragStarting;
    public event EventHandler<(MarkerSnapshot[] MarkersBefore, WaveSelection LoopBefore)>? TimelineLayoutCommitted;
    public event EventHandler? TimelineDragCancelled;

    /// <summary>
    /// 選択中タイムラインの相対移動（キーボード・ヌッジ）。desired→applied。
    /// </summary>
    public Func<long[], bool, bool, WaveSelection, long, long>? ApplySelectedTimelineDelta { get; set; }

    /// <summary>
    /// ドラッグ用の絶対移動（before 復元込み）。desired→applied。
    /// </summary>
    public Func<long[], bool, bool, WaveSelection, long, long>? ApplyTimelineDragDelta { get; set; }

    /// <summary>再生ヘッドのフレーム。メニューバー「この位置」の基準。</summary>
    public long PlayheadFrame => FrameFromRatio(_playRatio);

    /// <summary>共有ビュー窓の先頭フレーム（全レーン波形／タイムレーン／オーバーレイで共通）。</summary>
    public double ViewStart => _viewStart;

    /// <summary>共有ビュー窓の表示フレーム数。</summary>
    public double ViewSpanFrames
    {
        get
        {
            var timeline = TimelineFrames;
            if (timeline <= 0)
            {
                return 1;
            }

            return Math.Max(1d, timeline / Math.Max(1d, _timeZoom));
        }
    }

    /// <summary>共有振幅ズーム倍率。</summary>
    public double AmpZoom => _ampZoom;

    public long ViewLeftFrame => ClampFrame((long)Math.Round(_viewStart));

    public long ViewRightFrame => ClampFrame((long)Math.Round(_viewStart + ViewSpanFrames));

    public bool SamplePointsVisible =>
        _mixer is not null
        && WaveColumnActualWidth > 0
        && ViewSpanFrames <= Math.Min(WaveformView.SamplePointMaxVisibleFrames, WaveColumnActualWidth);

    public void ZoomTimeIn(bool anchorPlayhead = true) =>
        SetTimeZoom(_timeZoom * WaveformView.TimeZoomStep, AnchorFrame(anchorPlayhead));

    public void ZoomTimeOut(bool anchorPlayhead = true) =>
        SetTimeZoom(_timeZoom / WaveformView.TimeZoomStep, AnchorFrame(anchorPlayhead));

    public void ZoomTimeToMax()
    {
        var next = _timeZoom + 1e-9 < WaveformView.TimeZoomStepMax
            ? WaveformView.TimeZoomStepMax
            : WaveformView.TimeZoomMax;
        SetTimeZoom(next, AnchorFrame(true));
    }

    public void ResetTimeZoom() => SetTimeZoom(1d, 0);

    public void ZoomAmpIn() => SetAmpZoom(_ampZoom * WaveformView.TimeZoomStep);

    public void ZoomAmpOut() => SetAmpZoom(_ampZoom / WaveformView.TimeZoomStep);

    public void ZoomAmpToMax() => SetAmpZoom(WaveformView.AmpZoomMax);

    public void ResetAmpZoom() => SetAmpZoom(1d);

    public void WheelTimeZoomAtPlayhead(int delta) =>
        WheelTimeZoomAtFrame(delta, AnchorFrame(true));

    public void WheelTimeZoomAtFrame(int delta, double anchorFrame)
    {
        var factor = delta > 0 ? WaveformView.WheelTimeStep : 1d / WaveformView.WheelTimeStep;
        SetTimeZoom(_timeZoom * factor, anchorFrame);
    }

    public void WheelAmpZoom(int delta) =>
        SetAmpZoom(delta > 0
            ? _ampZoom * WaveformView.TimeZoomStep
            : _ampZoom / WaveformView.TimeZoomStep);

    public bool CenterLocked => _centerLocked;

    /// <summary>レーン上のシークドラッグ中。再生追従で表示を動かさない。</summary>
    public bool IsLaneSeeking => _laneSeeking;

    /// <summary>Ctrl+ドラッグによるスクラブ中。</summary>
    public bool IsScrubbing => _scrubbing;

    /// <summary>
    /// true の間（テープスクラブ）、シークバーはマウスではなく音声ヘッドへ追従する。
    /// </summary>
    public bool ScrubPlayheadFollowsAudio { get; set; }

    public void CenterViewOnPlayhead()
    {
        var timeline = TimelineFrames;
        if (timeline <= 0)
        {
            return;
        }

        var span = ViewSpanFrames;
        var raw = AnchorFrame(true) - span * 0.5;
        // SetViewStart 経由で変化が無いときは RaiseViewChanged しない（毎フレームのクロム同期を避ける）。
        SetViewStart(raw);
    }

    public void LockCenterToPlayhead()
    {
        _centerLocked = true;
        CenterViewOnPlayhead();
    }

    public void UnlockCenter()
    {
        if (!_centerLocked)
        {
            return;
        }

        _centerLocked = false;
        SetViewStart(_viewStart);
    }

    /// <summary>再生中の追従。エディタ WaveformView.FollowPlayhead と同じ。</summary>
    public void FollowPlayhead()
    {
        var span = ViewSpanFrames;
        if (span <= 1)
        {
            return;
        }

        if (_centerLocked)
        {
            CenterViewOnPlayhead();
            return;
        }

        var margin = Math.Max(1d, span * 0.08);
        var frame = (double)FrameFromRatio(_playRatio);
        if (frame > _viewStart + span - margin)
        {
            SetViewStart(frame - span + margin);
            return;
        }

        if (frame < _viewStart)
        {
            SetViewStart(frame - margin);
        }
    }

    public void SetViewStartExternal(double start) => SetViewStart(start);

    public void SetVisibleRange(double start, double span)
    {
        var timeline = TimelineFrames;
        if (timeline <= 0)
        {
            return;
        }

        var total = (double)timeline;
        var minSpan = Math.Max(1d, total / WaveformView.TimeZoomMax);
        var clampedSpan = Math.Clamp(span, minSpan, total);
        var nextZoom = Math.Clamp(total / clampedSpan, 1d, WaveformView.TimeZoomMax);
        var actualSpan = Math.Max(1d, total / Math.Max(1d, nextZoom));
        var nextStart = _centerLocked
            ? WaveformView.ClampCenteredViewStart(AnchorFrame(true) - actualSpan * 0.5, timeline, actualSpan)
            : Math.Clamp(start, 0d, Math.Max(0d, total - actualSpan));
        if (Math.Abs(nextZoom - _timeZoom) < 1e-12 && Math.Abs(nextStart - _viewStart) < 0.0001)
        {
            return;
        }

        _timeZoom = nextZoom;
        _viewStart = nextStart;
        PushViewToChildren();
        RaiseViewChanged();
    }

    public void PanByVisibleFraction(double fraction)
    {
        if (_centerLocked)
        {
            var timeline = TimelineFrames;
            if (timeline <= 0)
            {
                return;
            }

            var frame = ClampFrame(
                (long)Math.Round(FrameFromRatio(_playRatio) + ViewSpanFrames * fraction));
            var ratio = frame / (double)Math.Max(1, timeline);
            ApplyPlayRatio(ratio);
            SeekRatioChanged?.Invoke(this, ratio);
            CenterViewOnPlayhead();
            return;
        }

        SetViewStart(_viewStart + ViewSpanFrames * fraction);
    }

    private long TimelineFrames => Math.Max(0, _scratch.TimelineFrames);

    private long ClampFrame(long frame) => Math.Clamp(frame, 0, TimelineFrames);

    private double AnchorFrame(bool playhead) =>
        playhead ? FrameFromRatio(_playRatio) : _viewStart + ViewSpanFrames * 0.5;

    private static double ClampViewStart(double viewStart, long frameCount, double viewSpanFrames) =>
        Math.Clamp(viewStart, 0d, Math.Max(0d, frameCount - viewSpanFrames));

    private void SetTimeZoom(double zoom, double anchorFrame)
    {
        var timeline = TimelineFrames;
        if (timeline <= 0)
        {
            return;
        }

        var oldSpan = ViewSpanFrames;
        var ratio = oldSpan <= 0 ? 0 : (anchorFrame - _viewStart) / oldSpan;
        var nextZoom = Math.Clamp(zoom, 1d, WaveformView.TimeZoomMax);
        if (Math.Abs(nextZoom - _timeZoom) < 1e-12)
        {
            return;
        }

        _timeZoom = nextZoom;
        var newSpan = ViewSpanFrames;
        var rawStart = _centerLocked
            ? AnchorFrame(true) - newSpan * 0.5
            : anchorFrame - newSpan * ratio;
        _viewStart = _centerLocked
            ? WaveformView.ClampCenteredViewStart(rawStart, timeline, newSpan)
            : ClampViewStart(rawStart, timeline, newSpan);
        PushViewToChildren();
        RaiseViewChanged();
    }

    private void SetAmpZoom(double zoom)
    {
        var next = Math.Clamp(zoom, 1d, WaveformView.AmpZoomMax);
        if (Math.Abs(next - _ampZoom) < 1e-12)
        {
            return;
        }

        _ampZoom = next;
        PushViewToChildren();
        RaiseViewChanged();
    }

    private void SetViewStart(double start)
    {
        var timeline = TimelineFrames;
        if (timeline <= 0)
        {
            if (_viewStart == 0)
            {
                return;
            }

            _viewStart = 0;
            PushViewToChildren();
            RaiseViewChanged();
            return;
        }

        var span = ViewSpanFrames;
        var next = _centerLocked
            ? WaveformView.ClampCenteredViewStart(start, timeline, span)
            : ClampViewStart(start, timeline, span);
        if (Math.Abs(next - _viewStart) < 0.0001)
        {
            return;
        }

        _viewStart = next;
        PushViewToChildren();
        RaiseViewChanged();
    }

    /// <summary>ドキュメント長の変化後、共有ビュー窓を再クランプして各レーン／タイムレーンへ配る。</summary>
    private void ApplyViewToTimeline()
    {
        var timeline = TimelineFrames;
        if (timeline <= 0)
        {
            _viewStart = 0;
        }
        else
        {
            var span = ViewSpanFrames;
            _viewStart = _centerLocked
                ? WaveformView.ClampCenteredViewStart(AnchorFrame(true) - span * 0.5, timeline, span)
                : ClampViewStart(_viewStart, timeline, span);
        }

        PushViewToChildren();
        if (IsEditingMarkerComment)
        {
            PlaceMarkerCommentEditor(_commentEditFrame);
        }
    }

    private void PushViewToChildren()
    {
        var span = ViewSpanFrames;
        _timeLane?.SetView(_viewStart, span);
        _spanOverlay?.SetView(_viewStart, span);
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            _slots[i].Wave.SetView(_viewStart, span);
            _slots[i].Wave.SetAmpZoom(_ampZoom);
            _slots[i].DbScale.SetAmpZoom(_ampZoom);
        }

        ApplyMouseGuideOverlay();
    }

    private void RaiseViewChanged() => ViewChanged?.Invoke(this, EventArgs.Empty);

    public int FadeSeconds
    {
        get => _fadeSeconds;
        set => _fadeSeconds = Math.Clamp(
            value,
            AppSettings.LayerMusicFadeSecondsMin,
            AppSettings.LayerMusicFadeSecondsMax);
    }

    /// <summary>
    /// リサンプルでフレーム数とサンプルレートが変わったとき、表示位置・選択範囲・選択マーカー／リージョンを
    /// 同じ秒数位置へ写す（直後の <see cref="BindMixer"/> の <c>preserveView: true</c> と対）。
    /// </summary>
    public void ScaleViewForSampleRateChange(int oldRate, int newRate, long newTimeline)
    {
        if (oldRate <= 0 || newRate <= 0 || oldRate == newRate || newTimeline <= 0)
        {
            return;
        }

        var factor = newRate / (double)oldRate;
        _viewStart = Math.Max(0d, _viewStart * factor);

        if (!_scratch.Selection.IsEmpty)
        {
            _scratch.SetSelection(
                FormatConvert.ScaleSelection(_scratch.Selection, oldRate, newRate, newTimeline));
        }

        if (_selectedRegions.Count > 0)
        {
            var scaledRegions = new WaveSelection[_selectedRegions.Count];
            var idx = 0;
            foreach (var region in _selectedRegions)
            {
                scaledRegions[idx++] = FormatConvert.ScaleSelection(region, oldRate, newRate, newTimeline);
            }

            _selectedRegions.Clear();
            foreach (var scaled in scaledRegions)
            {
                if (!scaled.IsEmpty)
                {
                    _selectedRegions.Add(scaled);
                }
            }
        }

        var selectedMarkers = _markerSelection.SelectedMarkerFrames;
        if (selectedMarkers.Count > 0)
        {
            var scaledMarkers = new long[selectedMarkers.Count];
            var idx = 0;
            foreach (var frame in selectedMarkers)
            {
                scaledMarkers[idx++] = FormatConvert.ScaleFrame(frame, oldRate, newRate, newTimeline);
            }

            _markerSelection.ReplaceMarkers(scaledMarkers, clearLoopEdges: false);
        }
    }

    /// <param name="preserveView">
    /// true なら時間／振幅ズームと表示位置・選択を残す（破壊編集あとの再バインド用）。
    /// </param>
    public void BindMixer(LayerMusicMixer mixer, IReadOnlyList<string> names, bool preserveView = false)
    {
        AbandonScrub();
        SetTrailRecording(false, 0);
        _mixer = mixer;
        var timeline = mixer.TimelineFrames;
        var keepSelection = preserveView ? _scratch.Selection : WaveSelection.Empty;
        var keepRegions = preserveView ? _selectedRegions.ToArray() : Array.Empty<WaveSelection>();
        var keepMarkers = preserveView
            ? _markerSelection.SelectedMarkerFrames.ToArray()
            : Array.Empty<long>();
        var keepLoopStart = preserveView && _markerSelection.LoopStartSelected;
        var keepLoopEnd = preserveView && _markerSelection.LoopEndSelected;
        if (!preserveView)
        {
            _viewStart = 0;
            _timeZoom = 1;
            _ampZoom = 1;
            _expandedSlot = -1;
        }

        _timeLane?.SetTimeline(timeline, mixer.SampleRate);
        LoadScratchFromMixer(mixer, timeline);
        if (preserveView)
        {
            if (!keepSelection.IsEmpty)
            {
                _scratch.SetSelection(keepSelection);
            }

            foreach (var range in keepRegions)
            {
                if (_scratch.HasRegion(range))
                {
                    _selectedRegions.Add(range);
                }
            }

            if (keepMarkers.Length > 0 || keepLoopStart || keepLoopEnd)
            {
                _markerSelection.ReplaceMarkers(keepMarkers, clearLoopEdges: false);
                _markerSelection.SetLoopEdges(keepLoopStart, keepLoopEnd);
                _markerSelection.Prune(_scratch.HasMarkerAt, _scratch.SampleLoop);
            }
        }

        var markers = _scratch.Markers;
        var sampleLoop = _scratch.SampleLoop;
        var regions = _scratch.Regions;
        _timeLane?.SetCues(markers, sampleLoop, regions);
        _spanOverlay?.SetTimeline(timeline, mixer.SampleRate);
        _spanOverlay?.SetMarkers(markers);
        _spanOverlay?.SetRegions(regions);
        PaintSelectionVisual(_scratch.Selection);
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            _fadeActive[i] = false;
            _fadeEffectiveSec[i] = null;
            var chrome = _slots[i];
            HideFadeToast(i, instant: true);
            if (mixer.TryGetSlot(i, out var doc, out var fader, out var balance, out var mute, out var solo))
            {
                chrome.Root.Visibility = Visibility.Visible;
                chrome.Root.Opacity = 1;
                chrome.NameText.Text = i < names.Count && !string.IsNullOrWhiteSpace(names[i])
                    ? names[i]
                    : SlotLabel(doc, i);
                WriteVolBox(chrome, balance);
                SetControlsEnabled(chrome, true);
                PaintLaneButtons(chrome, mute, solo);
                chrome.Wave.SetDocument(doc, timeline);
                chrome.Wave.SetSharedCues(markers, sampleLoop, regions);
                chrome.Wave.SetSelection(_scratch.Selection);
                UpdateWaveOpacity(i, fader, mute, solo);
            }
            else
            {
                chrome.Root.Visibility = Visibility.Collapsed;
                chrome.Wave.SetDocument(null, 0);
                chrome.Wave.SetSharedCues([], WaveSelection.Empty, []);
                chrome.Wave.SetSelection(WaveSelection.Empty);
                WriteVolBox(chrome, LayerMusicMixer.BalanceUnity);
            }

            UpdateFaderButtons(i);
        }

        RelayoutSlotRows();
        UpdateAllFaderButtons();
        if (preserveView)
        {
            ApplyViewToTimeline();
            PublishMarkerSelection();
        }
        else
        {
            PushViewToChildren();
        }

        ApplyPlayRatio(_playRatio);
        RaiseViewChanged();
    }

    /// <summary>1 本目を初期値にプレビュー用キューを載せる。</summary>
    private void LoadScratchFromMixer(LayerMusicMixer mixer, long timelineFrames, bool clearSelection = true)
    {
        IReadOnlyList<WaveMarker> markers = [];
        IReadOnlyList<WaveRegion> regions = [];
        var sampleLoop = WaveSelection.Empty;
        if (mixer.TryGetSlot(0, out var doc, out _, out _, out _, out _) && doc is not null)
        {
            markers = doc.Markers;
            regions = doc.SnapshotRegions();
            if (!doc.SampleLoop.IsEmpty)
            {
                sampleLoop = doc.SampleLoop.Clamp(timelineFrames);
            }
        }

        _scratch.Reset(markers, sampleLoop, timelineFrames, regions);
        if (clearSelection)
        {
            _markerSelection.Clear();
            _selectedRegions.Clear();
        }

        _pendingSelectionPrerollJump = false;
    }

    /// <summary>
    /// 文書へ載せたマーカー／ループをプレビュー線へ取り込む（選択は維持。ズームは触らない）。
    /// </summary>
    public void ReloadPreviewCuesFromPrimary()
    {
        if (_mixer is null)
        {
            return;
        }

        var selection = _scratch.Selection;
        var selectedRegions = _selectedRegions.ToArray();
        LoadScratchFromMixer(_mixer, _mixer.TimelineFrames, clearSelection: false);
        if (!selection.IsEmpty)
        {
            _scratch.SetSelection(selection);
        }

        _selectedRegions.Clear();
        foreach (var range in selectedRegions)
        {
            if (_scratch.HasRegion(range))
            {
                _selectedRegions.Add(range);
            }
        }

        PruneMarkerSelection();
        PublishCues();
        PaintSelectionVisual(_scratch.Selection);
        PublishMarkerSelection();
    }

    public bool HasPreviewMarkerAt(long frame) => _scratch.HasMarkerAt(frame);

    public bool HasSelectedMarkers => _markerSelection.HasSelectedMarkers;

    public bool HasSelectedTimelineItems => _markerSelection.HasSelectedTimelineItems;

    public IReadOnlyCollection<long> SelectedMarkerFrames => _markerSelection.SelectedMarkerFrames;

    public bool LoopStartSelected => _markerSelection.LoopStartSelected;

    public bool LoopEndSelected => _markerSelection.LoopEndSelected;

    public bool IsSelectedTimelineFrame(long frame) =>
        _markerSelection.SelectedMarkerFrames.Contains(frame)
        || (_markerSelection.LoopStartSelected
            && !_scratch.SampleLoop.IsEmpty
            && _scratch.SampleLoop.StartFrame == frame)
        || (_markerSelection.LoopEndSelected
            && !_scratch.SampleLoop.IsEmpty
            && _scratch.SampleLoop.EndFrame == frame);

    public bool ClearMarkerSelection()
    {
        var markersCleared = _markerSelection.Clear();
        var regionsCleared = _selectedRegions.Count > 0;
        if (regionsCleared)
        {
            _selectedRegions.Clear();
        }

        if (!markersCleared && !regionsCleared)
        {
            return false;
        }

        PublishMarkerSelection();
        MarkerSelectionChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool ClearRegionSelection()
    {
        if (_selectedRegions.Count == 0)
        {
            return false;
        }

        _selectedRegions.Clear();
        PublishMarkerSelection();
        MarkerSelectionChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void PruneMarkerSelection()
    {
        var markersBefore = _markerSelection.SelectedMarkerFrames.Count;
        var loopBefore = (_markerSelection.LoopStartSelected, _markerSelection.LoopEndSelected);
        var anchorBefore = _markerSelection.Anchor;
        var regionsBefore = _selectedRegions.Count;

        _markerSelection.Prune(_scratch.HasMarkerAt, _scratch.SampleLoop);
        _selectedRegions.RemoveWhere(range => !_scratch.HasRegion(range));

        var changed = _markerSelection.SelectedMarkerFrames.Count != markersBefore
            || (_markerSelection.LoopStartSelected, _markerSelection.LoopEndSelected) != loopBefore
            || _markerSelection.Anchor != anchorBefore
            || _selectedRegions.Count != regionsBefore;
        if (changed)
        {
            PublishMarkerSelection();
            MarkerSelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool TrySelectTimelineAtPlayhead(long playhead, bool includePair)
    {
        if (!_markerSelection.TrySelectAtPlayhead(playhead, includePair, _scratch.Markers, _scratch.SampleLoop))
        {
            return false;
        }

        PublishMarkerSelection();
        MarkerSelectionChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void RemapSelectedMarkers(IReadOnlyList<long> origins, long appliedDelta)
    {
        _markerSelection.RemapMarkers(origins, appliedDelta);
        PublishMarkerSelection();
    }

    /// <summary>キーボード・ヌッジ用。選択中マーカー／ループ端を desired 分動かし、applied を返す。</summary>
    public bool TryNudgeSelectedTimeline(long desiredDelta, out long applied)
    {
        applied = 0;
        if (!HasSelectedTimelineItems || desiredDelta == 0 || ApplySelectedTimelineDelta is null)
        {
            return false;
        }

        var origins = _markerSelection.SelectedMarkerFrames.OrderBy(frame => frame).ToArray();
        var loopOrigin = _scratch.SampleLoop;
        applied = ApplySelectedTimelineDelta(
            origins,
            _markerSelection.LoopStartSelected,
            _markerSelection.LoopEndSelected,
            loopOrigin,
            desiredDelta);
        if (applied == 0)
        {
            return false;
        }

        RemapSelectedMarkers(origins, applied);
        ReloadPreviewCuesFromPrimary();
        return true;
    }

    public IReadOnlyList<WaveMarker> PreviewMarkers => _scratch.Markers;

    public IReadOnlyList<WaveRegion> PreviewRegions => _scratch.Regions;

    public WaveSelection PreviewSampleLoop => _scratch.SampleLoop;

    public WaveSelection PreviewSelection => _scratch.Selection;

    /// <summary>レーン上のドラッグで時間範囲を伸ばしている最中。</summary>
    public bool IsSelectingRange => _laneSelecting;

    public bool HasPreviewMarkers => _scratch.HasMarkers;

    public bool HasPreviewRegions => _scratch.HasRegions;

    public event EventHandler<long>? ContextMenuRequested;

    public event EventHandler<WaveSelection>? RegionRenameRequested;

    public event EventHandler<(long Frame, string Comment)>? MarkerCommentCommitted;

    private TextBox? _commentEditor;
    private long _commentEditFrame = -1;
    private bool _endingCommentEdit;

    public bool IsEditingMarkerComment =>
        _commentEditor is { Visibility: Visibility.Visible };

    public bool HasPreviewSampleLoop => _scratch.HasSampleLoop;

    public event EventHandler? CrossfadeDraftChanged;

    public CrossfadeEditState? CrossfadeDraft
    {
        get => _crossfadeDraft;
        set
        {
            _crossfadeDraft = value;
            _timeLane?.SetCrossfadeDraft(value);
            _spanOverlay?.SetCrossfadeDraft(value);
            for (var i = 0; i < _slots.Length; i++)
            {
                _slots[i].Wave.SetCrossfadeDraft(value, rebuildBase: value is not { IsActive: true });
            }
        }
    }

    public bool IsCrossfadePrePostFlagDragging =>
        _crossfadeDrag is WaveformView.CrossfadeDragPart.PreCrossfade
            or WaveformView.CrossfadeDragPart.PostCrossfade;

    public bool ConsumeCrossfadeDraftChangeDebounce()
    {
        var value = _crossfadeDraftChangeDebounce;
        _crossfadeDraftChangeDebounce = false;
        return value;
    }

    public void RequestCrossfadeWaveRedraw(bool immediate)
    {
        if (immediate)
        {
            _crossfadeWaveDebounceTimer.Stop();
            RebuildCrossfadeWaveStrips();
            return;
        }

        InvalidateCrossfadeChrome();
        _crossfadeWaveDebounceTimer.Stop();
        _crossfadeWaveDebounceTimer.Start();
    }

    public void InvalidateCrossfadeChrome()
    {
        _timeLane?.SetCrossfadeDraft(_crossfadeDraft);
        _spanOverlay?.SetCrossfadeDraft(_crossfadeDraft);
        for (var i = 0; i < _slots.Length; i++)
        {
            _slots[i].Wave.InvalidateCrossfadeWave(rebuildBase: false);
        }
    }

    public void ClearCrossfadeCaches()
    {
        _crossfadeWaveDebounceTimer.Stop();
        _crossfadeDrag = WaveformView.CrossfadeDragPart.None;
        _crossfadeDragMoved = false;
        _crossfadeDraftChangeDebounce = false;
        for (var i = 0; i < _slots.Length; i++)
        {
            _slots[i].Wave.ClearCrossfadeCaches();
        }
    }

    private void OnCrossfadeWaveDebounceTick()
    {
        _crossfadeWaveDebounceTimer.Stop();
        RebuildCrossfadeWaveStrips();
    }

    private void RebuildCrossfadeWaveStrips()
    {
        _timeLane?.SetCrossfadeDraft(_crossfadeDraft);
        _spanOverlay?.SetCrossfadeDraft(_crossfadeDraft);
        for (var i = 0; i < _slots.Length; i++)
        {
            _slots[i].Wave.InvalidateCrossfadeWave(rebuildBase: true);
        }
    }

    public bool HasSelectedRegions => _selectedRegions.Count > 0;

    public IReadOnlyList<WaveSelection> SelectedRegions
    {
        get
        {
            if (_selectedRegions.Count == 0)
            {
                return [];
            }

            var list = new List<WaveSelection>(_selectedRegions.Count);
            foreach (var region in _scratch.Regions)
            {
                if (_selectedRegions.Contains(region.Range))
                {
                    list.Add(region.Range);
                }
            }

            return list;
        }
    }

    public WaveSelection RegionAt(long frame) => _scratch.RegionAt(frame);

    public bool TakePendingSelectionPrerollJump()
    {
        var pending = _pendingSelectionPrerollJump;
        _pendingSelectionPrerollJump = false;
        return pending;
    }

    public long AdjacentMarkerFrame(long from, int direction) =>
        _scratch.AdjacentMarkerFrame(from, direction);

    public void SelectSpanAtFrame(long frame) => SelectSpanAt(frame, extend: false);

    public void SelectAll()
    {
        _scratch.SelectAll();
        PublishSelection(seekToStart: true);
    }

    public bool ClearSelection()
    {
        if (_scrubbing)
        {
            FinishScrub(commit: false, PlayheadFrame);
        }

        if (_scratch.Selection.IsEmpty)
        {
            return false;
        }

        _scratch.ClearSelection();
        PublishSelection(seekToStart: false);
        return true;
    }

    /// <summary>ステータスタイムコード編集などから選択を載せる。</summary>
    public void SetPreviewSelection(WaveSelection selection)
    {
        var timeline = _scratch.TimelineFrames;
        var next = selection.IsEmpty || timeline <= 0
            ? WaveSelection.Empty
            : selection.Clamp(timeline);
        if (next.StartFrame == _scratch.Selection.StartFrame
            && next.EndFrame == _scratch.Selection.EndFrame)
        {
            return;
        }

        _scratch.SetSelection(next);
        PublishSelection(seekToStart: false);
    }

    public void ExtendSelectionTo(long frame)
    {
        var timeline = _scratch.TimelineFrames;
        if (timeline <= 0)
        {
            return;
        }

        var anchor = !_scratch.Selection.IsEmpty
            ? _scratch.Selection.StartFrame
            : FrameFromRatio(_playRatio);
        _scratch.ExtendSelectionTo(anchor, frame);
        PublishSelection(seekToStart: false);
        SeekToFrame(frame);
    }

    public void NudgeSelection(int direction)
    {
        if (direction == 0)
        {
            return;
        }

        var step = SamplePointsVisible
            ? 1L
            : Math.Max(1L, (long)Math.Round(ViewSpanFrames / Math.Max(1d, WaveColumnActualWidth)));
        var from = FrameFromRatio(_playRatio);
        ExtendSelectionTo(from + (step * direction));
    }

    public void SelectToTimelineEdge(int direction)
    {
        var timeline = _scratch.TimelineFrames;
        ExtendSelectionTo(direction < 0 ? 0 : timeline);
    }

    public void ExtendSelectionToMarker(int direction)
    {
        var from = FrameFromRatio(_playRatio);
        ExtendSelectionTo(_scratch.AdjacentMarkerFrame(from, direction));
    }

    public void ExtendSelectionByVisibleFraction(double fraction)
    {
        var from = FrameFromRatio(_playRatio);
        ExtendSelectionTo(from + (long)Math.Round(ViewSpanFrames * fraction));
    }

    private void PaintSelectionVisual(WaveSelection selection)
    {
        _spanOverlay?.SetSelection(selection);
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            if (_slots[i].Root.Visibility == Visibility.Visible)
            {
                _slots[i].Wave.SetSelection(selection);
            }
        }

        ApplyMouseGuideOverlay();
    }

    private void PublishCues()
    {
        var markers = _scratch.Markers;
        var loop = _scratch.SampleLoop;
        var regions = _scratch.Regions;
        _timeLane?.SetCues(markers, loop, regions);
        _spanOverlay?.SetMarkers(markers);
        _spanOverlay?.SetRegions(regions);
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            if (_slots[i].Root.Visibility == Visibility.Visible)
            {
                _slots[i].Wave.SetSharedCues(markers, loop, regions);
            }
        }

        PublishMarkerSelection();
        if (IsEditingMarkerComment)
        {
            if (!_scratch.HasMarkerAt(_commentEditFrame))
            {
                EndMarkerCommentEdit(commit: false);
            }
            else
            {
                PlaceMarkerCommentEditor(_commentEditFrame);
            }
        }

        CueChanged?.Invoke(this, EventArgs.Empty);
    }

    private void PublishMarkerSelection()
    {
        _timeLane?.SetSelectedTimeline(
            _markerSelection.SelectedMarkerFrames,
            _markerSelection.LoopStartSelected,
            _markerSelection.LoopEndSelected,
            _selectedRegions);
        _spanOverlay?.SetSelectedMarkerFrames(_markerSelection.SelectedMarkerFrames);
        _spanOverlay?.SetSelectedRegions(_selectedRegions);
    }

    private void PublishSelection(bool seekToStart)
    {
        PaintSelectionVisual(_scratch.Selection);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        if (seekToStart && !_scratch.Selection.IsEmpty)
        {
            SeekToFrame(_scratch.Selection.StartFrame);
        }
    }

    private void SeekToFrame(long frame)
    {
        var timeline = Math.Max(0, _scratch.TimelineFrames);
        if (timeline <= 0)
        {
            OnSeekRatio(0);
            return;
        }

        OnSeekRatio(Math.Clamp(frame / (double)timeline, 0, 1));
    }

    private long FrameFromRatio(double ratio)
    {
        var timeline = Math.Max(0, _scratch.TimelineFrames);
        if (timeline <= 0)
        {
            return 0;
        }

        return (long)Math.Clamp(Math.Round(ratio * timeline), 0, Math.Max(0, timeline - 1));
    }

    private long FrameAt(FrameworkElement host, double x)
    {
        var width = host.ActualWidth;
        var ratio = width <= 1 ? 0 : Math.Clamp(x / width, 0, 1);
        var timeline = Math.Max(0, _scratch.TimelineFrames);
        if (timeline <= 0)
        {
            return 0;
        }

        var frame = _viewStart + ratio * ViewSpanFrames;
        return (long)Math.Clamp(Math.Round(frame), 0, timeline);
    }

    /// <param name="followView">
    /// true で表示窓を追従。描画周期からの呼び出しは false にし、拡縮再描画の詰まりを避ける。
    /// </param>
    public void SetTransportTime(double currentSeconds, double totalSeconds, bool followView = true)
    {
        if (_laneSeeking || _scrubbing)
        {
            return;
        }

        var ratio = totalSeconds <= 0
            ? 0
            : Math.Clamp(currentSeconds / totalSeconds, 0, 1);
        ApplyPlayRatio(ratio);
        if (followView)
        {
            FollowPlayhead();
        }
    }

    internal SeekPlaybackTrail SeekTrail => _seekTrail;

    /// <summary>軌跡の記録状態を切り替え、記録中なら <paramref name="frame"/> を積む。</summary>
    /// <returns>記録状態が変わったら true。</returns>
    public bool SetTrailRecording(bool active, long frame)
    {
        if (_seekTrail.IsActive != active)
        {
            _seekTrail.SetActive(active);
            _seekTrailFrame = -1;
            if (active)
            {
                _seekTrailFrame = frame;
                _seekTrail.Record(frame);
            }

            _spanOverlay?.InvalidateVisual();
            return true;
        }

        if (active && !_laneSeeking && frame != _seekTrailFrame)
        {
            _seekTrailFrame = frame;
            _seekTrail.Record(frame);
            _spanOverlay?.InvalidateVisual();
        }

        return false;
    }

    /// <summary>テープスクラブ等、音声ヘッド位置からシークバーを直接追従させる。</summary>
    public void SetPlayheadFromPlayback(long frame)
    {
        var timeline = TimelineFrames;
        if (timeline <= 0)
        {
            return;
        }

        frame = ClampScrubFrame(frame);
        var ratio = frame / (double)timeline;
        if (Math.Abs(ratio - _playRatio) < 1e-12)
        {
            return;
        }

        ApplyPlayRatio(ratio);
        if (_centerLocked)
        {
            CenterViewOnPlayhead();
        }
    }

    public bool CancelScrub()
    {
        if (!_scrubbing)
        {
            return false;
        }

        FinishScrub(commit: false, PlayheadFrame);
        return true;
    }

    public void AbandonScrub()
    {
        var host = _scrubHost;
        var idleCursor = _scrubHostIdleCursor;
        _scrubbing = false;
        _scrubHost = null;
        _scrubHostIdleCursor = null;
        ScrubPlayheadFollowsAudio = false;
        if (host is not null)
        {
            if (host.IsMouseCaptured)
            {
                host.ReleaseMouseCapture();
            }

            host.Cursor = idleCursor;
        }
    }

    /// <summary>PCM／ピークが後から揃ったレーン波形を描き直す。</summary>
    public void RefreshWaveSources()
    {
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            if (_slots[i].Root.Visibility != Visibility.Visible)
            {
                continue;
            }

            _slots[i].Wave.RefreshIfSourceChanged();
        }
    }

    /// <summary>波形列の実幅（位置ジャンプの 1px ステップ用）。</summary>
    public double WaveColumnActualWidth
    {
        get
        {
            for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
            {
                if (_slots[i].Root.Visibility == Visibility.Visible
                    && _slots[i].WaveHost.ActualWidth > 1)
                {
                    return _slots[i].WaveHost.ActualWidth;
                }
            }

            return Math.Max(1, ActualWidth);
        }
    }

    public void RefreshAppearance()
    {
        _mouseGuideBrush = WpfControlHelpers.FrozenBrush(Theme.Get("MouseGuideBrush"));
        _mouseGuideOnSelectionBrush = WpfControlHelpers.FrozenBrush(Theme.Get("MouseGuideOnSelectionBrush"));
        _timeLane?.RefreshAppearance();
        _spanOverlay?.RefreshAppearance();
        ApplyMouseGuideOverlay();

        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            var chrome = _slots[i];
            chrome.Wave.RefreshAppearance();
            chrome.DbScale.RefreshAppearance();
            chrome.Divider.SetResourceReference(Border.BackgroundProperty, "WaveZeroLineBrush");
            chrome.IndexBadge.Background = ChannelSwatch.Brush(i);
            chrome.IndexText.Foreground = Brush("ChannelLabelOnTintForeBrush");
            if (_mixer is not null && _mixer.TryGetSlot(i, out _, out _, out _, out var mute, out var solo))
            {
                PaintLaneButtons(chrome, mute, solo);
            }
            else
            {
                ActionButtonLooks.ApplyAccent(chrome.FadeInButton);
                ActionButtonLooks.ApplyClear(chrome.FadeOutButton);
                ActionButtonLooks.ApplyClear(chrome.MinButton);
                ActionButtonLooks.ApplyAccent(chrome.MaxButton);
                ActionButtonLooks.ApplyOrange(chrome.SoloButton);
                ActionButtonLooks.ApplyClear(chrome.MuteButton);
            }
        }
    }

    public void FadeTo(int slot, float target)
    {
        if (_mixer is null || !_mixer.TryGetSlot(slot, out _, out var from, out _, out _, out _))
        {
            return;
        }

        var baseSec = FadeSeconds;
        float sec;
        if (_fadeActive[slot] && _fadeEffectiveSec[slot] is { } prev)
        {
            sec = Math.Max(1f, MathF.Ceiling(prev / 2f));
        }
        else
        {
            sec = baseSec;
        }

        _fadeFrom[slot] = from;
        _fadeTo[slot] = Math.Clamp(target, 0f, 1f);
        _fadeStartUtc[slot] = DateTime.UtcNow;
        _fadeEffectiveSec[slot] = sec;
        _fadeActive[slot] = true;
        ShowFadeToast(slot, from);
        if (!_fadeTimer.IsEnabled)
        {
            _fadeTimer.Start();
        }
    }

    public void JumpTo(int slot, float value)
    {
        if (_mixer is null || !_mixer.TryGetSlot(slot, out _, out _, out _, out _, out _))
        {
            return;
        }

        _fadeActive[slot] = false;
        _fadeEffectiveSec[slot] = null;
        _mixer.SetFader(slot, value);
        HideFadeToast(slot, instant: true);
        UpdateFaderButtons(slot);
        RefreshWaveOpacity(slot);
        SlotStateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 進行中の IN/OUT フェードを目標音量へ即確定する（再生停止時など）。
    /// </summary>
    public void SnapActiveFadesToTarget()
    {
        if (_mixer is null)
        {
            return;
        }

        var any = false;
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            if (!_fadeActive[i])
            {
                continue;
            }

            any = true;
            _mixer.SetFader(i, _fadeTo[i]);
            _fadeActive[i] = false;
            _fadeEffectiveSec[i] = null;
            UpdateFadeToastText(i, _fadeTo[i]);
            HideFadeToast(i, instant: true);
            UpdateFaderButtons(i);
            RefreshWaveOpacity(i);
        }

        if (!any)
        {
            return;
        }

        _fadeTimer.Stop();
        SlotStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleMute(int slot)
    {
        if (_mixer is null)
        {
            return;
        }

        _mixer.ToggleMute(slot);
        if (_mixer.TryGetSlot(slot, out _, out var fader, out _, out var mute, out var solo))
        {
            PaintLaneButtons(_slots[slot], mute, solo);
            UpdateWaveOpacity(slot, fader, mute, solo);
        }

        SlotStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleSolo(int slot)
    {
        if (_mixer is null)
        {
            return;
        }

        _mixer.ToggleSolo(slot);
        if (_expandedSlot >= 0 && !_mixer.HasAnySolo)
        {
            _expandedSlot = -1;
            RelayoutSlotRows();
        }

        RefreshAllLaneSoloMuteVisuals();
    }

    public void CycleSolo(int direction)
    {
        if (_mixer is null)
        {
            return;
        }

        _mixer.StepSolo(direction < 0 ? -1 : 1);
        var soloSlot = FindSingleSoloSlot();
        if (soloSlot >= 0)
        {
            EnsureSoloSlotAudible(soloSlot);
        }

        _expandedSlot = soloSlot;
        RelayoutSlotRows();
        RefreshAllLaneSoloMuteVisuals();
    }

    private void EnsureSoloSlotAudible(int slot)
    {
        if (_mixer is null || !_mixer.TryGetSlot(slot, out _, out var fader, out _, out var mute, out _))
        {
            return;
        }

        if (mute)
        {
            _mixer.SetMute(slot, false);
        }

        var isMin = fader <= LayerMusicMixer.FaderEpsilon;
        var isFadingOut = _fadeActive[slot] && _fadeTo[slot] <= LayerMusicMixer.FaderEpsilon;
        if (isMin || isFadingOut)
        {
            _fadeActive[slot] = false;
            _fadeEffectiveSec[slot] = null;
            _mixer.SetFader(slot, 1f);
            HideFadeToast(slot, instant: true);
            UpdateFaderButtons(slot);
        }
    }

    public void ClearSolo()
    {
        if (_mixer is null)
        {
            return;
        }

        _mixer.ClearSolo();
        if (_expandedSlot >= 0)
        {
            _expandedSlot = -1;
            RelayoutSlotRows();
        }

        RefreshAllLaneSoloMuteVisuals();
    }

    private int FindSingleSoloSlot()
    {
        if (_mixer is null)
        {
            return -1;
        }

        var found = -1;
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            if (_mixer.TryGetSlot(i, out var doc, out _, out _, out _, out var solo)
                && doc is not null
                && solo)
            {
                if (found >= 0)
                {
                    return -1;
                }

                found = i;
            }
        }

        return found;
    }

    private void RefreshAllLaneSoloMuteVisuals()
    {
        if (_mixer is null)
        {
            return;
        }

        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            if (_mixer.TryGetSlot(i, out _, out var fader, out _, out var mute, out var solo))
            {
                PaintLaneButtons(_slots[i], mute, solo);
                UpdateWaveOpacity(i, fader, mute, solo);
            }
        }

        SlotStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void NudgeFadeSeconds(int delta)
    {
        FadeSeconds = Math.Clamp(
            FadeSeconds + delta,
            AppSettings.LayerMusicFadeSecondsMin,
            AppSettings.LayerMusicFadeSecondsMax);
        FadeSecondsChanged?.Invoke(this, FadeSeconds);
    }

    private void BuildSlots()
    {
        SlotGrid.Children.Clear();
        SlotGrid.RowDefinitions.Clear();

        var contentRoot = new Grid();
        var shell = new DockPanel { LastChildFill = true };
        var header = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        AddLaneColumns(header);
        // シーク操作はタイムレーン／各波形レーン。描画は SpanOverlay が列全体を 1 本で担う。
        var seekHost = new Grid
        {
            Margin = new Thickness(0, 0, 8, 0),
            Background = Brushes.Transparent,
            Cursor = Cursors.Arrow,
            ClipToBounds = true,
        };
        _seekHost = seekHost;
        _timeLane = new LayerMusicTimeLane();
        seekHost.Children.Add(_timeLane);
        _commentEditor = CreateMarkerCommentEditor();
        seekHost.Children.Add(_commentEditor);
        seekHost.MouseLeftButtonDown += (_, e) => BeginLanePointer(seekHost, e);
        seekHost.MouseRightButtonDown += (_, e) => ShowLaneContextMenu(seekHost, e);
        seekHost.MouseMove += (_, e) => ContinueLanePointer(seekHost, e);
        seekHost.MouseLeftButtonUp += (_, e) => EndLanePointer(seekHost, e);
        seekHost.LostMouseCapture += (_, _) => CommitLanePointerIfCaptured();
        Grid.SetColumn(seekHost, 2);
        header.Children.Add(seekHost);
        DockPanel.SetDock(header, Dock.Top);

        var lanes = new Grid();
        _laneHost = lanes;
        shell.Children.Add(header);
        shell.Children.Add(lanes);
        contentRoot.Children.Add(shell);

        _mouseGuideBrush = WpfControlHelpers.FrozenBrush(Theme.Get("MouseGuideBrush"));
        _mouseGuideOnSelectionBrush = WpfControlHelpers.FrozenBrush(Theme.Get("MouseGuideOnSelectionBrush"));
        _mouseGuideBar.Width = 1;
        _mouseGuideBar.HorizontalAlignment = HorizontalAlignment.Left;
        _mouseGuideBar.VerticalAlignment = VerticalAlignment.Stretch;
        _mouseGuideBar.IsHitTestVisible = false;
        _mouseGuideBar.Fill = _mouseGuideBrush;
        _mouseGuideBar.StrokeThickness = 0;
        _mouseGuideBar.SnapsToDevicePixels = true;
        _mouseGuideBar.UseLayoutRounding = true;
        _mouseGuideBar.Visibility = Visibility.Collapsed;
        _mouseGuideBar.RenderTransform = _mouseGuideTransform;
        RenderOptions.SetEdgeMode(_mouseGuideBar, EdgeMode.Aliased);
        RenderOptions.SetBitmapScalingMode(_mouseGuideBar, BitmapScalingMode.NearestNeighbor);

        var overlayGrid = new Grid { IsHitTestVisible = false };
        AddLaneColumns(overlayGrid);
        var overlayHost = new Grid
        {
            Margin = new Thickness(0, 0, 8, 0),
            IsHitTestVisible = false,
            ClipToBounds = true,
        };
        _spanOverlay = new LayerMusicSpanOverlay
        {
            HeaderHeight = DesignMetrics.MarkerLaneRowHeight,
            WaveTop = _timeLane.Height + header.Margin.Bottom,
            SeekTrail = _seekTrail,
        };
        _spanOverlay.SizeChanged += (_, _) => ApplyMouseGuideOverlay();
        overlayHost.Children.Add(_spanOverlay);
        overlayHost.Children.Add(_mouseGuideBar);
        Grid.SetColumn(overlayHost, 2);
        overlayGrid.Children.Add(overlayHost);
        contentRoot.Children.Add(overlayGrid);
        SlotGrid.Children.Add(contentRoot);

        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            lanes.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });

            var index = i;
            var rowShell = new DockPanel { LastChildFill = true };
            var divider = new Border
            {
                Height = 1,
                VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false,
            };
            divider.SetResourceReference(Border.BackgroundProperty, "WaveZeroLineBrush");
            DockPanel.SetDock(divider, Dock.Bottom);

            var root = new Grid();
            AddLaneColumns(root);

            var indexSize = DesignMetrics.LayerMusicLaneIndexSize;
            var indexBadge = new Border
            {
                Width = indexSize,
                Height = indexSize,
                CornerRadius = new CornerRadius(DesignMetrics.ControlCornerRadius),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Background = ChannelSwatch.Brush(i),
                IsHitTestVisible = false,
            };
            var indexText = new TextBlock
            {
                Text = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = FontWeights.Bold,
                FontFamily = new FontFamily("Segoe UI Semibold"),
                Foreground = Brush("ChannelLabelOnTintForeBrush"),
                IsHitTestVisible = false,
            };
            indexBadge.Child = indexText;
            Grid.SetColumn(indexBadge, 0);

            var dbScale = new LayerMusicDbScale { Margin = new Thickness(0, 0, 4, 0) };
            Grid.SetColumn(dbScale, 1);

            var waveHost = new Grid
            {
                Margin = new Thickness(0, 0, 8, 0),
                Background = Brushes.Transparent,
                Cursor = Cursors.IBeam,
                ClipToBounds = true,
            };
            waveHost.MouseLeftButtonDown += (_, e) => BeginLanePointer(waveHost, e);
            waveHost.MouseRightButtonDown += (_, e) => ShowLaneContextMenu(waveHost, e);
            waveHost.MouseMove += (_, e) => ContinueLanePointer(waveHost, e);
            waveHost.MouseLeftButtonUp += (_, e) => EndLanePointer(waveHost, e);
            waveHost.LostMouseCapture += (_, _) => CommitLanePointerIfCaptured();

            var wave = new LayerMusicWaveStrip();
            wave.SetLaneIndex(i);
            var name = new TextBlock
            {
                Text = $"Slot {i + 1}",
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(8, 4, 72, 0),
                IsHitTestVisible = false,
                Foreground = Brush("PrimaryForeBrush"),
            };
            // 外と同じ規定トースト（AcrylicToastTintBrush のすりガラス）。
            var fadeToast = new AcrylicToastHost
            {
                PlacementTarget = waveHost,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Center,
                FontFamily = new FontFamily("Consolas"),
                FontSize = DesignMetrics.LayerMusicFadeToastFontSize,
                Padding = DesignMetrics.PlaylistPdfPageNumberPadding,
            };
            waveHost.Children.Add(wave);
            waveHost.Children.Add(name);
            Grid.SetColumn(waveHost, 2);

            // 操作一式は大きなタイムコード右の帯へ（レーン右列には置かない）。
            var controls = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 1, 0, 1),
                Visibility = Visibility.Collapsed,
            };

            var controlsBadge = new Border
            {
                Width = indexSize,
                Height = indexSize,
                CornerRadius = new CornerRadius(DesignMetrics.ControlCornerRadius),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Background = ChannelSwatch.Brush(i),
                Margin = new Thickness(0, 0, DesignMetrics.LayerMusicLaneIndexGap, 0),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    FontWeight = FontWeights.Bold,
                    FontFamily = new FontFamily("Segoe UI Semibold"),
                    FontSize = 11,
                    Foreground = Brush("ChannelLabelOnTintForeBrush"),
                    IsHitTestVisible = false,
                },
            };
            controls.Children.Add(controlsBadge);

            var fadeIn = MakeActionButton("IN", () => FadeTo(index, 1f), accent: true);
            var fadeOut = MakeActionButton("OUT", () => FadeTo(index, 0f), accent: false);
            var min = MakeActionButton("MIN", () => JumpTo(index, 0f), accent: false);
            var max = MakeActionButton("MAX", () => JumpTo(index, 1f), accent: true);
            var solo = MakeActionButton("S", () => ToggleSolo(index), accent: false);
            ActionButtonLooks.ApplyOrange(solo);
            var mute = MakeActionButton("M", () => ToggleMute(index), accent: false);

            // MAX を MIN の左へ（左右逆）。
            foreach (var button in new FrameworkElement[] { fadeIn, fadeOut, max, min, solo, mute })
            {
                // OUT|MAX、MIN|S、M|Vol. はまとまり境界なので、同じ組のボタン間より少し空ける。
                var gap = ReferenceEquals(button, fadeOut) || ReferenceEquals(button, min) || ReferenceEquals(button, mute)
                    ? DesignMetrics.LayerMusicLaneGroupGap
                    : DesignMetrics.LayerMusicLaneButtonGap;
                button.Margin = new Thickness(0, 0, gap, 0);
                controls.Children.Add(button);
            }

            var volRow = MakeVolRow(out var volBox);
            volRow.VerticalAlignment = VerticalAlignment.Center;
            // IN／OUT 等は Focusable=false なので、欄外クリックで Vol. からフォーカスを外す。
            controls.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject source
                    && (ReferenceEquals(source, volBox) || IsDescendantOf(source, volBox)))
                {
                    return;
                }

                TryReleaseVolKeyboardFocus();
            };
            volRow.MouseEnter += (_, _) => _volFocusSlot = index;
            volBox.GotKeyboardFocus += (_, _) => _volFocusSlot = index;
            volBox.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
                {
                    return;
                }

                _volFocusSlot = index;
                ApplyVolume(index, LayerMusicMixer.BalanceUnity);
                e.Handled = true;
            };
            volBox.PreviewMouseWheel += (_, e) =>
            {
                _volFocusSlot = index;
                var step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 1.0 : 0.1;
                NudgeVolumeDb(e.Delta > 0 ? step : -step, index);
                e.Handled = true;
            };
            volBox.PreviewKeyDown += (_, e) =>
            {
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key is Key.Up or Key.Down)
                {
                    _volFocusSlot = index;
                    var step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 1.0 : 0.5;
                    NudgeVolumeDb(key == Key.Up ? step : -step, index);
                    e.Handled = true;
                    return;
                }

                if (key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
                {
                    CommitVolBox(index);
                    ReleaseVolKeyboardFocus(index);
                    e.Handled = true;
                    return;
                }

                if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
                {
                    // Esc は MainWindow の Preview が先に見るので、ここは補助。
                    CommitVolBox(index);
                    ReleaseVolKeyboardFocus(index);
                    e.Handled = true;
                }
            };
            volBox.LostKeyboardFocus += (_, _) => CommitVolBox(index);
            controls.Children.Add(volRow);

            root.Children.Add(indexBadge);
            root.Children.Add(dbScale);
            root.Children.Add(waveHost);
            rowShell.Children.Add(divider);
            rowShell.Children.Add(root);
            Grid.SetRow(rowShell, i);
            lanes.Children.Add(rowShell);
            _slots[i] = new SlotChrome(
                rowShell,
                divider,
                indexBadge,
                indexText,
                dbScale,
                name,
                volBox,
                wave,
                waveHost,
                fadeToast,
                controls,
                fadeIn,
                fadeOut,
                min,
                max,
                solo,
                mute);
        }

        MountLaneControlsRows();
    }

    private void MountLaneControlsRows()
    {
        if (_laneControlsHost is null)
        {
            return;
        }

        _laneControlsHost.Children.Clear();
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            _laneControlsHost.Children.Add(_slots[i].ControlsRow);
        }
    }

    private static void AddLaneColumns(Grid grid)
    {
        grid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(DesignMetrics.LayerMusicLaneIndexColumnWidth),
        });
        grid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(DesignMetrics.LayerMusicDbScaleColumnWidth),
        });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
    }

    private Grid LaneHost =>
        _laneHost ?? throw new InvalidOperationException("Lane host is not built.");

    /// <summary>Vol. を dB 単位で上下。フォーカス・レーンまたは指定スロット。</summary>
    public void NudgeVolumeDb(double deltaDb, int? slot = null)
    {
        var i = slot ?? _volFocusSlot;
        if (_mixer is null || !_mixer.TryGetSlot(i, out _, out _, out var balance, out _, out _))
        {
            return;
        }

        var db = LayerMusicMixer.BalanceDb(balance);
        if (float.IsNegativeInfinity(db))
        {
            db = -60f;
        }

        var nextDb = db + (float)deltaDb;
        ApplyVolume(i, LayerMusicMixer.BalanceFromDb(nextDb));
    }

    internal static Grid MakeVolRow(out TextBox box)
    {
        var row = new Grid
        {
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var caption = new TextBlock
        {
            Text = "Vol.",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
            Foreground = Brush("MutedForeBrush"),
            FontSize = 11,
        };
        Grid.SetColumn(caption, 0);

        box = new TextBox
        {
            Width = DesignMetrics.LayerMusicVolBoxWidth,
            Height = DesignMetrics.AudioInputHeight,
            MinHeight = DesignMetrics.AudioInputHeight,
            MaxHeight = DesignMetrics.AudioInputHeight,
            Padding = new Thickness(4, 1, 4, 1),
            FontSize = 11.333,
            FontFamily = new FontFamily("Consolas"),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Text = LayerMusicMixer.FormatBalanceBox(LayerMusicMixer.BalanceUnity),
        };
        box.SetResourceReference(StyleProperty, "DarkTextBoxStyle");
        ImeComposition.Disable(box);
        Grid.SetColumn(box, 1);

        var unit = new TextBlock
        {
            Text = "dB",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0),
            Foreground = Brush("MutedForeBrush"),
            FontSize = 11,
        };
        Grid.SetColumn(unit, 2);

        row.Children.Add(caption);
        row.Children.Add(box);
        row.Children.Add(unit);
        return row;
    }

    private void ApplyVolume(int slot, float linear)
    {
        if (_mixer is null)
        {
            return;
        }

        linear = Math.Clamp(linear, 0f, LayerMusicMixer.BalanceMax);
        _mixer.SetBalance(slot, linear);
        WriteVolBox(_slots[slot], linear);
        _volFocusSlot = slot;
        LaneVolumeChanged?.Invoke(this, EventArgs.Empty);
        SlotStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CommitVolBox(int slot)
    {
        if (_suppressVol || _mixer is null || (uint)slot >= _slots.Length)
        {
            return;
        }

        if (!TryParseBalanceDb(_slots[slot].VolBox.Text, out var db))
        {
            if (_mixer.TryGetSlot(slot, out _, out _, out var balance, out _, out _))
            {
                WriteVolBox(_slots[slot], balance);
            }

            return;
        }

        ApplyVolume(slot, LayerMusicMixer.BalanceFromDb((float)db));
    }

    /// <summary>Vol. 欄にキーボードフォーカスがあれば確定してチェッカー本体へ戻す。</summary>
    public bool TryReleaseVolKeyboardFocus()
    {
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            var box = _slots[i].VolBox;
            if (!box.IsKeyboardFocusWithin)
            {
                continue;
            }

            CommitVolBox(i);
            ReleaseVolKeyboardFocus(i);
            return true;
        }

        return false;
    }

    private void ReleaseVolKeyboardFocus(int slot)
    {
        if ((uint)slot >= _slots.Length)
        {
            return;
        }

        var box = _slots[slot].VolBox;
        if (!box.IsKeyboardFocusWithin && !ReferenceEquals(Keyboard.FocusedElement, box))
        {
            return;
        }

        // TextBox は Focus() だけではキーボードフォーカスが残りやすいので一度 Focusable を切る。
        box.Focusable = false;
        try
        {
            Focus();
            Keyboard.Focus(this);
        }
        finally
        {
            box.Focusable = true;
        }
    }

    private static bool IsDescendantOf(DependencyObject? source, DependencyObject ancestor)
    {
        while (source is not null)
        {
            if (ReferenceEquals(source, ancestor))
            {
                return true;
            }

            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return false;
    }

    private void WriteVolBox(SlotChrome chrome, float linear)
    {
        _suppressVol = true;
        try
        {
            var text = LayerMusicMixer.FormatBalanceBox(linear);
            if (!string.Equals(chrome.VolBox.Text, text, StringComparison.Ordinal))
            {
                chrome.VolBox.Text = text;
            }
        }
        finally
        {
            _suppressVol = false;
        }
    }

    private static bool TryParseBalanceDb(string? text, out double db)
    {
        db = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        text = text.Trim()
            .Replace("dB", "", StringComparison.OrdinalIgnoreCase)
            .Replace(" ", "", StringComparison.Ordinal)
            .Replace("−", "-", StringComparison.Ordinal)
            .Replace("∞", "inf", StringComparison.OrdinalIgnoreCase);
        if (text.Equals("-inf", StringComparison.OrdinalIgnoreCase)
            || text.Equals("inf", StringComparison.OrdinalIgnoreCase))
        {
            db = double.NegativeInfinity;
            return true;
        }

        if (text.Length == 0 || text is "+" or "-" or "." or "+." or "-.")
        {
            return false;
        }

        return (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out db)
                || double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out db))
            && double.IsFinite(db);
    }

    private int _expandedSlot = -1;

    /// <summary>Tab ソロ切替で拡大表示中のスロット番号（0 始まり）。均等表示時は -1。</summary>
    public int ExpandedSlot => _expandedSlot;

    internal static (GridLength Height, double MaxHeight) ResolveSlotRowLayout(
        bool visible,
        int visibleCount,
        bool hasExpanded,
        bool isExpanded)
    {
        if (!visible)
        {
            return (new GridLength(0), double.PositiveInfinity);
        }

        if (!hasExpanded || visibleCount <= 1)
        {
            return (new GridLength(1, GridUnitType.Star), double.PositiveInfinity);
        }

        return isExpanded
            ? (new GridLength(6, GridUnitType.Star), double.PositiveInfinity)
            : (new GridLength(1, GridUnitType.Star), DesignMetrics.LayerMusicCollapsedLaneHeight);
    }

    private void RelayoutSlotRows()
    {
        var lanes = LaneHost;
        var visible = 0;
        var lastVisible = -1;
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            if (_slots[i].Root.Visibility == Visibility.Visible)
            {
                visible++;
                lastVisible = i;
            }
        }

        if (_expandedSlot >= 0
            && (visible <= 1
                || _expandedSlot >= LayerMusicMixer.MaxSlots
                || _slots[_expandedSlot].Root.Visibility != Visibility.Visible))
        {
            _expandedSlot = -1;
        }

        var hasExpanded = _expandedSlot >= 0;
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            var on = _slots[i].Root.Visibility == Visibility.Visible;
            var isExpanded = hasExpanded && i == _expandedSlot;
            var (height, maxHeight) = ResolveSlotRowLayout(on, visible, hasExpanded, isExpanded);
            lanes.RowDefinitions[i].Height = height;
            lanes.RowDefinitions[i].MaxHeight = maxHeight;
            _slots[i].Wave.SetCompactMono(on && hasExpanded && !isExpanded);
            _slots[i].Divider.Visibility = on && i != lastVisible
                ? Visibility.Visible
                : Visibility.Collapsed;
            _slots[i].ControlsRow.Visibility = on
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        if (visible == 0 && lanes.RowDefinitions.Count > 0)
        {
            lanes.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
            lanes.RowDefinitions[0].MaxHeight = double.PositiveInfinity;
        }

        FitLaneControlsToHost();
    }

    private void ShowLaneContextMenu(Grid host, MouseButtonEventArgs e)
    {
        ContextMenuRequested?.Invoke(this, FrameAt(host, e.GetPosition(host).X));
        e.Handled = true;
    }

    private void BeginLanePointer(Grid host, MouseButtonEventArgs e)
    {
        if (IsCommentEditorSource(e.OriginalSource))
        {
            return;
        }

        // 波形ホストは Focusable=false。Vol. に残ったフォーカスをここで戻す。
        TryReleaseVolKeyboardFocus();

        var pos = e.GetPosition(host);
        if (ReferenceEquals(host, _seekHost)
            && e.ClickCount == 1
            && TryBeginMarkerInteraction(host, pos, e))
        {
            return;
        }

        var x = pos.X;
        var frame = FrameAt(host, x);
        if (e.ClickCount == 1)
        {
            _pointerDownSelection = _scratch.Selection;
        }

        if (e.ClickCount >= 3)
        {
            SelectAll();
            e.Handled = true;
            return;
        }

        if (e.ClickCount >= 2)
        {
            if (ReferenceEquals(host, _seekHost)
                && TryHitRegionFlag(host, pos, out var renameRegion))
            {
                RegionRenameRequested?.Invoke(this, renameRegion.Range);
                e.Handled = true;
                return;
            }

            // エディタと同じく、マーカー旗のダブルクリックは改名。
            if (ReferenceEquals(host, _seekHost)
                && TryHitMarkerFlag(host, pos, out var renameMarker))
            {
                TryBeginRenameMarkerAt(renameMarker);
                e.Handled = true;
                return;
            }

            SelectSpanAt(frame, extend: (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            e.Handled = true;
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && _scratch.TimelineFrames > 0)
        {
            BeginScrubInteraction(host, x);
            e.Handled = true;
            return;
        }

        if ((HasSelectedTimelineItems || HasSelectedRegions)
            && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == 0)
        {
            ClearMarkerSelection();
        }

        _laneSeeking = true;
        _laneSelecting = false;
        _laneDragStartX = x;
        host.CaptureMouse();
        if (Keyboard.Modifiers == ModifierKeys.Shift)
        {
            _laneAnchorFrame = _scratch.Selection.IsEmpty
                ? FrameFromRatio(_playRatio)
                : _scratch.Selection.StartFrame;
            _scratch.ExtendSelectionTo(_laneAnchorFrame, frame);
            _laneSelecting = true;
            PublishSelection(seekToStart: false);
        }
        else
        {
            _laneAnchorFrame = frame;
            if (!_scratch.Selection.IsEmpty)
            {
                _scratch.ClearSelection();
                PublishSelection(seekToStart: false);
            }
        }

        PreviewSeekAt(host, x);
        e.Handled = true;
    }

    private void ContinueLanePointer(Grid host, MouseEventArgs e)
    {
        if (_scrubbing)
        {
            ContinueScrubInteraction(host, e.GetPosition(host).X);
            e.Handled = true;
            return;
        }

        if (_crossfadeDrag != WaveformView.CrossfadeDragPart.None)
        {
            ContinueCrossfadeDrag(host, e.GetPosition(host));
            e.Handled = true;
            return;
        }

        if (_markerDragging)
        {
            ContinueMarkerDrag(host, e.GetPosition(host));
            e.Handled = true;
            return;
        }

        if (!_laneSeeking)
        {
            return;
        }

        var x = e.GetPosition(host).X;
        var frame = FrameAt(host, x);
        if (!_laneSelecting && Math.Abs(x - _laneDragStartX) >= DragThresholdPx)
        {
            _laneSelecting = true;
        }

        if (_laneSelecting)
        {
            var before = _scratch.Selection;
            _scratch.ExtendSelectionTo(_laneAnchorFrame, frame);
            var next = _scratch.Selection;
            if (next.StartFrame != before.StartFrame || next.EndFrame != before.EndFrame || next.IsEmpty != before.IsEmpty)
            {
                PaintSelectionVisual(next);
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        PreviewSeekAt(host, x);
        e.Handled = true;
    }

    private void EndLanePointer(Grid host, MouseButtonEventArgs e)
    {
        if (_scrubbing)
        {
            FinishScrub(commit: true, ClampScrubFrame(FrameAt(host, e.GetPosition(host).X)));
            UpdateMouseGuideFromEvent(e);
            e.Handled = true;
            return;
        }

        if (_crossfadeDrag != WaveformView.CrossfadeDragPart.None)
        {
            FinishCrossfadeDrag(host);
            UpdateMouseGuideFromEvent(e);
            e.Handled = true;
            return;
        }

        if (_markerDragging)
        {
            FinishMarkerDrag(commit: true);
            if (host.IsMouseCaptured)
            {
                host.ReleaseMouseCapture();
            }

            UpdateMouseGuideFromEvent(e);
            e.Handled = true;
            return;
        }

        if (!_laneSeeking)
        {
            return;
        }

        var wasSelecting = _laneSelecting;
        _laneSeeking = false;
        _laneSelecting = false;
        if (wasSelecting)
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            CommitSeekAt(host, e.GetPosition(host).X);
        }
        if (host.IsMouseCaptured)
        {
            host.ReleaseMouseCapture();
        }

        UpdateMouseGuideFromEvent(e);
        e.Handled = true;
    }

    private void CommitLanePointerIfCaptured()
    {
        if (_scrubbing)
        {
            FinishScrub(commit: true, _scrubPointerFrame);
            SyncMouseGuideAfterCaptureLost();
            return;
        }

        if (_crossfadeDrag != WaveformView.CrossfadeDragPart.None)
        {
            FinishCrossfadeDrag(_seekHost);
            SyncMouseGuideAfterCaptureLost();
            return;
        }

        if (_markerDragging)
        {
            FinishMarkerDrag(commit: false);
            SyncMouseGuideAfterCaptureLost();
            return;
        }

        if (!_laneSeeking)
        {
            return;
        }

        var wasSelecting = _laneSelecting;
        if (!wasSelecting)
        {
            OnSeekRatio(_playRatio);
        }

        _laneSeeking = false;
        _laneSelecting = false;
        if (wasSelecting)
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        SyncMouseGuideAfterCaptureLost();
    }

    private void BeginScrubInteraction(Grid host, double x)
    {
        EndMarkerCommentEdit(commit: true);
        _scrubbing = true;
        _scrubHost = host;
        _scrubHostIdleCursor = host.Cursor;
        host.CaptureMouse();
        host.Cursor = Cursors.ScrollWE;
        _centerScrubX = x;
        var frame = ClampScrubFrame(FrameAt(host, x));
        _scrubPointerFrame = frame;
        if (!ScrubPlayheadFollowsAudio)
        {
            ApplyPlayheadFrame(frame);
            if (_centerLocked)
            {
                CenterViewOnPlayhead();
            }
        }

        ScrubStarted?.Invoke(this, frame);
    }

    private void ContinueScrubInteraction(Grid host, double x)
    {
        host.Cursor = Cursors.ScrollWE;
        if (_centerLocked)
        {
            var width = Math.Max(1d, host.ActualWidth);
            var dx = x - _centerScrubX;
            _centerScrubX = x;
            var origin = ScrubPlayheadFollowsAudio ? _scrubPointerFrame : PlayheadFrame;
            var scrubFrame = ClampScrubFrame(origin + (long)Math.Round(dx / width * ViewSpanFrames));
            if (scrubFrame != origin)
            {
                _scrubPointerFrame = scrubFrame;
                if (!ScrubPlayheadFollowsAudio)
                {
                    ApplyPlayheadFrame(scrubFrame);
                    CenterViewOnPlayhead();
                }

                ScrubPreviewed?.Invoke(this, scrubFrame);
            }

            return;
        }

        var frameAtPointer = ClampScrubFrame(FrameAt(host, x));
        if (ScrubPlayheadFollowsAudio)
        {
            if (frameAtPointer != _scrubPointerFrame)
            {
                _scrubPointerFrame = frameAtPointer;
                ScrubPreviewed?.Invoke(this, frameAtPointer);
            }

            return;
        }

        if (frameAtPointer != PlayheadFrame)
        {
            ApplyPlayheadFrame(frameAtPointer);
            ScrubPreviewed?.Invoke(this, frameAtPointer);
        }
    }

    private void FinishScrub(bool commit, long frame)
    {
        if (!_scrubbing)
        {
            return;
        }

        var host = _scrubHost;
        var idleCursor = _scrubHostIdleCursor;
        _scrubbing = false;
        _scrubHost = null;
        _scrubHostIdleCursor = null;
        if (host is not null)
        {
            if (host.IsMouseCaptured)
            {
                host.ReleaseMouseCapture();
            }

            host.Cursor = idleCursor;
        }

        frame = ScrubPlayheadFollowsAudio
            ? ClampScrubFrame(PlayheadFrame)
            : ClampScrubFrame(_centerLocked ? PlayheadFrame : frame);
        ApplyPlayheadFrame(frame);
        if (_centerLocked)
        {
            CenterViewOnPlayhead();
        }

        ScrubEnded?.Invoke(this, (frame, commit));
    }

    private long ClampScrubFrame(long frame)
    {
        var timeline = TimelineFrames;
        return timeline <= 0 ? 0 : Math.Clamp(frame, 0, timeline - 1);
    }

    private void ApplyPlayheadFrame(long frame)
    {
        var timeline = TimelineFrames;
        ApplyPlayRatio(timeline <= 0 ? 0 : ClampScrubFrame(frame) / (double)timeline);
    }

    private bool TryBeginMarkerInteraction(Grid host, Point pos, MouseButtonEventArgs e)
    {
        if (_crossfadeDraft is { IsActive: true })
        {
            if (_timeLane is not null && _timeLane.TryHitCrossfadeFlag(pos, out var xfFlag))
            {
                BeginCrossfadeDrag(host, xfFlag, e);
                return true;
            }

            if (TryHitSampleLoopHandle(host, pos, out var xfLoopStart))
            {
                BeginCrossfadeDrag(
                    host,
                    xfLoopStart
                        ? WaveformView.CrossfadeDragPart.Start
                        : WaveformView.CrossfadeDragPart.End,
                    e);
                return true;
            }

            // フェード調整中は Pre/Post・サンプルループ以外の旗編集を受け付けない。
            return false;
        }

        if (TryHitMarkerFlag(host, pos, out var markerFrame))
        {
            BeginMarkerFlagPointer(host, markerFrame, pos, e);
            return true;
        }

        if (TryHitRegionFlag(host, pos, out var region))
        {
            BeginRegionFlagPointer(region.Range, e);
            return true;
        }

        if (TryHitSampleLoopHandle(host, pos, out var loopStart))
        {
            BeginLoopEdgePointer(host, loopStart, pos, e);
            return true;
        }

        return false;
    }

    private void BeginCrossfadeDrag(
        Grid host,
        WaveformView.CrossfadeDragPart part,
        MouseButtonEventArgs e)
    {
        _crossfadeDrag = part;
        _crossfadeDragMoved = false;
        host.CaptureMouse();
        host.Cursor = Cursors.SizeWE;
        e.Handled = true;
    }

    private void ContinueCrossfadeDrag(Grid host, Point pos)
    {
        var draft = _crossfadeDraft;
        var frames = TimelineFrames;
        if (draft is not { IsActive: true } || frames <= 0)
        {
            return;
        }

        var frame = FrameAt(host, pos.X);
        if (_crossfadeDrag == WaveformView.CrossfadeDragPart.PostCrossfade)
        {
            var maxPost = Math.Min(Math.Max(0, frames - draft.EndFrame), draft.LoopLength);
            frame = Math.Clamp(frame, draft.StartFrame, draft.StartFrame + maxPost);
            draft.SetPostCrossfade(Math.Max(0, frame - draft.StartFrame), frames);
        }
        else if (_crossfadeDrag == WaveformView.CrossfadeDragPart.PreCrossfade)
        {
            var maxPre = Math.Min(Math.Max(0, draft.StartFrame), draft.LoopLength);
            frame = Math.Clamp(frame, draft.StartFrame - maxPre, draft.StartFrame);
            draft.SetPreCrossfade(Math.Max(0, draft.StartFrame - frame), frames);
        }
        else if (_crossfadeDrag == WaveformView.CrossfadeDragPart.Start)
        {
            frame = Math.Clamp(frame, 0, frames);
            if (draft.AlignLoopEndsToTwentyEight)
            {
                frame = CrossfadeEditState.RoundToAlignStep(frame);
            }

            draft.SetStart(frame, frames);
        }
        else if (_crossfadeDrag == WaveformView.CrossfadeDragPart.End)
        {
            frame = Math.Clamp(frame, 0, frames);
            if (draft.AlignLoopEndsToTwentyEight)
            {
                frame = CrossfadeEditState.RoundToAlignStep(frame);
            }

            draft.SetEnd(frame, frames);
        }
        else
        {
            return;
        }

        _crossfadeDragMoved = true;
        _crossfadeDraftChangeDebounce = true;
        RequestCrossfadeWaveRedraw(immediate: false);
        CrossfadeDraftChanged?.Invoke(this, EventArgs.Empty);
    }

    private void FinishCrossfadeDrag(Grid? host)
    {
        if (_crossfadeDrag == WaveformView.CrossfadeDragPart.None)
        {
            return;
        }

        var moved = _crossfadeDragMoved;
        _crossfadeDrag = WaveformView.CrossfadeDragPart.None;
        _crossfadeDragMoved = false;
        if (host is not null)
        {
            if (host.IsMouseCaptured)
            {
                host.ReleaseMouseCapture();
            }

            host.Cursor = Cursors.Arrow;
        }

        _crossfadeDraftChangeDebounce = moved;
        if (moved)
        {
            RequestCrossfadeWaveRedraw(immediate: false);
        }

        CrossfadeDraftChanged?.Invoke(this, EventArgs.Empty);
    }

    private void BeginRegionFlagPointer(WaveSelection range, MouseButtonEventArgs e)
    {
        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (control)
        {
            if (!_selectedRegions.Add(range))
            {
                _selectedRegions.Remove(range);
            }
        }
        else
        {
            _markerSelection.Clear();
            _selectedRegions.Clear();
            _selectedRegions.Add(range);
        }

        PublishMarkerSelection();
        MarkerSelectionChanged?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private bool TryHitRegionFlag(Grid host, Point pos, out WaveRegion region)
    {
        region = WaveRegion.Empty;
        if (_timeLane is null)
        {
            return false;
        }

        return _timeLane.TryHitRegionFlag(pos, host.ActualWidth, ViewSpanFrames, out region);
    }

    private void BeginMarkerFlagPointer(Grid host, long markerFrame, Point start, MouseButtonEventArgs e)
    {
        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (shift)
        {
            SelectMarkerRangeTo(markerFrame, additive: control);
            e.Handled = true;
            return;
        }

        if (control)
        {
            _markerSelection.ToggleMarker(markerFrame);
            _markerSelection.SetLoopEdges(false, false);
            PublishMarkerSelection();
            MarkerSelectionChanged?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        if (!_markerSelection.SelectedMarkerFrames.Contains(markerFrame))
        {
            _markerSelection.ReplaceMarkers([markerFrame]);
            PublishMarkerSelection();
            MarkerSelectionChanged?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            _markerSelection.SetLoopEdges(
                _markerSelection.LoopStartSelected,
                _markerSelection.LoopEndSelected,
                markerFrame);
        }

        if (!HasSelectedTimelineItems)
        {
            e.Handled = true;
            return;
        }

        BeginMarkerDrag(host, start, markerFrame);
        e.Handled = true;
    }

    private void BeginLoopEdgePointer(Grid host, bool loopStart, Point start, MouseButtonEventArgs e)
    {
        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var loop = _scratch.SampleLoop;
        var anchor = loopStart ? loop.StartFrame : loop.EndFrame;
        if (!control)
        {
            _markerSelection.ReplaceMarkers([], clearLoopEdges: false);
            _markerSelection.SetLoopEdges(loopStart, !loopStart, anchor);
        }
        else
        {
            var nextStart = loopStart ? !_markerSelection.LoopStartSelected : _markerSelection.LoopStartSelected;
            var nextEnd = loopStart ? _markerSelection.LoopEndSelected : !_markerSelection.LoopEndSelected;
            _markerSelection.SetLoopEdges(nextStart, nextEnd, anchor);
        }

        PublishMarkerSelection();
        MarkerSelectionChanged?.Invoke(this, EventArgs.Empty);
        if (!_markerSelection.LoopStartSelected && !_markerSelection.LoopEndSelected && !HasSelectedMarkers)
        {
            e.Handled = true;
            return;
        }

        BeginMarkerDrag(host, start, _markerSelection.Anchor ?? 0);
        e.Handled = true;
    }

    private void SelectMarkerRangeTo(long endFrame, bool additive)
    {
        var startFrame = _markerSelection.ResolveRangeAnchor(endFrame);
        _markerSelection.SelectMarkerRange(startFrame, endFrame, _scratch.Markers, _scratch.SampleLoop, additive);
        PublishMarkerSelection();
        MarkerSelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void BeginMarkerDrag(Grid host, Point start, long primaryFrame)
    {
        _markerDragging = true;
        _markerDragMoved = false;
        _markerDragStart = start;
        _markerDragPrimaryOrigin = primaryFrame;
        _markerDragOrigins = _markerSelection.SelectedMarkerFrames.OrderBy(frame => frame).ToArray();
        _loopDragStart = _markerSelection.LoopStartSelected;
        _loopDragEnd = _markerSelection.LoopEndSelected;
        _loopDragBefore = _scratch.SampleLoop;
        _markerDragBefore = SnapshotPreviewMarkers();
        _markerDragLastDelta = 0;
        TimelineDragStarting?.Invoke(this, EventArgs.Empty);
        host.CaptureMouse();
        host.Cursor = Cursors.SizeWE;
    }

    private void ContinueMarkerDrag(Grid host, Point pos)
    {
        if (!_markerDragging || ApplyTimelineDragDelta is null)
        {
            return;
        }

        var desired = FrameAt(host, pos.X) - _markerDragPrimaryOrigin;
        if (desired == _markerDragLastDelta)
        {
            return;
        }

        var applied = ApplyTimelineDragDelta(
            _markerDragOrigins,
            _loopDragStart,
            _loopDragEnd,
            _loopDragBefore,
            desired);
        _markerDragLastDelta = desired;
        if (applied == 0 && desired != 0)
        {
            // クランプで 0 のときもプレビューを before 基準に戻す。
            RemapSelectedMarkers(_markerDragOrigins, 0);
            _markerSelection.SetLoopEdges(_loopDragStart, _loopDragEnd);
            ReloadPreviewCuesFromPrimary();
            return;
        }

        if (applied != 0)
        {
            _markerDragMoved = true;
        }

        RemapSelectedMarkers(_markerDragOrigins, applied);
        _markerSelection.SetLoopEdges(_loopDragStart, _loopDragEnd);
        ReloadPreviewCuesFromPrimary();
    }

    private void FinishMarkerDrag(bool commit)
    {
        if (!_markerDragging)
        {
            return;
        }

        var markersBefore = _markerDragBefore;
        var loopBefore = _loopDragBefore;
        var moved = _markerDragMoved;
        _markerDragging = false;
        if (_seekHost is not null)
        {
            _seekHost.Cursor = Cursors.Arrow;
        }

        if (!commit || !moved)
        {
            if (ApplyTimelineDragDelta is not null)
            {
                _ = ApplyTimelineDragDelta(
                    _markerDragOrigins,
                    _loopDragStart,
                    _loopDragEnd,
                    _loopDragBefore,
                    0);
            }

            RemapSelectedMarkers(_markerDragOrigins, 0);
            _markerSelection.SetLoopEdges(_loopDragStart, _loopDragEnd);
            ReloadPreviewCuesFromPrimary();
            ResetMarkerDragState();
            TimelineDragCancelled?.Invoke(this, EventArgs.Empty);
            return;
        }

        ResetMarkerDragState();
        TimelineLayoutCommitted?.Invoke(this, (markersBefore, loopBefore));
    }

    private void ResetMarkerDragState()
    {
        _markerDragMoved = false;
        _markerDragOrigins = [];
        _markerDragBefore = [];
        _loopDragBefore = WaveSelection.Empty;
        _loopDragStart = false;
        _loopDragEnd = false;
        _markerDragLastDelta = 0;
    }

    private MarkerSnapshot[] SnapshotPreviewMarkers()
    {
        var markers = _scratch.Markers;
        var snaps = new MarkerSnapshot[markers.Count];
        for (var i = 0; i < markers.Count; i++)
        {
            snaps[i] = new MarkerSnapshot(markers[i].Frame, markers[i].Comment);
        }

        return snaps;
    }

    private bool TryHitMarkerFlag(Grid host, Point pos, out long frame)
    {
        frame = 0;
        if (_scratch.Markers.Count == 0)
        {
            return false;
        }

        var markerH = DesignMetrics.MarkerLaneRowHeight;
        if (pos.Y < 0 || pos.Y > markerH)
        {
            return false;
        }

        for (var i = _scratch.Markers.Count - 1; i >= 0; i--)
        {
            var marker = _scratch.Markers[i];
            if (!TryGetMarkerFlagBox(host, marker, out var box))
            {
                continue;
            }

            if (box.Contains(pos))
            {
                frame = marker.Frame;
                return true;
            }
        }

        return false;
    }

    private bool TryGetMarkerFlagBox(Grid host, WaveMarker marker, out Rect box)
    {
        box = default;
        if (_timeLane is null)
        {
            return false;
        }

        var width = host.ActualWidth;
        var viewSpan = ViewSpanFrames;
        if (width < 2 || viewSpan <= 0)
        {
            return false;
        }

        if (marker.Frame < _viewStart - 1 || marker.Frame > _viewStart + viewSpan + 1)
        {
            return false;
        }

        var markerH = DesignMetrics.MarkerLaneRowHeight;
        var pixelsPerDip = UiDpi.Get(host).PixelsPerDip;
        var padX = 3.0;
        var timeline = Math.Max(0, _scratch.TimelineFrames);
        var split = _scratch.HasRegions;
        var x = (marker.Frame - _viewStart) / viewSpan * width;
        var id = marker.Id.ToString(CultureInfo.InvariantCulture);
        var label = WpfControlHelpers.MonoRegularText(
            id,
            10,
            WpfControlHelpers.FrozenBrush(Theme.Get("MarkerLabelForeBrush")),
            pixelsPerDip);
        var boxW = Math.Ceiling(label.Width + padX * 2);
        var growLeft = WaveformView.MarkerFlagGrowsLeft(marker.Frame, timeline);
        var left = growLeft ? x - boxW : x;
        var xs = WpfControlHelpers.SnapDeviceCenter(x, pixelsPerDip);
        var inset = WpfControlHelpers.DeviceHairline(pixelsPerDip) * 0.5;
        box = WaveformView.LaneFlagRect(left, boxW, markerH, split, top: false);
        box = WaveformView.AlignFlagToStem(box, xs, growLeft, inset);
        return true;
    }

    /// <summary>
    /// エディタの <see cref="WaveformView.TryBeginRenameMarker"/> と同じ対象。
    /// 再生位置のマーカー、無ければ選択中の 1 本。
    /// </summary>
    public bool TryBeginRenameMarker()
    {
        long? frame = null;
        if (_scratch.HasMarkerAt(PlayheadFrame))
        {
            frame = PlayheadFrame;
        }
        else if (_markerSelection.SelectedMarkerFrames.Count == 1)
        {
            foreach (var selected in _markerSelection.SelectedMarkerFrames)
            {
                frame = selected;
                break;
            }
        }

        return frame is long target && TryBeginRenameMarkerAt(target);
    }

    public bool TryBeginRenameMarkerAt(long frame)
    {
        WaveMarker? found = null;
        foreach (var marker in _scratch.Markers)
        {
            if (marker.Frame == frame)
            {
                found = marker;
                break;
            }
        }

        if (found is not { } hit)
        {
            return false;
        }

        _markerSelection.ReplaceMarkers([hit.Frame]);
        PublishMarkerSelection();
        MarkerSelectionChanged?.Invoke(this, EventArgs.Empty);
        BeginMarkerCommentEdit(hit);
        return true;
    }

    public bool CancelMarkerCommentEdit()
    {
        if (!IsEditingMarkerComment)
        {
            return false;
        }

        EndMarkerCommentEdit(commit: false);
        return true;
    }

    private bool IsCommentEditorSource(object? source)
    {
        if (_commentEditor is null || source is not DependencyObject node)
        {
            return false;
        }

        return ReferenceEquals(node, _commentEditor) || _commentEditor.IsAncestorOf(node);
    }

    private void BeginMarkerCommentEdit(WaveMarker marker)
    {
        _commentEditor ??= CreateMarkerCommentEditor();
        if (_seekHost is not null && !_seekHost.Children.Contains(_commentEditor))
        {
            _seekHost.Children.Add(_commentEditor);
        }

        _commentEditFrame = marker.Frame;
        _timeLane?.SetCommentEditFrame(marker.Frame);
        _commentEditor.Text = marker.Comment ?? string.Empty;
        PlaceMarkerCommentEditor(marker.Frame);
        _commentEditor.Visibility = Visibility.Visible;
        _commentEditor.Focus();
        _commentEditor.SelectAll();
    }

    private void PlaceMarkerCommentEditor(long frame)
    {
        if (_commentEditor is null || _seekHost is null)
        {
            return;
        }

        WaveMarker? marker = null;
        foreach (var item in _scratch.Markers)
        {
            if (item.Frame == frame)
            {
                marker = item;
                break;
            }
        }

        Rect flag = default;
        if (marker is { } hit)
        {
            TryGetMarkerFlagBox(_seekHost, hit, out flag);
        }

        if (flag.Width < 8)
        {
            var width = Math.Max(1, _seekHost.ActualWidth);
            var viewSpan = Math.Max(1, ViewSpanFrames);
            var x = (frame - _viewStart) / viewSpan * width;
            var boxW = 24d;
            var growLeftFallback = WaveformView.MarkerFlagGrowsLeft(frame, Math.Max(0, _scratch.TimelineFrames));
            flag = WaveformView.LaneFlagRect(
                growLeftFallback ? x - boxW : x,
                boxW,
                DesignMetrics.MarkerLaneRowHeight,
                _scratch.HasRegions,
                top: false);
        }

        const double commentGap = 2;
        var growLeft = WaveformView.MarkerFlagGrowsLeft(frame, Math.Max(0, _scratch.TimelineFrames));
        var hostWidth = Math.Max(1, _seekHost.ActualWidth);
        double editorX;
        double editorWidth;
        if (growLeft)
        {
            editorWidth = Math.Clamp(160, 80, Math.Max(40, flag.X - commentGap));
            editorX = flag.X - commentGap - editorWidth;
            if (editorX < 0)
            {
                editorX = 0;
                editorWidth = Math.Max(40, flag.X - commentGap - editorX);
            }
        }
        else
        {
            editorX = flag.Right + commentGap;
            editorWidth = Math.Clamp(160, 80, Math.Max(80, hostWidth - editorX));
        }

        _commentEditor.Width = editorWidth;
        _commentEditor.Height = Math.Max(12, flag.Height);
        _commentEditor.Margin = new Thickness(editorX, flag.Y, 0, 0);
        _commentEditor.HorizontalAlignment = HorizontalAlignment.Left;
        _commentEditor.VerticalAlignment = VerticalAlignment.Top;
    }

    private TextBox CreateMarkerCommentEditor()
    {
        var editor = new TextBox
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11,
            Padding = new Thickness(3, 0, 3, 0),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            VerticalContentAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        editor.SetResourceReference(StyleProperty, "DarkTextBoxStyle");
        editor.SetResourceReference(Control.ForegroundProperty, "PrimaryForeBrush");
        editor.SetResourceReference(Control.BackgroundProperty, "TimelineWellBackBrush");
        editor.SetResourceReference(Control.BorderBrushProperty, "MarkerBrush");
        editor.SetResourceReference(TextBox.CaretBrushProperty, "PrimaryForeBrush");
        editor.KeyDown += (_, e) =>
        {
            if (ImeComposition.IsComposing)
            {
                return;
            }

            if (e.Key == Key.Enter)
            {
                EndMarkerCommentEdit(commit: true);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                EndMarkerCommentEdit(commit: false);
                e.Handled = true;
            }
        };
        editor.LostFocus += (_, _) => EndMarkerCommentEdit(commit: true);
        Panel.SetZIndex(editor, 10);
        return editor;
    }

    private void EndMarkerCommentEdit(bool commit)
    {
        if (_endingCommentEdit || _commentEditor is null || _commentEditor.Visibility != Visibility.Visible)
        {
            return;
        }

        if (ImeComposition.IsComposing)
        {
            return;
        }

        _endingCommentEdit = true;
        try
        {
            var frame = _commentEditFrame;
            var text = _commentEditor.Text;
            _commentEditor.Visibility = Visibility.Collapsed;
            _commentEditFrame = -1;
            _timeLane?.SetCommentEditFrame(-1);
            if (commit && frame >= 0)
            {
                MarkerCommentCommitted?.Invoke(this, (frame, text.Trim()));
            }

            ClearMarkerSelection();
            Focus();
        }
        finally
        {
            _endingCommentEdit = false;
        }
    }

    private bool TryHitSampleLoopHandle(Grid host, Point pos, out bool loopStart)
    {
        loopStart = false;
        if (_timeLane is null)
        {
            return false;
        }

        return _timeLane.TryHitSampleLoopHandle(
            pos,
            host.ActualWidth,
            host.ActualHeight,
            ViewSpanFrames,
            out loopStart);
    }

    public bool CancelMarkerInteraction()
    {
        if (_crossfadeDrag != WaveformView.CrossfadeDragPart.None)
        {
            FinishCrossfadeDrag(_seekHost);
            return true;
        }

        if (_markerDragging)
        {
            FinishMarkerDrag(commit: false);
            if (_seekHost?.IsMouseCaptured == true)
            {
                _seekHost.ReleaseMouseCapture();
            }

            return true;
        }

        return ClearMarkerSelection();
    }

    private void SelectSpanAt(long frame, bool extend)
    {
        var range = _scratch.DoubleClickSpanAt(frame);
        if (range.IsEmpty)
        {
            return;
        }

        if (extend && !_pointerDownSelection.IsEmpty)
        {
            _scratch.SetSelection(_pointerDownSelection.Union(range));
            PublishSelection(seekToStart: false);
            return;
        }

        _scratch.SetSelection(range);
        _pendingSelectionPrerollJump = true;
        var loop = _scratch.SampleLoop;
        var isLoopSpan = !loop.IsEmpty
            && range.StartFrame == loop.StartFrame
            && range.EndFrame == loop.EndFrame;
        var cursor = range.StartFrame;
        if (isLoopSpan && _mixer is not null)
        {
            var preroll = (long)_mixer.SampleRate * 3L;
            cursor = range.Length < preroll ? range.StartFrame : range.EndFrame - preroll;
        }

        PaintSelectionVisual(_scratch.Selection);
        var timeline = Math.Max(0, _scratch.TimelineFrames);
        ApplyPlayRatio(timeline <= 0 ? 0 : cursor / (double)timeline);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void PreviewSeekAt(FrameworkElement host, double x)
    {
        var timeline = Math.Max(0, _scratch.TimelineFrames);
        var frame = FrameAt(host, x);
        var ratio = timeline <= 0 ? 0 : frame / (double)timeline;
        _seekTrail.ClearOppositeIfDirectionChanged(frame);
        ApplyPlayRatio(ratio);
    }

    private void CommitSeekAt(FrameworkElement host, double x)
    {
        var timeline = Math.Max(0, _scratch.TimelineFrames);
        var ratio = timeline <= 0 ? 0 : FrameAt(host, x) / (double)timeline;
        OnSeekRatio(ratio);
    }

    private void OnSeekRatio(double ratio)
    {
        ApplyPlayRatio(ratio);
        SeekRatioChanged?.Invoke(this, ratio);
    }

    private void ApplyPlayRatio(double ratio)
    {
        _playRatio = Math.Clamp(ratio, 0, 1);
        if (_spanOverlay is not null)
        {
            _spanOverlay.PlayRatio = _playRatio;
        }
    }

    private static RoundedButton MakeActionButton(string content, Action click, bool accent)
    {
        var button = new RoundedButton
        {
            Content = content,
            Padding = new Thickness(4, 0, 4, 0),
            Width = DesignMetrics.LayerMusicLaneButtonWidth,
            Height = DesignMetrics.LayerMusicLaneButtonHeight,
            MinWidth = DesignMetrics.LayerMusicLaneButtonWidth,
            MinHeight = DesignMetrics.LayerMusicLaneButtonHeight,
            MaxHeight = DesignMetrics.LayerMusicLaneButtonHeight,
            FontWeight = FontWeights.SemiBold,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            // クリックでフォーカスが残ると Clear の FocusFill が乗り、M オフでも赤塗りに見える。
            Focusable = false,
        };
        if (accent)
        {
            ActionButtonLooks.ApplyAccent(button);
        }
        else
        {
            ActionButtonLooks.ApplyClear(button);
        }

        button.Click += (_, _) => click();
        return button;
    }

    private static void SetControlsEnabled(SlotChrome chrome, bool on)
    {
        chrome.MuteButton.IsEnabled = on;
        chrome.SoloButton.IsEnabled = on;
        chrome.FadeInButton.IsEnabled = on;
        chrome.FadeOutButton.IsEnabled = on;
        chrome.MaxButton.IsEnabled = on;
        chrome.MinButton.IsEnabled = on;
        chrome.VolBox.IsEnabled = on;
    }

    private void UpdateAllFaderButtons()
    {
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            UpdateFaderButtons(i);
        }
    }

    private void UpdateFaderButtons(int i)
    {
        var chrome = _slots[i];
        if (_mixer is null || !_mixer.TryGetSlot(i, out _, out var fader, out _, out _, out _))
        {
            return;
        }

        var hi = fader >= 1f - LayerMusicMixer.FaderEpsilon;
        var lo = fader <= LayerMusicMixer.FaderEpsilon;
        chrome.FadeInButton.IsEnabled = !hi;
        chrome.MaxButton.IsEnabled = !hi;
        chrome.FadeOutButton.IsEnabled = !lo;
        chrome.MinButton.IsEnabled = !lo;
    }

    private void RefreshWaveOpacity(int i)
    {
        if (_mixer is null || !_mixer.TryGetSlot(i, out _, out var fader, out _, out var mute, out var solo))
        {
            return;
        }

        UpdateWaveOpacity(i, fader, mute, solo);
    }

    private void UpdateWaveOpacity(int i, float fader, bool mute, bool solo)
    {
        if (_mixer is null)
        {
            return;
        }

        var anySolo = false;
        for (var s = 0; s < LayerMusicMixer.MaxSlots; s++)
        {
            if (_mixer.TryGetSlot(s, out _, out _, out _, out _, out var slotSolo) && slotSolo)
            {
                anySolo = true;
                break;
            }
        }

        var audible = !mute && (!anySolo || solo);
        _slots[i].Wave.WaveOpacity = WaveOpacityFor(fader, audible);
    }

    /// <summary>
    /// 可聴レーンはフェード音量、無効レーン（ミュート／ソロ外）は MIN と同じ濃さ。
    /// </summary>
    internal static double WaveOpacityFor(float fader, bool audible)
    {
        var gain = audible ? LayerMusicMixer.PracticalGain(fader) : 0f;
        return WaveMinOpacity + ((WaveMaxOpacity - WaveMinOpacity) * Math.Clamp(gain, 0, 1));
    }

    private void TickFades()
    {
        if (_mixer is null)
        {
            _fadeTimer.Stop();
            return;
        }

        var any = false;
        var now = DateTime.UtcNow;
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            if (!_fadeActive[i] || _fadeEffectiveSec[i] is not { } sec || sec <= 0)
            {
                continue;
            }

            any = true;
            var t = (float)((now - _fadeStartUtc[i]).TotalSeconds / sec);
            if (t >= 1f)
            {
                _mixer.SetFader(i, _fadeTo[i]);
                _fadeActive[i] = false;
                _fadeEffectiveSec[i] = null;
                UpdateFadeToastText(i, _fadeTo[i]);
                HideFadeToast(i, instant: false);
                UpdateFaderButtons(i);
                RefreshWaveOpacity(i);
                continue;
            }

            var v = _fadeFrom[i] + (_fadeTo[i] - _fadeFrom[i]) * Math.Clamp(t, 0f, 1f);
            _mixer.SetFader(i, v);
            UpdateFadeToastText(i, v);
            UpdateFaderButtons(i);
            RefreshWaveOpacity(i);
        }

        if (!any)
        {
            _fadeTimer.Stop();
        }

        SlotStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowFadeToast(int slot, float fader)
    {
        if ((uint)slot >= _slots.Length)
        {
            return;
        }

        _fadeToastHoldUntilUtc[slot] = DateTime.MinValue;
        var text = LayerMusicMixer.FormatFadeToastDisplay(LayerMusicMixer.PracticalGain(fader));
        _slots[slot].FadeToast.ShowSticky(text);
    }

    private void UpdateFadeToastText(int slot, float fader)
    {
        if ((uint)slot >= _slots.Length)
        {
            return;
        }

        var text = LayerMusicMixer.FormatFadeToastDisplay(LayerMusicMixer.PracticalGain(fader));
        var toast = _slots[slot].FadeToast;
        if (toast.IsOpen)
        {
            toast.Text = text;
        }
    }

    private void HideFadeToast(int slot, bool instant)
    {
        if ((uint)slot >= _slots.Length)
        {
            return;
        }

        var toast = _slots[slot].FadeToast;
        if (!toast.IsOpen && _fadeToastHoldUntilUtc[slot] == DateTime.MinValue)
        {
            return;
        }

        if (instant)
        {
            _fadeToastHoldUntilUtc[slot] = DateTime.MinValue;
            toast.Hide(instant: true);
            return;
        }

        // 0% / 100% 到達後は 1 秒見せてからティントαでフェードアウト。
        _fadeToastHoldUntilUtc[slot] = DateTime.UtcNow + TimeSpan.FromSeconds(1);
        if (!_fadeToastHoldTimer.IsEnabled)
        {
            _fadeToastHoldTimer.Start();
        }
    }

    private void TickFadeToastHolds()
    {
        var now = DateTime.UtcNow;
        var any = false;
        for (var i = 0; i < LayerMusicMixer.MaxSlots; i++)
        {
            var until = _fadeToastHoldUntilUtc[i];
            if (until == DateTime.MinValue)
            {
                continue;
            }

            if (now < until)
            {
                any = true;
                continue;
            }

            _fadeToastHoldUntilUtc[i] = DateTime.MinValue;
            _slots[i].FadeToast.Hide(instant: false);
        }

        if (!any)
        {
            _fadeToastHoldTimer.Stop();
        }
    }

    private void PaintLaneButtons(SlotChrome chrome, bool mute, bool solo)
    {
        ActionButtonLooks.ApplyAccent(chrome.FadeInButton);
        ActionButtonLooks.ApplyClear(chrome.FadeOutButton);
        ActionButtonLooks.ApplyClear(chrome.MinButton);
        ActionButtonLooks.ApplyAccent(chrome.MaxButton);
        if (solo)
        {
            ActionButtonLooks.ApplyOrangeOn(chrome.SoloButton);
        }
        else
        {
            ActionButtonLooks.ApplyOrange(chrome.SoloButton);
        }

        if (mute)
        {
            ActionButtonLooks.ApplyRedOn(chrome.MuteButton);
        }
        else
        {
            ActionButtonLooks.ApplyClear(chrome.MuteButton);
            // クリック後フォーカスが残っても、オフの M は塗りなしのままにする。
            chrome.MuteButton.FocusBackColor = Theme.Get("ClearButtonFillBrush");
        }
        chrome.FadeToast.FontFamily = new FontFamily("Consolas");
        chrome.FadeToast.FontSize = DesignMetrics.LayerMusicFadeToastFontSize;
    }

    private static Brush Brush(string key) => WpfControlHelpers.FrozenBrush(Theme.Get(key));

    private bool IsPointerDragging => _laneSeeking || _scrubbing || _markerDragging;

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        UpdateMouseGuideFromEvent(e);
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        UpdateMouseGuideFromEvent(e);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!IsPointerDragging)
        {
            ClearMouseGuide();
            ApplyMouseGuideOverlay();
        }
    }

    private void SyncMouseGuideAfterCaptureLost()
    {
        if (!IsMouseOver)
        {
            ClearMouseGuide();
            ApplyMouseGuideOverlay();
        }
    }

    private void UpdateMouseGuideFromEvent(MouseEventArgs e)
    {
        if (_spanOverlay is null || _spanOverlay.ActualWidth <= 1 || _spanOverlay.ActualHeight <= 1)
        {
            ClearMouseGuide();
            ApplyMouseGuideOverlay();
            return;
        }

        var pos = e.GetPosition(_spanOverlay);
        var width = _spanOverlay.ActualWidth;
        var height = _spanOverlay.ActualHeight;
        if (IsPointerDragging)
        {
            _pointerX = Math.Clamp(pos.X, 0, width);
        }
        else if (pos.X >= 0 && pos.X <= width && pos.Y >= 0 && pos.Y <= height)
        {
            _pointerX = pos.X;
        }
        else
        {
            ClearMouseGuide();
        }

        ApplyMouseGuideOverlay();
    }

    private void ClearMouseGuide() => _pointerX = null;

    private bool IsGuideOverSelection(double x)
    {
        var selection = _scratch.Selection;
        var span = ViewSpanFrames;
        if (_spanOverlay is null
            || _scratch.TimelineFrames <= 0
            || selection.IsEmpty
            || span <= 0
            || _spanOverlay.ActualWidth <= 1)
        {
            return false;
        }

        var width = _spanOverlay.ActualWidth;
        var x0 = (selection.StartFrame - _viewStart) / span * width;
        var x1 = (selection.EndFrame - _viewStart) / span * width;
        return x >= x0 && x < x1;
    }

    private void ApplyMouseGuideOverlay()
    {
        if (_pointerX is not double mx
            || _spanOverlay is null
            || _scratch.TimelineFrames <= 0
            || _spanOverlay.ActualWidth <= 1
            || mx < 0
            || mx > _spanOverlay.ActualWidth)
        {
            if (_mouseGuideBar.Visibility != Visibility.Collapsed)
            {
                _mouseGuideBar.Visibility = Visibility.Collapsed;
            }

            _appliedGuideX = double.NaN;
            _guideOverSelection = false;
            _mouseGuideBar.Fill = _mouseGuideBrush;
            return;
        }

        var over = IsGuideOverSelection(mx);
        var brush = over
            ? (_mouseGuideOnSelectionBrush ?? _mouseGuideBrush)
            : _mouseGuideBrush;
        var moved = double.IsNaN(_appliedGuideX) || Math.Abs(_appliedGuideX - mx) >= MouseGuideMoveEpsilonPx;
        if (!moved
            && over == _guideOverSelection
            && ReferenceEquals(_mouseGuideBar.Fill, brush)
            && _mouseGuideBar.Visibility == Visibility.Visible)
        {
            return;
        }

        _appliedGuideX = mx;
        _mouseGuideTransform.X = mx;
        _mouseGuideBar.Visibility = Visibility.Visible;
        if (!ReferenceEquals(_mouseGuideBar.Fill, brush))
        {
            _mouseGuideBar.Fill = brush;
        }

        _guideOverSelection = over;
    }

    internal void SetPointerXForTest(double? x)
    {
        _pointerX = x;
        ApplyMouseGuideOverlay();
    }

    internal Visibility MouseGuideVisibilityForTest => _mouseGuideBar.Visibility;

    internal Brush? MouseGuideFillForTest => _mouseGuideBar.Fill;

    internal double MouseGuideXForTest => _mouseGuideTransform.X;

    private static string SlotLabel(AudioDocument? doc, int index)
    {
        if (doc?.SourcePath is { Length: > 0 } path)
        {
            return IoPath.GetFileName(path);
        }

        return $"Slot {index + 1}";
    }

    private readonly struct SlotChrome(
        FrameworkElement root,
        Border divider,
        Border indexBadge,
        TextBlock indexText,
        LayerMusicDbScale dbScale,
        TextBlock nameText,
        TextBox volBox,
        LayerMusicWaveStrip wave,
        Grid waveHost,
        AcrylicToastHost fadeToast,
        FrameworkElement controlsRow,
        RoundedButton fadeInButton,
        RoundedButton fadeOutButton,
        RoundedButton minButton,
        RoundedButton maxButton,
        RoundedButton soloButton,
        RoundedButton muteButton)
    {
        public FrameworkElement Root { get; } = root;
        public Border Divider { get; } = divider;
        public Border IndexBadge { get; } = indexBadge;
        public TextBlock IndexText { get; } = indexText;
        public LayerMusicDbScale DbScale { get; } = dbScale;
        public TextBlock NameText { get; } = nameText;
        public TextBox VolBox { get; } = volBox;
        public LayerMusicWaveStrip Wave { get; } = wave;
        public Grid WaveHost { get; } = waveHost;
        public AcrylicToastHost FadeToast { get; } = fadeToast;
        public FrameworkElement ControlsRow { get; } = controlsRow;
        public RoundedButton FadeInButton { get; } = fadeInButton;
        public RoundedButton FadeOutButton { get; } = fadeOutButton;
        public RoundedButton MinButton { get; } = minButton;
        public RoundedButton MaxButton { get; } = maxButton;
        public RoundedButton SoloButton { get; } = soloButton;
        public RoundedButton MuteButton { get; } = muteButton;
    }
}
