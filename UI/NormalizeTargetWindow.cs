using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

internal readonly record struct NormalizeTargets(
    NormalizeMode Mode,
    double PeakDb,
    double RmsDb,
    double Lufs);

internal readonly record struct NormalizeTargetResult(
    bool Accepted,
    NormalizeTargets Targets,
    bool PreserveBalance);

/// <summary>N 用。選択／全体の Peak・RMS・LKFS を出し、ターゲットへノーマライズするモーダル。</summary>
internal sealed class NormalizeTargetWindow : Window
{
    private const string PresetBlankId = "";

    private readonly double _trafficTargetLufs;
    private readonly TextBlock _peakBefore;
    private readonly TextBlock _rmsBefore;
    private readonly TextBlock _lufsBefore;
    private readonly TextBlock _peakAfter;
    private readonly TextBlock _rmsAfter;
    private readonly TextBlock _lufsAfter;
    private readonly TextBlock _gainText;
    private readonly TextBox _peakBox;
    private readonly TextBox _rmsBox;
    private readonly TextBox _lufsBox;
    private readonly RadioButton _peakRadio;
    private readonly RadioButton _rmsRadio;
    private readonly RadioButton _lufsRadio;
    private readonly ComboBox _presetCombo;
    private readonly RoundedButton _saveButton;
    private readonly RoundedButton _renameButton;
    private readonly RoundedButton _deleteButton;
    private readonly RoundedButton _acceptButton;
    private readonly RoundedButton _cancelButton;
    private readonly CheckBox? _preserveBalanceBox;
    private WaveformGainReading _current = new(
        float.NegativeInfinity,
        float.NegativeInfinity,
        float.NegativeInfinity);
    private NormalizeMode _mode;
    private double _targetPeakDb;
    private double _targetRmsDb;
    private double _targetLufs;
    private bool _updatingText;
    private bool _updatingPreset;
    private bool _syncingRadios;
    /// <summary>入れ子ダイアログを Enter で閉じた直後、親の IsDefault OK へ漏れる Enter を1回捨てる。</summary>
    private bool _swallowNextEnter;
    /// <summary>入れ子 OK の MouseUp が親 OK に貫通するあいだ、確定を拒む。</summary>
    private bool _blockAccept;
    private bool _accepted;
    private string _activePresetId = PresetBlankId;

