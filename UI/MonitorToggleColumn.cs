using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

/// <summary>
/// ラウドネスとスペアナのあいだ：BPM（上にテンポ）と MONO / DIM / LC モニターボタン。
/// BPM はオフ／オンの 2 段（オン時は表示＋クリック。セッションのみ）。DIM／LC 量は設定で保持。
/// </summary>
internal sealed class MonitorToggleColumn : StackPanel
{
    private readonly BpmDisplayLock _bpmLock = new();
    private readonly DispatcherTimer _tickTimer;
    private readonly DispatcherTimer _displayTimer;
    private readonly TextBlock _bpmValue;
    private readonly MonitorLatchButton _bpm;
    private readonly MonitorLatchButton _mono;
    private readonly MonitorLatchButton _dim;
    private readonly MonitorLatchButton _lowCut;
    private AudioPlayer? _player;
    private int _sourceChannels = 2;
    private int _bpmPlayerGeneration = int.MinValue;
    private BpmMonitorMode _bpmMode = BpmMonitorMode.Off;
    private bool _washThrough;
    private bool _videoOverlayLabels;

    public MonitorToggleColumn()
    {
        Orientation = Orientation.Vertical;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;

        _bpmValue = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = DesignMetrics.MonitorBpmValueFontSize,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Text = "—",
            Margin = new Thickness(0, 0, 0, 1),
            IsHitTestVisible = false,
        };
        _bpm = CreateButton("BPM", "MonitorLatchBpmOnBrush", UiStrings.TooltipMonitorBpm, Bpm_Click);
        _bpm.Margin = new Thickness(0, 0, 0, DesignMetrics.TransportButtonGap);

        _mono = CreateButton(
            UiStrings.LabelMonitorMono,
            "MonitorLatchMonoOnBrush",
            UiStrings.TooltipMonitorMono,
            Mono_Click);
        _dim = CreateButton(
            UiStrings.LabelMonitorDim,
            "MonitorLatchDimOnBrush",
            UiStrings.TooltipMonitorDim(AppStorage.Settings.ResolvedMonitorDimDb()),
            Dim_Click);
        _dim.Margin = new Thickness(0, DesignMetrics.TransportButtonGap, 0, 0);
        _lowCut = CreateButton(
            UiStrings.LabelMonitorLowCut,
            "MonitorLatchLowCutOnBrush",
            UiStrings.TooltipMonitorLowCut(AppStorage.Settings.ResolvedMonitorLowCutHz()),
            LowCut_Click);
        _lowCut.Margin = new Thickness(0, DesignMetrics.TransportButtonGap, 0, 0);

        Children.Add(_bpmValue);
        Children.Add(_bpm);
        Children.Add(_mono);
        Children.Add(_dim);
        Children.Add(_lowCut);
        ApplyBpmChrome();
        ApplyUniformButtonWidth();

