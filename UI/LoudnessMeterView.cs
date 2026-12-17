using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

/// <summary>スペアナ左のラウドネス。再生中は出力のリアルタイム、停止中は波形全体。</summary>
internal sealed class LoudnessMeterView : Grid
{
    private static readonly FontFamily Mono = new("Consolas");
    private const double LineFontSize = 12;

    private readonly LoudnessMeterEngine _engine = new();
    private readonly float[] _left = new float[8192];
    private readonly float[] _right = new float[8192];
    private readonly TextBlock _shortCaption;
    private readonly TextBlock _integratedCaption;
    private readonly TextBlock _momentaryCaption;
    private readonly TextBlock _lraCaption;
    private readonly TextBlock _truePeakCaption;
    private readonly TextBlock _shortUnit;
    private readonly TextBlock _integratedUnit;
    private readonly TextBlock _momentaryUnit;
    private readonly TextBlock _lraUnit;
    private readonly TextBlock _truePeakUnit;
    private readonly Border _shortValueBox;
    private readonly Border _integratedValueBox;
    private readonly Border _momentaryValueBox;
    private readonly Border _lraValueBox;
    private readonly Border _truePeakValueBox;
    private readonly TextBlock _shortValue;
    private readonly TextBlock _integratedValue;
    private readonly TextBlock _momentaryValue;
    private readonly TextBlock _lraValue;
    private readonly TextBlock _truePeakValue;
    private readonly object _offlineGate = new();
    private LoudnessSnapshot _lastSnap = LoudnessSnapshot.Idle;
    private LoudnessSnapshot? _offline;
    private object? _offlineSamples;
    private int _offlineRevision = int.MinValue;
    private int _offlineSampleCount = -1;
    private int _offlineGen;
    private bool _offlinePending;
    private bool _offlineMode = true;
    private float _previewLinear = 1f;
    private LoudnessSnapshot? _frameGainPreview;
    private int _frameGainPreviewGen;
    private bool _hasSelectionLoudness;
    private FileLoudness _selectionLoudness;
    private bool _paintedSelectionAverage;
    /// <summary>Document 無しでも停止表示を Idle に戻さない（F3 ミックス計測用）。</summary>
    private bool _heldOfflineWithoutDocument;
    private AudioDocument? _displayDocument;
    private AudioDocument? _document;
    private Brush _safeBrush = Brushes.Transparent;
    private Brush _cautionBrush = Brushes.Transparent;
    private Brush _dangerBrush = Brushes.Transparent;
    private Brush _idleBrush = Brushes.Transparent;
    private Brush _chipFore = Brushes.Black;
    private Brush _safeChipBrush = Brushes.Transparent;
    private Brush _cautionChipBrush = Brushes.Transparent;
    private Brush _dangerChipBrush = Brushes.Transparent;