    private sealed class PresetItem
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public NormalizePreset? Preset { get; init; }
    }

    public static NormalizeTargetResult Show(
        Window owner,
        NormalizeTargets initial,
        double trafficTargetLufs,
        Action<NormalizeTargetWindow>? prepare = null,
        bool showPreserveBalance = false)
    {
        var dialog = new NormalizeTargetWindow(initial, trafficTargetLufs, showPreserveBalance)
        {
            Owner = owner,
        };
        prepare?.Invoke(dialog);
        WindowPaintReveal.EnsureRevealedForDialog(owner);
        AcrylicDialogChrome.ShowDialog(dialog);
        return new NormalizeTargetResult(
            dialog._accepted,
            new NormalizeTargets(dialog._mode, dialog._targetPeakDb, dialog._targetRmsDb, dialog._targetLufs),
            dialog._preserveBalanceBox?.IsChecked == true);
    }

    public void SetReading(WaveformGainReading reading)
    {
        _current = reading;
        PaintReadings();
    }

    private NormalizeTargetWindow(
        NormalizeTargets initial,
        double trafficTargetLufs,
        bool showPreserveBalance)
    {
        Title = UiStrings.LabelNormalize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Foreground = (Brush)FindResource("PrimaryForeBrush");
        // クローク解除時に Owner（波形）側へフォーカスが残らないよう前面化する。
        AcrylicDialogChrome.Prepare(
            this,
            onPainted: ScheduleDialogFocus,
            activateOnReveal: true);
        _trafficTargetLufs = trafficTargetLufs;
        _mode = initial.Mode;
        _targetPeakDb = NormalizeAnalyzer.SnapLevelDb(initial.PeakDb);
        _targetRmsDb = NormalizeAnalyzer.SnapLevelDb(initial.RmsDb);
        _targetLufs = NormalizeAnalyzer.SnapLufs(initial.Lufs);
        _activePresetId = AppStorage.Settings.ActiveNormalizePresetId ?? PresetBlankId;

        var readingWidth = PickerChrome.CharBoxWidth(5);
        _peakBefore = ReadingValue(readingWidth);
        _rmsBefore = ReadingValue(readingWidth);
        _lufsBefore = ReadingValue(readingWidth);
        _peakAfter = ReadingValue(readingWidth);
        _rmsAfter = ReadingValue(readingWidth);
        _lufsAfter = ReadingValue(readingWidth);
        _gainText = PickerChrome.MonoValue(emphasize: true);
        _gainText.MinWidth = PickerChrome.CharBoxWidth(8);

        _peakRadio = CreateRadio(UiStrings.LabelNormalizePeak, _mode == NormalizeMode.Peak);
        _rmsRadio = CreateRadio(UiStrings.LabelNormalizeRms, _mode == NormalizeMode.Rms);
        _lufsRadio = CreateRadio(UiStrings.LabelNormalizeLufs, _mode == NormalizeMode.Loudness);
        _peakRadio.Checked += (_, _) => OnModeRadioActivated(NormalizeMode.Peak);
        _rmsRadio.Checked += (_, _) => OnModeRadioActivated(NormalizeMode.Rms);
        _lufsRadio.Checked += (_, _) => OnModeRadioActivated(NormalizeMode.Loudness);

        _peakBox = CreateTargetBox(NormalizeMode.Peak);
        _rmsBox = CreateTargetBox(NormalizeMode.Rms);
        _lufsBox = CreateTargetBox(NormalizeMode.Loudness);

        _presetCombo = new ComboBox
        {
            MinWidth = 160,
            Height = 24,
            VerticalContentAlignment = VerticalAlignment.Center,
            DisplayMemberPath = nameof(PresetItem.Name),
            SelectedValuePath = nameof(PresetItem.Id),
        };
        ImeComposition.Disable(_presetCombo);
        _presetCombo.SetResourceReference(StyleProperty, "LibraryComboBoxStyle");
        _presetCombo.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "DarkComboBoxItemStyle");
        _presetCombo.SelectionChanged += (_, _) =>
        {
            if (_updatingPreset || _presetCombo.SelectedItem is not PresetItem item)
            {
                return;
            }

            if (item.Preset is null)
            {
                _activePresetId = PresetBlankId;
                UpdatePresetActionEnabled();
                PersistSettings(saveToDisk: true);
                return;
            }

            ApplyPreset(item.Preset);
        };

        _saveButton = CreateActionButton(UiStrings.LabelNormalizePresetSave, accent: true);
        _saveButton.Click += (_, _) => SavePreset();
        _renameButton = CreateActionButton(UiStrings.LabelNormalizePresetRename, accent: false);
        ActionButtonLooks.ApplyOrange(_renameButton);
        _renameButton.Click += (_, _) => RenamePreset();
        _deleteButton = CreateActionButton(UiStrings.LabelNormalizePresetDelete, accent: false);
        _deleteButton.Click += (_, _) => DeletePreset();

        // プリセット行と指標ブロックは別カラム。真ん中は独立して中央寄せする。
        var presetLabelWidth = PickerChrome.LabelColumnWidth(UiStrings.LabelNormalizePreset);
        var metricLabelWidth = PickerChrome.LabelColumnWidth(
            UiStrings.LabelNormalizePeak,
            UiStrings.LabelNormalizeRms,
            UiStrings.LabelNormalizeLufs);
        var root = new StackPanel { MinWidth = 360 };
        root.Children.Add(BuildPresetRow(presetLabelWidth));

        var metrics = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
        };
        metrics.Children.Add(
            BuildMetricEditor(_peakRadio, _peakBefore, _peakAfter, _peakBox, UiStrings.LabelDb, metricLabelWidth));
        metrics.Children.Add(
            BuildMetricEditor(_rmsRadio, _rmsBefore, _rmsAfter, _rmsBox, UiStrings.LabelDb, metricLabelWidth));
        metrics.Children.Add(
            BuildMetricEditor(_lufsRadio, _lufsBefore, _lufsAfter, _lufsBox, UiStrings.LabelLufs, metricLabelWidth));
        root.Children.Add(metrics);

        // ゲインは指標カラムに引きずられず、単独で中央寄せする。
        var gain = PickerChrome.FieldRow(UiStrings.LabelNormalizeGain, _gainText);
        gain.HorizontalAlignment = HorizontalAlignment.Center;
        gain.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(gain);

        if (showPreserveBalance)
        {
            _preserveBalanceBox = PickerChrome.Option(UiStrings.LabelPreserveLaneBalance);
            _preserveBalanceBox.IsChecked = true;
            _preserveBalanceBox.HorizontalAlignment = HorizontalAlignment.Center;
            _preserveBalanceBox.Margin = new Thickness(0, 10, 0, 0);
            root.Children.Add(_preserveBalanceBox);
        }

        _acceptButton = CreateDialogButton(UiStrings.ButtonOkMnemonic, accept: true, accent: true, isDefault: true);
        _cancelButton = CreateDialogButton(UiStrings.ButtonCancelMnemonic, accept: false);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0),
        };
        buttons.Children.Add(_acceptButton);
        buttons.Children.Add(_cancelButton);
        root.Children.Add(buttons);

        AcrylicDialogChrome.SetBody(this, root, DesignMetrics.AudioPad);
        PickerChrome.ReleaseInputOnBlankClick(this);
        AppDialogKeys.Attach(
            this,
            CancelAndClose,
            allowShortcuts: () => !_blockAccept && !HasVisibleOwnedDialog());
        PreviewKeyDown += OnWindowPreviewKeyDown;
        PreviewMouseWheel += (_, e) =>
        {
            // プリセット Combo 等ではホイールを渡す。ターゲット欄／モード・ラジオ時だけ dB を動かす。
            if (!CanNudgeTargets())
            {
                return;
            }

            if (TryNudge(Math.Sign(e.Delta)))
            {
                e.Handled = true;
            }
        };

        ReloadPresetCombo();
        SyncRadios();
        RewriteTargets();
        PaintReadings();
        Loaded += (_, _) => ScheduleDialogFocus();
        Activated += (_, _) =>
        {
            // 入れ子確認（上書き等）表示中は触らない。名前ダイアログ閉鎖直後は
            // IsEnabled が一時的に true に戻るため、_blockAccept／Owned も見る。
            if (!IsEnabled || _blockAccept || IsKeyboardFocusWithin || HasVisibleOwnedDialog())
            {
                return;
            }

            ScheduleDialogFocus();
        };
        // OK／Cancel どちらでも直前のモード・ターゲット・プリセット選択を設定へ残す。
        Closed += (_, _) => PersistSettings(saveToDisk: true);
    }

    private void ScheduleDialogFocus()
    {
        // クローク中の Focus は Owner（波形）に吸われることがあるので、解除後を優先。
        // 名前→上書きの合間は IsEnabled が true のままなので _blockAccept／Owned で止める。
        if (!IsEnabled || _blockAccept || WindowPaintReveal.IsPending(this) || HasVisibleOwnedDialog())
        {
            return;
        }

        Dispatcher.BeginInvoke(EnsureDialogFocus, DispatcherPriority.Input);
        // 起動直後の Owner 側フォーカス復元（VST すりガラス完了など）が入れ子ポンプで
        // 後から来る場合があるので、もう一段遅らせて取り戻す。
        Dispatcher.BeginInvoke(EnsureDialogFocus, DispatcherPriority.ContextIdle);
    }

    private void EnsureDialogFocus()
    {
        if (!IsVisible
            || !IsEnabled
            || _blockAccept
            || WindowPaintReveal.IsPending(this)
            || HasVisibleOwnedDialog())
        {
            return;
        }

        // Owner が SetForegroundWindow 済みだと Activate だけでは足りないことがある。
        // 起動時の初期フォーカスはプリセット。モード切替（Alt+K 等）は FocusActiveTarget。
        // ユーザーが既にラジオ／ターゲットを触っているときは奪い返さない。
        if (AnyTargetFocused() || AnyModeRadioFocused())
        {
            return;
        }

        ForegroundActivation.BringToFront(this);
        FocusPresetCombo();
        if (!IsKeyboardFocusWithin)
        {
            FocusPresetCombo();
        }
    }

    private bool HasVisibleOwnedDialog()
    {
        foreach (Window owned in OwnedWindows)
        {
            if (owned.IsVisible)
            {
                return true;
            }
        }

        return false;
    }

    private StackPanel BuildPresetRow(double labelWidth)
    {
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(6, 0, 0, 0),
        };
        actions.Children.Add(_saveButton);
        actions.Children.Add(_renameButton);
        actions.Children.Add(_deleteButton);
        var field = new StackPanel { Orientation = Orientation.Horizontal };
        field.Children.Add(_presetCombo);
        field.Children.Add(actions);
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 1, 0, 8),
        };
        var label = CreateAccessLabel(UiStrings.LabelNormalizePreset, _presetCombo, labelWidth);
        label.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(label);
        row.Children.Add(field);
        return row;
    }

    private static StackPanel BuildMetricEditor(
        RadioButton radio,
        TextBlock before,
        TextBlock after,
        TextBox target,
        string unit,
        double radioMinWidth)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 2, 0, 2),
        };
        radio.MinWidth = Math.Ceiling(radioMinWidth);
        radio.Margin = new Thickness(0, 0, 8, 0);
        var arrow = new TextBlock
        {
            Text = "→",
            Margin = new Thickness(6, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = MutedBrush(),
        };
        row.Children.Add(radio);
        row.Children.Add(before);
        row.Children.Add(arrow);
        row.Children.Add(after);
        row.Children.Add(new TextBlock
        {
            Text = "⇒",
            Margin = new Thickness(8, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = MutedBrush(),
        });
        row.Children.Add(target);
        row.Children.Add(PickerChrome.Unit(unit));
        return row;
    }

    private TextBox CreateTargetBox(NormalizeMode mode)
    {
        var box = PickerChrome.ValueBoxChars(7);
        box.GotKeyboardFocus += (_, _) => SetMode(mode);
        box.PreviewMouseWheel += (_, e) =>
        {
            SetMode(mode);
            if (TryNudge(Math.Sign(e.Delta)))
            {
                e.Handled = true;
            }
        };
        box.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.Up or Key.Down)
            {
                e.Handled = true;
                SetMode(mode);
                TryNudge(key == Key.Up ? 1 : -1);
            }
        };
        box.TextChanged += (_, _) =>
        {
            if (_updatingText)
            {
                return;
            }

            if (!TryParseLevel(box.Text, out var parsed))
            {
                return;
            }

            SetMode(mode);
            ApplyTarget(
                mode,
                mode == NormalizeMode.Loudness
                    ? NormalizeAnalyzer.SnapLufs(parsed)
                    : NormalizeAnalyzer.SnapLevelDb(parsed),
                rewrite: false);
        };
        box.LostKeyboardFocus += (_, _) => RewriteTargets();
        return box;
    }

    private void ActivateMode(NormalizeMode mode)
    {
        var radio = ModeRadio(mode);
        if (radio.IsChecked == true)
        {
            ApplyMode(mode, syncRadios: true);
        }
        else
        {
            // Checked → OnModeRadioActivated（遅延 ApplyMode）。
            radio.IsChecked = true;
        }

        // キー切替だけターゲット欄へ。Checked／マウス処理の外へ遅らせる。
        Dispatcher.BeginInvoke(
            () =>
            {
                if (IsVisible && ModeRadio(mode).IsChecked == true)
                {
                    FocusActiveTarget();
                }
            },
            DispatcherPriority.Input);
    }

    private void OnModeRadioActivated(NormalizeMode mode)
    {
        if (_syncingRadios || ModeRadio(mode).IsChecked != true)
        {
            return;
        }

        // Checked／マウスクリック再入中に SyncRadios・Combo・Focus しない。
        // WPF が既にラジオ状態を更新済みなので syncRadios: false。
        var selected = mode;
        Dispatcher.BeginInvoke(
            () =>
            {
                if (!IsVisible || ModeRadio(selected).IsChecked != true)
                {
                    return;
                }

                ApplyMode(selected, syncRadios: false);
            },
            DispatcherPriority.Input);
    }

    private RadioButton ModeRadio(NormalizeMode mode) =>
        mode switch
        {
            NormalizeMode.Rms => _rmsRadio,
            NormalizeMode.Loudness => _lufsRadio,
            _ => _peakRadio,
        };

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // 入れ子ダイアログ表示中に親へキーが残ると Alt+O 等をここで食い、子へ届かない。
        if (_blockAccept || HasVisibleOwnedDialog())
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        // RoundedButton は AccessKeyManager に載らないので、数値欄フォーカス中も明示で拾う。
        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.S))
        {
            e.Handled = true;
            SavePreset();
            return;
        }

        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.D))
        {
            e.Handled = true;
            if (_deleteButton.IsEnabled)
            {
                DeletePreset();
            }

            return;
        }

        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.M))
        {
            e.Handled = true;
            if (_renameButton.IsEnabled)
            {
                RenamePreset();
            }

            return;
        }

        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.P))
        {
            e.Handled = true;
            _presetCombo.Focus();
            return;
        }

        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.K))
        {
            e.Handled = true;
            ActivateMode(NormalizeMode.Peak);
            return;
        }

        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.R))
        {
            e.Handled = true;
            ActivateMode(NormalizeMode.Rms);
            return;
        }

        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.L))
        {
            e.Handled = true;
            ActivateMode(NormalizeMode.Loudness);
            return;
        }

        if (key is Key.Up or Key.Down
            && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows))
                == ModifierKeys.None)
        {
            // プリセット Combo の項目移動を妨げない。ターゲット欄／モード・ラジオでは dB を動かす。
            if (!CanNudgeTargets())
            {
                return;
            }

            e.Handled = true;
            TryNudge(key == Key.Up ? 1 : -1);
            return;
        }

        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.O))
        {
            // AppDialogKeys が IsDefault 経由で既に処理していれば二重確定しない。
            // 失敗時（IsDefault が Cancel 側など）はここで確定する。
            if (!e.Handled)
            {
                e.Handled = true;
                TryAccept();
            }

            return;
        }

        if (key == Key.Enter
            && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows))
                == ModifierKeys.None)
        {
            // Combo 展開中の確定は Combo 側へ。
            if (_presetCombo.IsKeyboardFocusWithin && _presetCombo.IsDropDownOpen)
            {
                return;
            }

            // 入れ子を Enter で閉じた直後の漏れだけ捨てる（Alt+O は止めない）。
            if (_swallowNextEnter)
            {
                _swallowNextEnter = false;
                e.Handled = true;
                return;
            }

            e.Handled = true;
            TryAccept();
        }
    }

    /// <summary>
    /// 入れ子 ShowDialog の前後で親 OK／Cancel へのクリック貫通と Enter 漏れを防ぐ。
    /// ブロックは入れ子開始前から掛け、終了後の MouseUp が処理されてから外す。
    /// </summary>
    private void RunWithAcceptSuppressed(Action action)
    {
        BeginDialogDismissBlock();
        try
        {
            action();
        }
        finally
        {
            // ShowDialog 復帰直後〜MouseUp 貫通まで拒み、アイドルで解除する。
            _swallowNextEnter = true;
            Dispatcher.BeginInvoke(EndDialogDismissBlock, DispatcherPriority.ApplicationIdle);
        }
    }

    private void BeginDialogDismissBlock()
    {
        _blockAccept = true;
        _swallowNextEnter = true;
        _acceptButton.IsHitTestVisible = false;
        _cancelButton.IsHitTestVisible = false;
        _acceptButton.IsDefault = false;
    }

    private void EndDialogDismissBlock()
    {
        _blockAccept = false;
        _swallowNextEnter = false;
        if (!IsVisible)
        {
            return;
        }

        _acceptButton.IsHitTestVisible = true;
        _cancelButton.IsHitTestVisible = true;
        _acceptButton.IsDefault = true;
    }

    private bool TryNudge(int direction)
    {
        if (direction == 0 || !CanNudgeTargets())
        {
            return false;
        }

        var step = NudgeStep(Keyboard.Modifiers);
        var mode = ResolveNudgeMode();
        SetMode(mode);
        SetTarget(
            mode,
            mode switch
            {
                NormalizeMode.Rms => _targetRmsDb + direction * step,
                NormalizeMode.Loudness => _targetLufs + direction * step,
                _ => _targetPeakDb + direction * step,
            });
        return true;
    }

    private NormalizeMode ResolveNudgeMode()
    {
        if (_rmsBox.IsKeyboardFocusWithin || _rmsRadio.IsKeyboardFocusWithin)
        {
            return NormalizeMode.Rms;
        }

        if (_lufsBox.IsKeyboardFocusWithin || _lufsRadio.IsKeyboardFocusWithin)
        {
            return NormalizeMode.Loudness;
        }

        if (_peakBox.IsKeyboardFocusWithin || _peakRadio.IsKeyboardFocusWithin)
        {
            return NormalizeMode.Peak;
        }

        return _mode;
    }

    private static double NudgeStep(ModifierKeys modifiers)
    {
        var shift = (modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        var control = (modifiers & ModifierKeys.Control) == ModifierKeys.Control
            && (modifiers & ModifierKeys.Alt) == ModifierKeys.None;
        if (shift && control)
        {
            return 6;
        }

        if (control)
        {
            return 3;
        }

        return shift ? 1 : 0.1;
    }

    private void SetMode(NormalizeMode mode) => ApplyMode(mode, syncRadios: true);

    private void ApplyMode(NormalizeMode mode, bool syncRadios)
    {
        if (_mode == mode)
        {
            if (syncRadios)
            {
                SyncRadios();
            }

            PaintReadings();
            return;
        }

        _mode = mode;
        _activePresetId = PresetBlankId;
        ClearPresetSelection();
        if (syncRadios)
        {
            SyncRadios();
        }

        PaintReadings();
        PersistSettings(saveToDisk: false);
    }

    private void SetTarget(NormalizeMode mode, double value) =>
        ApplyTarget(
            mode,
            mode == NormalizeMode.Loudness
                ? NormalizeAnalyzer.SnapLufs(value)
                : NormalizeAnalyzer.SnapLevelDb(value),
            rewrite: true);

    private void ApplyTarget(NormalizeMode mode, double value, bool rewrite)
    {
        var changed = false;
        switch (mode)
        {
            case NormalizeMode.Rms:
                if (Math.Abs(_targetRmsDb - value) >= 1e-9)
                {
                    _targetRmsDb = value;
                    changed = true;
                }

                break;
            case NormalizeMode.Loudness:
                if (Math.Abs(_targetLufs - value) >= 1e-9)
                {
                    _targetLufs = value;
                    changed = true;
                }

                break;
            default:
                if (Math.Abs(_targetPeakDb - value) >= 1e-9)
                {
                    _targetPeakDb = value;
                    changed = true;
                }

                break;
        }

        // 値が変わっていないのにプリセット解除すると、選択直後の ↑↓／再描画で記憶が消える。
        if (changed)
        {
            _activePresetId = PresetBlankId;
            ClearPresetSelection();
            PersistSettings(saveToDisk: false);
        }

        if (rewrite)
        {
            RewriteTargets();
        }

        PaintReadings();
    }

    private void RewriteTargets()
    {
        _updatingText = true;
        try
        {
            WriteBox(_peakBox, _targetPeakDb);
            WriteBox(_rmsBox, _targetRmsDb);
            WriteBox(_lufsBox, _targetLufs);
        }
        finally
        {
            _updatingText = false;
        }
    }

    private static void WriteBox(TextBox box, double value)
    {
        var text = FormatLevelBox(value);
        if (!string.Equals(box.Text, text, StringComparison.Ordinal))
        {
            box.Text = text;
            box.CaretIndex = text.Length;
        }
    }

    private void SyncRadios()
    {
        _syncingRadios = true;
        try
        {
            _peakRadio.IsChecked = _mode == NormalizeMode.Peak;
            _rmsRadio.IsChecked = _mode == NormalizeMode.Rms;
            _lufsRadio.IsChecked = _mode == NormalizeMode.Loudness;
        }
        finally
        {
            _syncingRadios = false;
        }
    }

    private void PaintReadings()
    {
        var target = NormalizeAnalyzer.ActiveTarget(_mode, _targetPeakDb, _targetRmsDb, _targetLufs);
        var hasGain = NormalizeAnalyzer.TryGainDb(_current, _mode, target, out var gainDb);
        var next = hasGain ? NormalizeAnalyzer.Predict(_current, gainDb) : _current;

        _peakBefore.Text = FormatReading(_current.PeakDb);
        _rmsBefore.Text = FormatReading(_current.RmsDb);
        _lufsBefore.Text = FormatReading(_current.IntegratedLufs);
        _peakAfter.Text = FormatReading(next.PeakDb);
        _rmsAfter.Text = FormatReading(next.RmsDb);
        _lufsAfter.Text = FormatReading(next.IntegratedLufs);
        _gainText.Text = hasGain
            ? UiStrings.FormatSignedDb(gainDb)
            : FormatReading(float.NaN);

        _peakBefore.Foreground = TrafficBrush(LoudnessTrafficLight.ForTruePeak(_current.PeakDb));
        _peakAfter.Foreground = TrafficBrush(LoudnessTrafficLight.ForTruePeak(next.PeakDb));
        _rmsBefore.Foreground = LevelBrush(_current.RmsDb);
        _rmsAfter.Foreground = LevelBrush(next.RmsDb);
        _lufsBefore.Foreground = TrafficBrush(LoudnessTrafficLight.ForLufs(_current.IntegratedLufs, _trafficTargetLufs));
        _lufsAfter.Foreground = TrafficBrush(LoudnessTrafficLight.ForLufs(next.IntegratedLufs, _trafficTargetLufs));
        UpdatePresetActionEnabled();
    }

    private void FocusPresetCombo()
    {
        FocusManager.SetFocusedElement(this, _presetCombo);
        _presetCombo.Focus();
        Keyboard.Focus(_presetCombo);
    }

    private void FocusActiveTarget()
    {
        var box = _mode switch
        {
            NormalizeMode.Rms => _rmsBox,
            NormalizeMode.Loudness => _lufsBox,
            _ => _peakBox,
        };
        FocusManager.SetFocusedElement(this, box);
        box.Focus();
        Keyboard.Focus(box);
        box.SelectAll();
    }

    private bool AnyTargetFocused() =>
        _peakBox.IsKeyboardFocusWithin
        || _rmsBox.IsKeyboardFocusWithin
        || _lufsBox.IsKeyboardFocusWithin;

    private bool AnyModeRadioFocused() =>
        _peakRadio.IsKeyboardFocusWithin
        || _rmsRadio.IsKeyboardFocusWithin
        || _lufsRadio.IsKeyboardFocusWithin;

    /// <summary>ターゲット欄かモード・ラジオにフォーカスがあるときだけ dB を動かす（プリセット Combo は除外）。</summary>
    private bool CanNudgeTargets() => AnyTargetFocused() || AnyModeRadioFocused();

    private void ReloadPresetCombo()
    {
        _updatingPreset = true;
        try
        {
            var presets = NormalizePreset.NormalizeList(AppStorage.Settings.NormalizePresets);
            AppStorage.Settings.NormalizePresets = presets;
            var items = new List<PresetItem>
            {
                new() { Id = PresetBlankId, Name = UiStrings.LabelNormalizePresetBlank, Preset = null },
            };
            foreach (var preset in presets)
            {
                items.Add(new PresetItem
                {
                    Id = preset.Id,
                    Name = preset.Name,
                    Preset = preset,
                });
            }

            _presetCombo.ItemsSource = items;
            var selected = items.FirstOrDefault(item =>
                string.Equals(item.Id, _activePresetId, StringComparison.OrdinalIgnoreCase))
                ?? items[0];
            _presetCombo.SelectedItem = selected;
            _activePresetId = selected.Id;
            // 値は設定の直前状態を優先。プリセット選択は見た目の復元だけ（上書きしない）。
        }
        finally
        {
            _updatingPreset = false;
        }

        UpdatePresetActionEnabled();
    }

    private void ApplyPreset(NormalizePreset preset)
    {
        _activePresetId = preset.Id;
        _mode = preset.ResolvedMode();
        _targetPeakDb = NormalizeAnalyzer.SnapLevelDb(preset.TargetPeakDb);
        _targetRmsDb = NormalizeAnalyzer.SnapLevelDb(preset.TargetRmsDb);
        _targetLufs = NormalizeAnalyzer.SnapLufs(preset.TargetLufs);
        SyncRadios();
        RewriteTargets();
        PaintReadings();
        // 選択した時点でディスクへ残す（閉じる前に値が触られても Id が空で上書きされないよう）。
        PersistSettings(saveToDisk: true);
    }

    private void ClearPresetSelection()
    {
        if (_updatingPreset)
        {
            return;
        }

        _updatingPreset = true;
        try
        {
            if (_presetCombo.Items.Count > 0)
            {
                _presetCombo.SelectedIndex = 0;
            }
        }
        finally
        {
            _updatingPreset = false;
        }

        UpdatePresetActionEnabled();
    }

    private void UpdatePresetActionEnabled()
    {
        var enabled = !string.IsNullOrWhiteSpace(_activePresetId) && _activePresetId != PresetBlankId;
        _renameButton.IsEnabled = enabled;
        _deleteButton.IsEnabled = enabled;
    }

    private void SavePreset() =>
        RunWithAcceptSuppressed(() =>
        {
            var selected = TryGetSelectedPreset();
            var name = LibraryNameWindow.Ask(
                this,
                UiStrings.TitleNormalizePresetSave,
                selected?.Name ?? string.Empty,
                selectStem: false);
            if (name is null)
            {
                return;
            }

            name = name.Trim();
            if (name.Length == 0)
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.ErrorNormalizePresetNameEmpty,
                    UiStrings.TitleNormalizePresetSave,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var presets = NormalizePreset.NormalizeList(AppStorage.Settings.NormalizePresets)
                .Select(p => p.Clone())
                .ToList();
            NormalizePreset? target = null;
            if (selected is not null
                && string.Equals(selected.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                target = presets.FirstOrDefault(p =>
                    string.Equals(p.Id, selected.Id, StringComparison.OrdinalIgnoreCase));
            }

            target ??= NormalizePreset.FindByName(presets, name);
            if (target is not null
                && (selected is null
                    || !string.Equals(target.Id, selected.Id, StringComparison.OrdinalIgnoreCase)))
            {
                var replace = OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.WarnNormalizePresetReplaceName(target.Name),
                    UiStrings.TitleNormalizePresetReplace,
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Warning,
                    MessageBoxResult.Cancel);
                if (replace != MessageBoxResult.OK)
                {
                    return;
                }
            }

            if (target is null)
            {
                target = NormalizePreset.Create(
                    name,
                    _mode,
                    _targetPeakDb,
                    _targetRmsDb,
                    _targetLufs);
                presets.Add(target);
            }
            else
            {
                target.Name = name;
                target.Mode = (int)_mode;
                target.TargetPeakDb = _targetPeakDb;
                target.TargetRmsDb = _targetRmsDb;
                target.TargetLufs = _targetLufs;
            }

            AppStorage.Settings.NormalizePresets = [.. presets];
            _activePresetId = target.Id;
            PersistSettings(saveToDisk: true);
            ReloadPresetCombo();
            Dispatcher.BeginInvoke(FocusActiveTarget, DispatcherPriority.Input);
        });

    private void RenamePreset() =>
        RunWithAcceptSuppressed(() =>
        {
            var selected = TryGetSelectedPreset();
            if (selected is null)
            {
                return;
            }

            var name = LibraryNameWindow.Ask(
                this,
                UiStrings.TitleNormalizePresetRename,
                selected.Name,
                selectStem: false);
            if (name is null)
            {
                return;
            }

            name = name.Trim();
            if (name.Length == 0)
            {
                OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.ErrorNormalizePresetNameEmpty,
                    UiStrings.TitleNormalizePresetRename,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            if (string.Equals(selected.Name, name, StringComparison.Ordinal))
            {
                return;
            }

            var presets = NormalizePreset.NormalizeList(AppStorage.Settings.NormalizePresets)
                .Select(p => p.Clone())
                .ToList();
            var target = presets.FirstOrDefault(p =>
                string.Equals(p.Id, selected.Id, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return;
            }

            var conflict = NormalizePreset.FindByName(presets, name);
            if (conflict is not null
                && !string.Equals(conflict.Id, target.Id, StringComparison.OrdinalIgnoreCase))
            {
                var replace = OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.WarnNormalizePresetReplaceName(conflict.Name),
                    UiStrings.TitleNormalizePresetReplace,
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Warning,
                    MessageBoxResult.Cancel);
                if (replace != MessageBoxResult.OK)
                {
                    return;
                }

                presets.RemoveAll(p =>
                    string.Equals(p.Id, conflict.Id, StringComparison.OrdinalIgnoreCase));
            }

            target.Name = name;
            AppStorage.Settings.NormalizePresets = [.. presets];
            _activePresetId = target.Id;
            PersistSettings(saveToDisk: true);
            ReloadPresetCombo();
            Dispatcher.BeginInvoke(() => _presetCombo.Focus(), DispatcherPriority.Input);
        });

    private void DeletePreset() =>
        RunWithAcceptSuppressed(() =>
        {
            var selected = TryGetSelectedPreset();
            if (selected is null)
            {
                return;
            }

            var confirm = OwnerCenteredMessageBox.Show(
                this,
                UiStrings.WarnNormalizePresetDelete(selected.Name),
                UiStrings.TitleNormalizePresetDelete,
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning,
                MessageBoxResult.Cancel);
            if (confirm != MessageBoxResult.OK)
            {
                return;
            }

            AppStorage.Settings.NormalizePresets = NormalizePreset.NormalizeList(AppStorage.Settings.NormalizePresets)
                .Where(p => !string.Equals(p.Id, selected.Id, StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Clone())
                .ToArray();
            _activePresetId = PresetBlankId;
            PersistSettings(saveToDisk: true);
            ReloadPresetCombo();
        });

    private NormalizePreset? TryGetSelectedPreset() =>
        _presetCombo.SelectedItem is PresetItem { Preset: { } preset } ? preset : null;

    private void PersistSettings(bool saveToDisk)
    {
        if (saveToDisk)
        {
            AppStorage.Settings.SaveNormalizeDialogState(
                _mode,
                _targetPeakDb,
                _targetRmsDb,
                _targetLufs,
                _activePresetId);
            return;
        }

        AppStorage.Settings.ApplyNormalizeTargets(
            _mode,
            _targetPeakDb,
            _targetRmsDb,
            _targetLufs,
            _activePresetId);
    }

    private bool TryAccept()
    {
        if (_blockAccept || _accepted || !IsVisible)
        {
            return false;
        }

        // Closed でも保存するが、適用前に確定しておく。
        PersistSettings(saveToDisk: true);
        _accepted = true;
        DialogResult = true;
        Close();
        return true;
    }

    private void CancelAndClose()
    {
        if (_blockAccept || _accepted)
        {
            return;
        }

        _accepted = false;
        DialogResult = false;
        Close();
    }

    private RoundedButton CreateDialogButton(
        string text,
        bool accept,
        bool accent = false,
        bool isDefault = false)
    {
        var button = new RoundedButton
        {
            Content = text,
            MinWidth = DesignMetrics.ConfirmSaveButtonWidth,
            Height = DesignMetrics.AudioDialogButtonHeight,
            Margin = new Thickness(8, 0, 0, 0),
        };
        // Esc では閉じない（マニュアルどおり）。キャンセルは Alt+C／Cancel クリック。
        AppDialogKeys.PrepareActionButton(button, isDefault, isCancel: false);
        if (accent)
        {
            ActionButtonLooks.ApplyAccent(button);
        }
        else
        {
            ActionButtonLooks.ApplyClear(button);
        }

        button.Click += (_, _) =>
        {
            if (accept)
            {
                TryAccept();
            }
            else
            {
                CancelAndClose();
            }
        };
        return button;
    }

    private static RoundedButton CreateActionButton(string text, bool accent)
    {
        var button = new RoundedButton
        {
            Content = text,
            MinWidth = 52,
            Height = 24,
            Margin = new Thickness(0, 0, 4, 0),
            Padding = new Thickness(6, 0, 6, 0),
        };
        if (accent)
        {
            ActionButtonLooks.ApplyAccent(button);
        }
        else
        {
            ActionButtonLooks.ApplyClear(button);
        }

        return button;
    }

    private static RadioButton CreateRadio(string content, bool isChecked)
    {
        // 文字列 Content の _ は AccessText／AccessKey になる。
        // マウスクリックと AccessKey が重なると IME 環境で落ちることがあるので TextBlock にする。
        // Alt+K／R／L は OnWindowPreviewKeyDown → ActivateMode で処理する。
        var caption = new TextBlock { Text = FormatRadioCaption(content) };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryForeBrush");
        var radio = new RadioButton
        {
            Content = caption,
            IsChecked = isChecked,
            GroupName = "NormalizeMode",
            VerticalContentAlignment = VerticalAlignment.Center,
            Focusable = true,
            IsTabStop = true,
        };
        radio.SetResourceReference(ForegroundProperty, "PrimaryForeBrush");
        return radio;
    }

    /// <summary>AccessKey 用の <c>_</c> だけ外し、日本語の <c>(K)</c> 表記は残す。</summary>
    private static string FormatRadioCaption(string label)
    {
        if (string.IsNullOrEmpty(label))
        {
            return label;
        }

        if (label.Length >= 4
            && label[^1] == ')'
            && label[^3] == '_'
            && label[^4] == '('
            && char.IsLetterOrDigit(label[^2]))
        {
            return string.Concat(label.AsSpan(0, label.Length - 3), label.AsSpan(label.Length - 2));
        }

        return label.Replace("_", string.Empty, StringComparison.Ordinal);
    }

    private static Label CreateAccessLabel(string text, UIElement target, double minWidth)
    {
        var label = new Label
        {
            Content = text,
            Target = target,
            Padding = new Thickness(0),
            MinWidth = Math.Ceiling(Math.Max(minWidth, PickerChrome.LabelColumnWidth(text))),
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        label.SetResourceReference(ForegroundProperty, "PrimaryForeBrush");
        var access = new Style(typeof(AccessText));
        access.Setters.Add(new Setter(TextElement.ForegroundProperty, new DynamicResourceExtension("PrimaryForeBrush")));
        label.Resources.Add(typeof(AccessText), access);
        return label;
    }

    private static TextBlock ReadingValue(double width)
    {
        var block = PickerChrome.MonoValue(emphasize: true);
        block.Width = width;
        block.MinWidth = width;
        return block;
    }

    private static Brush LevelBrush(float db)
    {
        if (!float.IsFinite(db))
        {
            return MutedBrush();
        }

        if (db >= 0)
        {
            return TrafficBrush(LoudnessTraffic.Danger);
        }

        return TrafficBrush(LoudnessTraffic.Safe);
    }

    private static Brush TrafficBrush(LoudnessTraffic traffic)
    {
        var key = traffic switch
        {
            LoudnessTraffic.Caution => "LoudnessCautionBrush",
            LoudnessTraffic.Danger => "LoudnessDangerBrush",
            LoudnessTraffic.Safe => "LoudnessSafeBrush",
            _ => "MutedForeBrush",
        };
        return WpfControlHelpers.FrozenBrush(Theme.Get(key));
    }

    private static Brush MutedBrush() =>
        WpfControlHelpers.FrozenBrush(Theme.Get("MutedForeBrush"));

    private static string FormatReading(float value)
    {
        if (!float.IsFinite(value))
        {
            return "--.-";
        }

        return value.ToString("0.0", CultureInfo.InvariantCulture).PadLeft(5);
    }

    private static string FormatLevelBox(double levelDb) =>
        Math.Round(levelDb, 1, MidpointRounding.AwayFromZero)
            .ToString("0.0", CultureInfo.InvariantCulture);

    private static bool TryParseLevel(string text, out double levelDb)
    {
        levelDb = 0;
        text = text.Trim()
            .Replace("dB", "", StringComparison.OrdinalIgnoreCase)
            .Replace("LKFS", "", StringComparison.OrdinalIgnoreCase)
            .Replace("LUFS", "", StringComparison.OrdinalIgnoreCase)
            .Replace(" ", "", StringComparison.Ordinal);
        if (text.Length == 0 || text is "+" or "-" or "." or "+." or "-.")
        {
            return false;
        }

        return (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out levelDb)
                || double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out levelDb))
            && double.IsFinite(levelDb);
    }
}