        _tickTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(33),
        };
        _tickTimer.Tick += (_, _) => OnAnalyzeTick();
        _tickTimer.Start();

        _displayTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _displayTimer.Tick += (_, _) => FlushDisplayBpm();
        _displayTimer.Start();
    }

    public AudioPlayer? Player
    {
        get => _player;
        set
        {
            _player = value;
            if (_player is not null)
            {
                _player.SetBpmMonitorMode(_bpmMode);
            }

            SyncFromPlayer();
        }
    }

    internal bool WashThrough
    {
        get => _washThrough;
        set
        {
            if (_washThrough == value)
            {
                return;
            }

            _washThrough = value;
            _bpm.WashThrough = value;
            _mono.WashThrough = value;
            _dim.WashThrough = value;
            _lowCut.WashThrough = value;
        }
    }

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
            ApplyBpmChrome();
        }
    }

    public void ApplyLocalizedText()
    {
        _mono.LatchLabel = UiStrings.LabelMonitorMono;
        _dim.LatchLabel = UiStrings.LabelMonitorDim;
        _lowCut.LatchLabel = UiStrings.LabelMonitorLowCut;
        TransportToolTip.Attach(_bpm, UiStrings.TooltipMonitorBpm);
        ApplyMonoTooltip();
        TransportToolTip.Attach(
            _dim,
            UiStrings.TooltipMonitorDim(AppStorage.Settings.ResolvedMonitorDimDb()));
        TransportToolTip.Attach(
            _lowCut,
            UiStrings.TooltipMonitorLowCut(AppStorage.Settings.ResolvedMonitorLowCutHz()));
        ApplyUniformButtonWidth();
        ApplyBpmChrome();
        RefreshAppearance();
    }

    /// <summary>ソース ch 数に合わせて MONO の可否を更新（ステレオ以下のみ）。</summary>
    public void SetSourceChannels(int channels)
    {
        _sourceChannels = Math.Max(1, channels);
        var allowed = PlaybackSampleProvider.CanMonitorMono(_sourceChannels);
        _mono.IsEnabled = allowed;
        if (!allowed)
        {
            ClearMonoIfNeeded();
        }

        ApplyMonoTooltip();
        SyncFromPlayer();
    }

    /// <summary>配色変更時の再描画（オフ面の LatchToggle 色・オン面アクセントなど）。</summary>
    public void RefreshAppearance()
    {
        ApplyLatchColors();
        ApplyBpmChrome();
        _bpm.RefreshAppearance();
        _mono.RefreshAppearance();
        _dim.RefreshAppearance();
        _lowCut.RefreshAppearance();
    }

    private void ApplyLatchColors()
    {
        _bpm.LatchColor = Theme.Get("MonitorLatchBpmOnBrush");
        _mono.LatchColor = Theme.Get("MonitorLatchMonoOnBrush");
        _dim.LatchColor = Theme.Get("MonitorLatchDimOnBrush");
        _lowCut.LatchColor = Theme.Get("MonitorLatchLowCutOnBrush");
    }

    public void StopTicks()
    {
        _tickTimer.Stop();
        _displayTimer.Stop();
        _player?.SetBpmMonitorMode(BpmMonitorMode.Off);
    }

    private void ApplyUniformButtonWidth()
    {
        var width = Math.Max(
            DesignMetrics.MonitorToggleWidth,
            Math.Max(
                _bpm.MeasureLabelWidth(),
                Math.Max(
                    _mono.MeasureLabelWidth(),
                    Math.Max(_dim.MeasureLabelWidth(), _lowCut.MeasureLabelWidth()))));

        Width = width;
        _bpm.Width = width;
        _mono.Width = width;
        _dim.Width = width;
        _lowCut.Width = width;
    }

    private static MonitorLatchButton CreateButton(
        string label,
        string latchBrushKey,
        string tooltip,
        RoutedEventHandler click)
    {
        var button = new MonitorLatchButton
        {
            LatchLabel = label,
            LatchColor = Theme.Get(latchBrushKey),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        TransportToolTip.Attach(button, tooltip);
        button.Click += click;
        return button;
    }

    private void SyncFromPlayer()
    {
        if (_player is null)
        {
            return;
        }

        _mono.IsLatched = _player.MonitorMono;
        _dim.IsLatched = _player.MonitorDim;
        _lowCut.IsLatched = _player.MonitorLowCut;
    }

    /// <summary>MONO 切替（ボタン／Alt+Shift+M）。多チャンネルでは無効。</summary>
    public void ToggleMono()
    {
        if (!_mono.IsEnabled)
        {
            return;
        }

        Mono_Click(_mono, new RoutedEventArgs());
    }

    /// <summary>DIM 切替（ボタン／Alt+Shift+D）。</summary>
    public void ToggleDim() => Dim_Click(_dim, new RoutedEventArgs());

    /// <summary>LC 切替（ボタン／Alt+Shift+C）。</summary>
    public void ToggleLowCut() => LowCut_Click(_lowCut, new RoutedEventArgs());

    /// <summary>BPM オフ／オン切替（ボタン／Alt+Shift+B）。オン時は表示＋クリック。</summary>
    public void CycleBpmMode() => Bpm_Click(_bpm, new RoutedEventArgs());

    private void Mono_Click(object sender, RoutedEventArgs e)
    {
        if (_player is null || !_mono.IsEnabled)
        {
            return;
        }

        _player.SetMonitorMono(!_player.MonitorMono);
        _mono.IsLatched = _player.MonitorMono;
    }

    private void ClearMonoIfNeeded()
    {
        if (_player is null || !_player.MonitorMono)
        {
            return;
        }

        _player.SetMonitorMono(false);
        _mono.IsLatched = false;
    }

    private void ApplyMonoTooltip()
    {
        TransportToolTip.Attach(
            _mono,
            PlaybackSampleProvider.CanMonitorMono(_sourceChannels)
                ? UiStrings.TooltipMonitorMono
                : UiStrings.TooltipMonitorMonoUnavailable);
    }

    private void Dim_Click(object sender, RoutedEventArgs e)
    {
        if (_player is null)
        {
            return;
        }

        _player.SetMonitorDim(!_player.MonitorDim);
        _dim.IsLatched = _player.MonitorDim;
    }

    private void LowCut_Click(object sender, RoutedEventArgs e)
    {
        if (_player is null)
        {
            return;
        }

        _player.SetMonitorLowCut(!_player.MonitorLowCut);
        _lowCut.IsLatched = _player.MonitorLowCut;
    }

    private void Bpm_Click(object sender, RoutedEventArgs e)
    {
        _bpmMode = _bpmMode == BpmMonitorMode.Off
            ? BpmMonitorMode.On
            : BpmMonitorMode.Off;

        if (_bpmMode == BpmMonitorMode.Off)
        {
            ClearBpmState(resetGeneration: true);
        }

        _player?.SetBpmMonitorMode(_bpmMode);
        ApplyBpmChrome();
    }

    private void OnAnalyzeTick()
    {
        if (_bpmMode == BpmMonitorMode.Off || _player is null)
        {
            return;
        }

        if (!IsVisible || Opacity < 0.05 || !_player.IsPlaying)
        {
            if (_bpmLock.DisplayBpm is not null || _bpmValue.Text != "—")
            {
                ClearBpmState(resetGeneration: true);
                _player.SetBpmMonitorMode(_bpmMode);
            }

            return;
        }

        var generation = _player.Generation;
        if (generation != _bpmPlayerGeneration)
        {
            ClearBpmState(resetGeneration: false);
            _bpmPlayerGeneration = generation;
            _player.ResetBpmMonitor();
        }

        if (_player.TryGetBpmMonitorBpm(out var bpm))
        {
            _bpmLock.Push(bpm);
        }
    }

    private void FlushDisplayBpm()
    {
        if (_bpmMode == BpmMonitorMode.Off)
        {
            _bpmValue.Text = "—";
            return;
        }

        if (_bpmLock.DisplayBpm is not { } bpm)
        {
            if (_player is not { IsPlaying: true })
            {
                _bpmValue.Text = "—";
            }

            return;
        }

        _bpmValue.Text = Math.Round(bpm).ToString("0", CultureInfo.InvariantCulture);
    }

    private void ClearBpmState(bool resetGeneration)
    {
        _bpmLock.Reset();
        if (resetGeneration)
        {
            _bpmPlayerGeneration = int.MinValue;
        }

        _bpmValue.Text = "—";
    }

    private void ApplyBpmChrome()
    {
        var on = _bpmMode == BpmMonitorMode.On;
        _bpm.LatchLabel = "BPM";
        _bpm.IsLatched = on;
        _bpm.LatchColor = Theme.Get("MonitorLatchBpmOnBrush");
        _bpm.RefreshAppearance();

        Color valueColor;
        if (_videoOverlayLabels)
        {
            valueColor = on
                ? Theme.Get("ChannelLabelOnTintForeBrush")
                : LibraryPlayerMode.VideoOverlayLabelColor;
        }
        else
        {
            valueColor = on
                ? Theme.Get("MonitorLatchBpmOnBrush")
                : Theme.Get("MutedForeBrush");
        }

        _bpmValue.Foreground = WpfControlHelpers.FrozenBrush(valueColor);
    }
}