    public LoudnessMeterView()
    {
        Width = DesignMetrics.LoudnessMeterWidth;
        MinWidth = DesignMetrics.LoudnessMeterWidth;
        Height = DesignMetrics.SpectrumHeight;
        VerticalAlignment = VerticalAlignment.Stretch;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        ClipToBounds = false;

        (_shortValueBox, _shortValue) = MetricValue();
        (_integratedValueBox, _integratedValue) = MetricValue();
        (_momentaryValueBox, _momentaryValue) = MetricValue();
        (_lraValueBox, _lraValue) = MetricValue();
        (_truePeakValueBox, _truePeakValue) = MetricValue();
        _shortCaption = Chrome();
        _integratedCaption = Chrome();
        _momentaryCaption = Chrome();
        _lraCaption = Chrome();
        _truePeakCaption = Chrome();
        _shortUnit = Chrome();
        _integratedUnit = Chrome();
        _momentaryUnit = Chrome();
        _lraUnit = Chrome();
        _truePeakUnit = Chrome();

        var metrics = new Grid
        {
            Margin = new Thickness(DesignMetrics.LoudnessMeterCharWidth, 0, DesignMetrics.LoudnessMeterCharWidth, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var i = 0; i < 5; i++)
        {
            metrics.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        AddMetric(metrics, 0, _shortCaption, _shortValueBox, _shortUnit);
        AddMetric(metrics, 1, _integratedCaption, _integratedValueBox, _integratedUnit);
        AddMetric(metrics, 2, _momentaryCaption, _momentaryValueBox, _momentaryUnit);
        AddMetric(metrics, 3, _lraCaption, _lraValueBox, _lraUnit);
        AddMetric(metrics, 4, _truePeakCaption, _truePeakValueBox, _truePeakUnit);
        Children.Add(metrics);

        ApplyLocalizedText();
        ApplyTargetFromSettings();
        ApplySnapshot(LoudnessSnapshot.Idle, offline: true);
    }

    public AudioPlayer? Player { get; set; }

    public AudioDocument? Document
    {
        get => _document;
        set
        {
            if (ReferenceEquals(_document, value))
            {
                return;
            }

            _document = value;
            _heldOfflineWithoutDocument = false;
            _previewLinear = 1f;
            InvalidateOffline();
            RefreshOffline();
        }
    }

    /// <summary>再生中の最終値を停止表示として残す（再計測しない）。</summary>
    public void HoldLiveAsOffline()
    {
        _heldOfflineWithoutDocument = true;
        ApplySnapshot(_lastSnap, offline: true);
    }

    /// <summary>Document 無しで停止中スナップショットを載せる（F3 の Vol. 付きミックスなど）。</summary>
    public void ApplyOfflineSnapshot(LoudnessSnapshot snap)
    {
        _document = null;
        _heldOfflineWithoutDocument = true;
        InvalidateOffline();
        ApplySnapshot(snap, offline: true);
    }

    /// <summary>停止中メーターを今の波形で測り直す。同じバッファへの上書きも SampleRevision で検知する。</summary>
    public void RefreshOffline()
    {
        if (IsLivePlayback())
        {
            return;
        }

        RefreshStopped();
    }

    /// <summary>
    /// 複数選択の5項目平均。停止中だけ表示する。null で文書の計測値に戻す。
    /// </summary>
    public void SetSelectionLoudness(FileLoudness? loudness)
    {
        if (loudness is not FileLoudness next)
        {
            if (!_hasSelectionLoudness)
            {
                return;
            }

            _hasSelectionLoudness = false;
            PaintSnapshot(_lastSnap, _offlineMode);
            return;
        }

        if (_hasSelectionLoudness && _selectionLoudness.SameAs(next))
        {
            return;
        }

        _hasSelectionLoudness = true;
        _selectionLoudness = next;
        PaintSnapshot(_lastSnap, _offlineMode);
    }

    /// <summary>V プレビュー用。再生中は出力側がゲイン済みなので、停止中の塗りだけ動かす。</summary>
    public void SetPreviewLinearGain(float linear)
    {
        if (!float.IsFinite(linear) || linear < 0f)
        {
            linear = 0f;
        }

        if (Math.Abs(_previewLinear - linear) < 1e-7f)
        {
            return;
        }

        _previewLinear = linear;
        if (!IsLivePlayback())
        {
            PaintSnapshot(_lastSnap, _offlineMode);
        }
    }

    /// <summary>
    /// フレームごとのプレビューゲインで停止中メーターを測り直す（音量カーブ編集のドラッグ後など）。
    /// </summary>
    public void RefreshOfflineWithFrameGain(Func<long, float> frameGain)
    {
        ArgumentNullException.ThrowIfNull(frameGain);
        if (IsLivePlayback())
        {
            return;
        }

        var document = _document;
        if (document is null)
        {
            return;
        }

        var gen = ++_frameGainPreviewGen;
        var samples = document.Interleaved;
        var used = Math.Clamp(document.SampleCount, 0, samples.Length);
        var rate = document.SampleRate;
        var channels = document.Channels;
        var target = _engine.TargetLufs;
        Task.Run(() =>
        {
            LoudnessSnapshot snap;
            try
            {
                snap = LoudnessMeterEngine.MeasureFile(
                    samples,
                    channels,
                    rate,
                    target,
                    used,
                    progress: null,
                    frameGain: frameGain);
            }
            catch (Exception ex) when (ex is ArgumentException
                                           or InvalidOperationException
                                           or IndexOutOfRangeException)
            {
                snap = LoudnessSnapshot.Idle with { TargetLufs = target };
            }

            Dispatcher.BeginInvoke(
                () =>
                {
                    if (gen != _frameGainPreviewGen || IsLivePlayback())
                    {
                        return;
                    }

                    _frameGainPreview = snap;
                    _previewLinear = 1f;
                    ApplySnapshot(snap, offline: true);
                },
                DispatcherPriority.Background);
        });
    }

    /// <summary>
    /// 差し替え済み PCM（ピッチカーブ編集プレビューなど）で停止中メーターを測り直す。
    /// </summary>
    public void RefreshOfflineWithPreviewSamples(float[] interleaved, int channels, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(interleaved);
        if (IsLivePlayback())
        {
            return;
        }

        channels = Math.Max(1, channels);
        sampleRate = Math.Max(1000, sampleRate);
        var gen = ++_frameGainPreviewGen;
        var used = interleaved.Length;
        var target = _engine.TargetLufs;
        Task.Run(() =>
        {
            LoudnessSnapshot snap;
            try
            {
                snap = LoudnessMeterEngine.MeasureFile(
                    interleaved,
                    channels,
                    sampleRate,
                    target,
                    used);
            }
            catch (Exception ex) when (ex is ArgumentException
                                           or InvalidOperationException
                                           or IndexOutOfRangeException)
            {
                snap = LoudnessSnapshot.Idle with { TargetLufs = target };
            }

            Dispatcher.BeginInvoke(
                () =>
                {
                    if (gen != _frameGainPreviewGen || IsLivePlayback())
                    {
                        return;
                    }

                    _frameGainPreview = snap;
                    _previewLinear = 1f;
                    ApplySnapshot(snap, offline: true);
                },
                DispatcherPriority.Background);
        });
    }

    /// <summary>フレームゲインプレビューを捨て、通常の停止中計測へ戻す。</summary>
    public void ClearFrameGainPreview()
    {
        _frameGainPreviewGen++;
        _frameGainPreview = null;
        _previewLinear = 1f;
        if (!IsLivePlayback())
        {
            RefreshOffline();
        }
    }

    /// <summary>V 確定直前。プレビューを表示値に焼き、再計測が終わるまで塗りを戻さない。</summary>
    public void CommitPreview()
    {
        if (Math.Abs(_previewLinear - 1f) < 1e-7f)
        {
            return;
        }

        _lastSnap = LoudnessMeterEngine.ApplyLinearGain(_lastSnap, _previewLinear);
        _previewLinear = 1f;
        if (!IsLivePlayback())
        {
            PaintSnapshot(_lastSnap, _offlineMode);
        }
    }

    public void ApplyLocalizedText()
    {
        _shortCaption.Text = UiStrings.LabelLoudnessShortTerm;
        _integratedCaption.Text = UiStrings.LabelLoudnessIntegrated;
        _momentaryCaption.Text = UiStrings.LabelLoudnessMomentary;
        _shortUnit.Text = UiStrings.LabelLufs;
        _integratedUnit.Text = UiStrings.LabelLufs;
        _momentaryUnit.Text = UiStrings.LabelMaxLufs;
        _lraCaption.Text = UiStrings.LabelLra;
        _truePeakCaption.Text = UiStrings.LabelTruePeak;
        _lraUnit.Text = UiStrings.LabelLu;
        _truePeakUnit.Text = UiStrings.LabelDb;
        ApplyValueColors();
    }

    public void ApplyTargetFromSettings()
    {
        _engine.TargetLufs = AppStorage.Settings.ResolvedLoudnessTargetLufs();
        PaintSnapshot(_lastSnap, _offlineMode);
    }

    /// <summary>動画本再生／ミニ限定。キャプションをファイル名と同じ白系にする。</summary>
    internal bool VideoOverlayLabels
    {
        get => _videoOverlayLabels;
        set
        {
            if (_videoOverlayLabels == value)
            {
                return;
            }

            _videoOverlayLabels = value;
            ApplyOverlayLabelColors();
        }
    }

    private bool _videoOverlayLabels;

    public void ApplyValueColors()
    {
        _safeBrush = WpfControlHelpers.FrozenBrush(Theme.Get("LoudnessSafeBrush"));
        _cautionBrush = WpfControlHelpers.FrozenBrush(Theme.Get("LoudnessCautionBrush"));
        _dangerBrush = WpfControlHelpers.FrozenBrush(Theme.Get("LoudnessDangerBrush"));
        _chipFore = ChipFore();
        _safeChipBrush = ShadeBrush(_safeBrush);
        _cautionChipBrush = ShadeBrush(_cautionBrush);
        _dangerChipBrush = ShadeBrush(_dangerBrush);
        ApplyOverlayLabelColors();
    }

    private void ApplyOverlayLabelColors()
    {
        _idleBrush = LabelFore();
        var chrome = _idleBrush;
        foreach (var block in ChromeBlocks())
        {
            block.Foreground = chrome;
        }

        PaintSnapshot(_lastSnap, _offlineMode);
    }

    public void ResetLive()
    {
        _engine.Reset();
    }

    public void Reset()
    {
        ResetLive();
        _previewLinear = 1f;
        InvalidateOffline();
        RefreshOffline();
    }

    public void Tick()
    {
        if (IsLivePlayback())
        {
            // 無限ループ対策: 頭に戻ったら Integrated／LRA 履歴を捨てて 1 周分から測り直す。
            if (Player!.ConsumeLoopWrap())
            {
                ResetLive();
            }

            var frames = Player.TakeLoudnessFrames(_left, _right);
            if (frames > 0)
            {
                ApplySnapshot(_engine.Process(_left, _right, frames, Player.OutputSampleRate), offline: false);
            }
            else if (_paintedSelectionAverage)
            {
                PaintSnapshot(_lastSnap, _offlineMode);
            }

            return;
        }

        RefreshStopped();
    }

    internal static bool UsesFillChip(bool offline, LoudnessTraffic traffic) =>
        offline && traffic is not LoudnessTraffic.Idle;

    internal static bool CanReuseOffline(
        object? cachedSamples,
        int cachedRevision,
        int cachedCount,
        object? samples,
        int revision,
        int count) =>
        ReferenceEquals(cachedSamples, samples)
        && cachedRevision == revision
        && cachedCount == count;

    internal static Color ChipTextColor(UiTheme theme) =>
        UiThemePalette.ColorFor(theme, "LoudnessChipForeBrush");

    internal static Color ShadeChipFill(Color color, UiTheme theme)
    {
        _ = theme;
        // ネオンを落とすが、琥珀と赤の差は緑成分で残す。
        var shaded = Mix(color, Colors.Black, 0.55);
        return Color.FromArgb(0xFF, shaded.R, shaded.G, shaded.B);
    }

    private bool IsLivePlayback() =>
        Player is { IsPlaying: true, IsScrubbing: false };

    private void RefreshStopped()
    {
        var document = _document;
        if (document is null)
        {
            if (_heldOfflineWithoutDocument)
            {
                PaintSnapshot(_lastSnap, offline: true);
                return;
            }

            InvalidateOffline();
            _previewLinear = 1f;
            ApplySnapshot(LoudnessSnapshot.Idle, offline: true);
            return;
        }

        if (_frameGainPreview is { } preview)
        {
            ApplySnapshot(preview, offline: true);
            return;
        }

        EnsureOffline();
        LoudnessSnapshot? snap;
        lock (_offlineGate)
        {
            snap = _offline;
        }

        if (snap is { } ready)
        {
            ApplySnapshot(ready, offline: true);
            return;
        }

        if (!ReferenceEquals(_displayDocument, document))
        {
            ApplySnapshot(LoudnessSnapshot.Idle, offline: true);
        }
    }

    private void InvalidateOffline()
    {
        lock (_offlineGate)
        {
            _offlineGen++;
            _offline = null;
            _offlinePending = false;
            _offlineSamples = null;
            _offlineRevision = int.MinValue;
            _offlineSampleCount = -1;
        }
    }

    private void EnsureOffline()
    {
        var document = _document;
        if (document is null)
        {
            InvalidateOffline();
            return;
        }

        int gen;
        float[] samples;
        int used;
        int rate;
        int channels;
        double target;
        lock (_offlineGate)
        {
            samples = document.Interleaved;
            used = Math.Clamp(document.SampleCount, 0, samples.Length);
            var sameInput = CanReuseOffline(
                _offlineSamples,
                _offlineRevision,
                _offlineSampleCount,
                samples,
                document.SampleRevision,
                used);
            // 結果済み、または同じ入力で計測中なら何もしない。
            // 結果が無く計測も走っていない（失敗・打ち切り）ときは測り直す。
            if (sameInput && (_offline is not null || _offlinePending))
            {
                return;
            }

            gen = ++_offlineGen;
            rate = document.SampleRate;
            channels = document.Channels;
            target = _engine.TargetLufs;
            _offlineSamples = samples;
            _offlineRevision = document.SampleRevision;
            _offlineSampleCount = used;
            _offline = null;
            _offlinePending = true;
        }

        Task.Run(() =>
        {
            LoudnessSnapshot snap;
            try
            {
                snap = LoudnessMeterEngine.MeasureFile(samples, channels, rate, target, used);
            }
            catch (Exception ex) when (ex is ArgumentException
                                           or InvalidOperationException
                                           or IndexOutOfRangeException)
            {
                snap = LoudnessSnapshot.Idle with { TargetLufs = target };
            }

            Dispatcher.BeginInvoke(
                () =>
                {
                    lock (_offlineGate)
                    {
                        if (gen != _offlineGen)
                        {
                            return;
                        }

                        _offline = snap;
                        _offlinePending = false;
                    }

                    if (!IsLivePlayback())
                    {
                        ApplySnapshot(snap, offline: true);
                    }
                },
                DispatcherPriority.Background);
        });
    }

    private void ApplySnapshot(LoudnessSnapshot snap, bool offline)
    {
        _lastSnap = snap;
        _offlineMode = offline;
        _displayDocument = _document;
        PaintSnapshot(snap, offline);
    }

    private void PaintSnapshot(LoudnessSnapshot snap, bool offline)
    {
        var shown = offline ? LoudnessMeterEngine.ApplyLinearGain(snap, _previewLinear) : snap;
        var showSelection = false;
        if (!IsLivePlayback() && _hasSelectionLoudness)
        {
            showSelection = true;
            var selected = _selectionLoudness;
            shown = shown with
            {
                ShortTermLufs = selected.ShortTermMaxLufs,
                IntegratedLufs = selected.IntegratedLufs,
                MomentaryMaxLufs = selected.MomentaryMaxLufs,
                LoudnessRangeLu = selected.LoudnessRangeLu,
                TruePeakDb = selected.TruePeakDb,
            };
        }

        _paintedSelectionAverage = showSelection;
        _shortValue.Text = FormatLufs(shown.ShortTermLufs);
        _integratedValue.Text = FormatLufs(shown.IntegratedLufs);
        _momentaryValue.Text = FormatLufs(shown.MomentaryMaxLufs);
        _lraValue.Text = FormatLu(shown.LoudnessRangeLu);
        _truePeakValue.Text = FormatLufs(shown.TruePeakDb);
        _shortUnit.Text = AverageUnit(UiStrings.LabelLufs, showSelection);
        _integratedUnit.Text = AverageUnit(UiStrings.LabelLufs, showSelection);
        _momentaryUnit.Text = AverageUnit(UiStrings.LabelMaxLufs, showSelection);
        _lraUnit.Text = AverageUnit(UiStrings.LabelLu, showSelection);
        _truePeakUnit.Text = AverageUnit(UiStrings.LabelDb, showSelection);
        PaintValues(shown);
    }

    private void PaintValues(LoudnessSnapshot snap)
    {
        var target = _engine.TargetLufs;
        PaintReading(_shortValueBox, _shortValue, LoudnessTrafficLight.ForLufs(snap.ShortTermLufs, target));
        PaintReading(_integratedValueBox, _integratedValue, LoudnessTrafficLight.ForLufs(snap.IntegratedLufs, target));
        PaintReading(_momentaryValueBox, _momentaryValue, LoudnessTrafficLight.ForLufs(snap.MomentaryMaxLufs, target));
        PaintReading(_lraValueBox, _lraValue, LoudnessTrafficLight.ForLra(snap.LoudnessRangeLu));
        PaintReading(_truePeakValueBox, _truePeakValue, LoudnessTrafficLight.ForTruePeak(snap.TruePeakDb));
    }

    private void PaintReading(Border box, TextBlock value, LoudnessTraffic traffic)
    {
        var fill = TrafficBrush(traffic);
        if (UsesFillChip(_offlineMode, traffic))
        {
            box.Background = ChipFill(traffic);
            value.Foreground = _chipFore;
            return;
        }

        box.Background = Brushes.Transparent;
        value.Foreground = fill;
    }

    private Brush TrafficBrush(LoudnessTraffic traffic) => traffic switch
    {
        LoudnessTraffic.Safe => _safeBrush,
        LoudnessTraffic.Caution => _cautionBrush,
        LoudnessTraffic.Danger => _dangerBrush,
        _ => _idleBrush,
    };

    private Brush ChipFill(LoudnessTraffic traffic) => traffic switch
    {
        LoudnessTraffic.Safe => _safeChipBrush,
        LoudnessTraffic.Caution => _cautionChipBrush,
        LoudnessTraffic.Danger => _dangerChipBrush,
        _ => _idleBrush,
    };

    private IEnumerable<TextBlock> ChromeBlocks() =>
    [
        _shortCaption,
        _integratedCaption,
        _momentaryCaption,
        _lraCaption,
        _truePeakCaption,
        _shortUnit,
        _integratedUnit,
        _momentaryUnit,
        _lraUnit,
        _truePeakUnit,
    ];

    private static string AverageUnit(string unit, bool average) =>
        average ? unit + " Avg" : unit;

    private static string FormatLufs(float value) => FormatReading(value);

    private static string FormatLu(float value) => FormatReading(value);

    private static string FormatReading(float value)
    {
        var text = float.IsInfinity(value) || float.IsNaN(value)
            ? "--.-"
            : value.ToString("0.0", CultureInfo.InvariantCulture);
        return text.PadLeft(5);
    }

    private static void AddMetric(Grid metrics, int row, TextBlock caption, FrameworkElement value, TextBlock unit)
    {
        caption.HorizontalAlignment = HorizontalAlignment.Right;
        caption.TextAlignment = TextAlignment.Right;
        value.HorizontalAlignment = HorizontalAlignment.Right;
        unit.HorizontalAlignment = HorizontalAlignment.Left;
        unit.TextAlignment = TextAlignment.Left;
        SetRow(caption, row);
        SetColumn(caption, 0);
        SetRow(value, row);
        SetColumn(value, 1);
        SetRow(unit, row);
        SetColumn(unit, 2);
        metrics.Children.Add(caption);
        metrics.Children.Add(value);
        metrics.Children.Add(unit);
    }

    private static (Border Box, TextBlock Value) MetricValue()
    {
        var value = new TextBlock
        {
            FontFamily = Mono,
            FontSize = LineFontSize,
            FontWeight = FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Right,
        };
        // 縦 Padding を Margin に移し、行高（行間）はそのままで塗り同士だけ隙間を空ける。
        var box = DesignMetrics.BindCorner(new Border
        {
            Child = value,
            Padding = new Thickness(3, 0, 3, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 1, 4, 1),
            Background = Brushes.Transparent,
        });
        return (box, value);
    }

    private static TextBlock Chrome() =>
        new()
        {
            FontFamily = Mono,
            FontSize = LineFontSize,
            FontWeight = FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap,
        };

    private static Brush ChipFore() => Freeze(Theme.Get("LoudnessChipForeBrush"));

    private static Brush ShadeBrush(Brush source)
    {
        var color = source is SolidColorBrush solid ? solid.Color : Theme.Get("MutedForeBrush");
        return Freeze(ShadeChipFill(color, UiThemeService.Painted));
    }

    private static Color Mix(Color from, Color to, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromRgb(
            (byte)Math.Round(from.R + (to.R - from.R) * amount),
            (byte)Math.Round(from.G + (to.G - from.G) * amount),
            (byte)Math.Round(from.B + (to.B - from.B) * amount));
    }

    private Brush LabelFore() =>
        WpfControlHelpers.FrozenBrush(
            VideoOverlayLabels
                ? LibraryPlayerMode.VideoOverlayLabelColor
                : Theme.Get("MutedForeBrush"));

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
