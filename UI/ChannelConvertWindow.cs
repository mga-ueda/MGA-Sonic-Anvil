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

internal readonly record struct ChannelConvertResult(bool Accepted, ChannelMixMatrix? Matrix);

/// <summary>C 用。出力 ch・ミックス行列・プリセットでチャンネル変換するモーダル。</summary>
internal sealed class ChannelConvertWindow : Window
{
    private const string PresetBlankId = "";

    private readonly int _sourceChannels;
    private readonly string[] _sourceLabels;
    private readonly ComboBox _presetCombo;
    private readonly ComboBox _outputCombo;
    private readonly RoundedButton _saveButton;
    private readonly RoundedButton _renameButton;
    private readonly RoundedButton _deleteButton;
    private readonly RoundedButton _acceptButton;
    private readonly RoundedButton _cancelButton;
    private readonly Grid _matrixHost;
    private readonly Action<ChannelMixMatrix>? _onPreview;
    private readonly Action<int>? _onSizePreview;

    private ChannelMixMatrix _matrix;
    private bool[] _invertRows;
    private TextBox[,]? _cellBoxes;
    private CheckBox[]? _invertChecks;
    private int _selectedDest;
    private int _selectedSource;
    private bool _updatingCells;
    private bool _updatingPreset;
    private bool _updatingOutput;
    private bool _swallowNextEnter;
    private bool _blockAccept;
    private bool _accepted;
    private string _activePresetId = PresetBlankId;
    private float[]? _baselineGains;
    private bool[]? _baselineInverts;
    private int _baselineSourceChannels;
    private int _baselineDestChannels;

    private sealed class PresetItem
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public ChannelConvertPreset? Preset { get; init; }
        public bool IsSystem { get; init; }
    }

    public ChannelMixMatrix CurrentMatrix =>
        _matrix.WithRowInverts(_invertRows);

    public static ChannelConvertResult Show(
        Window owner,
        int sourceChannels,
        string[]? sourceLabels = null,
        ChannelMixMatrix? initial = null,
        Action<ChannelConvertWindow>? prepare = null,
        Action<ChannelMixMatrix>? onPreview = null,
        Action<int>? onSizePreview = null)
    {
        var dialog = new ChannelConvertWindow(
            sourceChannels,
            sourceLabels,
            initial,
            onPreview,
            onSizePreview)
        {
            Owner = owner,
        };
        prepare?.Invoke(dialog);
        WindowPaintReveal.EnsureRevealedForDialog(owner);
        AcrylicDialogChrome.ShowDialog(dialog);
        return new ChannelConvertResult(
            dialog._accepted,
            dialog._accepted ? dialog.CurrentMatrix : null);
    }

    private ChannelConvertWindow(
        int sourceChannels,
        string[]? sourceLabels,
        ChannelMixMatrix? initial,
        Action<ChannelMixMatrix>? onPreview,
        Action<int>? onSizePreview)
    {
        _sourceChannels = Math.Clamp(sourceChannels < 1 ? 1 : sourceChannels, 1, ChannelLayout.MaxChannels);
        _sourceLabels = BuildSourceLabels(_sourceChannels, sourceLabels);
        _onPreview = onPreview;
        _onSizePreview = onSizePreview;
        _matrix = (initial ?? ChannelMixMatrix.BuildDefaultDownmix(_sourceChannels, Math.Min(2, _sourceChannels)))
            .Resize(_sourceChannels, initial?.DestChannels ?? Math.Min(2, _sourceChannels));
        if (_matrix.SourceChannels != _sourceChannels)
        {
            _matrix = _matrix.Resize(_sourceChannels, _matrix.DestChannels);
        }

        _invertRows = new bool[_matrix.DestChannels];
        _activePresetId = AppStorage.Settings.ActiveChannelConvertPresetId ?? PresetBlankId;

        Title = UiStrings.LabelChannelConvert;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Foreground = (Brush)FindResource("PrimaryForeBrush");
        AcrylicDialogChrome.Prepare(
            this,
            onPainted: ScheduleDialogFocus,
            activateOnReveal: true);

        _presetCombo = CreateCombo(220);
        _presetCombo.DisplayMemberPath = nameof(PresetItem.Name);
        _presetCombo.SelectedValuePath = nameof(PresetItem.Id);
        _presetCombo.SelectionChanged += (_, _) =>
        {
            if (_updatingPreset || _presetCombo.SelectedItem is not PresetItem item)
            {
                return;
            }

            if (item.Preset is null)
            {
                _activePresetId = PresetBlankId;
                // 空白選択は新規保存できるよう有効のまま。基準は持たない。
                _baselineGains = null;
                _baselineInverts = null;
                UpdatePresetActionEnabled();
                PersistSettings(saveToDisk: true);
                return;
            }

            ApplyPreset(item.Preset);
        };

        _outputCombo = CreateCombo(72);
        for (var i = 1; i <= ChannelLayout.MaxChannels; i++)
        {
            _outputCombo.Items.Add(i);
        }

        _outputCombo.SelectionChanged += (_, _) =>
        {
            if (_updatingOutput || _outputCombo.SelectedItem is not int dest)
            {
                return;
            }

            SetDestChannels(dest);
        };

        _saveButton = CreateActionButton(UiStrings.LabelChannelConvertPresetSave, accent: true);
        _saveButton.Click += (_, _) => SavePreset();
        _renameButton = CreateActionButton(UiStrings.LabelChannelConvertPresetRename, accent: false);
        ActionButtonLooks.ApplyOrange(_renameButton);
        _renameButton.Click += (_, _) => RenamePreset();
        _deleteButton = CreateActionButton(UiStrings.LabelChannelConvertPresetDelete, accent: false);
        _deleteButton.Click += (_, _) => DeletePreset();

        _matrixHost = new Grid { Margin = new Thickness(0, 4, 0, 0) };

        _acceptButton = CreateDialogButton(UiStrings.ButtonOkMnemonic, accept: true, accent: true, isDefault: true);
        _cancelButton = CreateDialogButton(UiStrings.ButtonCancelMnemonic, accept: false);

        var presetLabelWidth = PickerChrome.LabelColumnWidth(UiStrings.LabelChannelConvertPreset);
        var outputLabelWidth = PickerChrome.LabelColumnWidth(UiStrings.LabelChannelConvertOutputChannels);
        var root = new StackPanel { MinWidth = 420 };
        root.Children.Add(BuildLabeledRow(UiStrings.LabelChannelConvertPreset, _presetCombo, presetLabelWidth, BuildPresetActions()));
        root.Children.Add(BuildLabeledRow(UiStrings.LabelChannelConvertOutputChannels, _outputCombo, outputLabelWidth));
        root.Children.Add(_matrixHost);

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

        RebuildMatrixUi();
        ReloadPresetCombo();
        SyncOutputCombo();
        _onSizePreview?.Invoke(_matrix.DestChannels);

        Loaded += (_, _) => ScheduleDialogFocus();
        Activated += (_, _) =>
        {
            if (!IsEnabled || _blockAccept || IsKeyboardFocusWithin || HasVisibleOwnedDialog())
            {
                return;
            }

            ScheduleDialogFocus();
        };
        Closed += (_, _) => PersistSettings(saveToDisk: true);
    }

    private void ScheduleDialogFocus()
    {
        if (!IsEnabled || _blockAccept || WindowPaintReveal.IsPending(this) || HasVisibleOwnedDialog())
        {
            return;
        }

        Dispatcher.BeginInvoke(EnsureDialogFocus, DispatcherPriority.Input);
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

        ForegroundActivation.BringToFront(this);
        FocusPresetCombo();
        if (!IsKeyboardFocusWithin)
        {
            FocusPresetCombo();
        }
    }

    private void FocusPresetCombo()
    {
        _presetCombo.Focus();
        Keyboard.Focus(_presetCombo);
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

    private StackPanel BuildPresetActions()
    {
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(6, 0, 0, 0),
        };
        actions.Children.Add(_saveButton);
        actions.Children.Add(_renameButton);
        actions.Children.Add(_deleteButton);
        return actions;
    }

    private static StackPanel BuildLabeledRow(
        string labelText,
        UIElement field,
        double labelWidth,
        UIElement? trailing = null)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 1, 0, 8),
        };
        var label = CreateAccessLabel(labelText, field, labelWidth);
        label.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(label);
        if (trailing is null)
        {
            row.Children.Add(field);
        }
        else
        {
            var wrap = new StackPanel { Orientation = Orientation.Horizontal };
            wrap.Children.Add(field);
            wrap.Children.Add(trailing);
            row.Children.Add(wrap);
        }

        return row;
    }

    private void RebuildMatrixUi()
    {
        _matrixHost.Children.Clear();
        _matrixHost.RowDefinitions.Clear();
        _matrixHost.ColumnDefinitions.Clear();

        var dest = _matrix.DestChannels;
        var source = _matrix.SourceChannels;
        if (_invertRows.Length != dest)
        {
            var next = new bool[dest];
            Array.Copy(_invertRows, next, Math.Min(_invertRows.Length, dest));
            _invertRows = next;
        }

        _cellBoxes = new TextBox[dest, source];
        _invertChecks = new CheckBox[dest];
        _selectedDest = Math.Clamp(_selectedDest, 0, Math.Max(0, dest - 1));
        _selectedSource = Math.Clamp(_selectedSource, 0, Math.Max(0, source - 1));

        // header + dest rows
        _matrixHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var d = 0; d < dest; d++)
        {
            _matrixHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        // output label + source cols + invert
        _matrixHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var s = 0; s < source; s++)
        {
            _matrixHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        _matrixHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        for (var s = 0; s < source; s++)
        {
            var header = new TextBlock
            {
                Text = _sourceLabels[s],
                Margin = new Thickness(4, 0, 4, 4),
                HorizontalAlignment = HorizontalAlignment.Center,
                FontSize = 11,
            };
            header.SetResourceReference(TextBlock.ForegroundProperty, "MutedForeBrush");
            Grid.SetRow(header, 0);
            Grid.SetColumn(header, s + 1);
            _matrixHost.Children.Add(header);
        }

        var invertHeader = new TextBlock
        {
            Text = UiStrings.LabelChannelConvertInvertMix,
            Margin = new Thickness(8, 0, 8, 4),
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        invertHeader.SetResourceReference(TextBlock.ForegroundProperty, "MutedForeBrush");
        Grid.SetRow(invertHeader, 0);
        Grid.SetColumn(invertHeader, source + 1);
        _matrixHost.Children.Add(invertHeader);

        _updatingCells = true;
        try
        {
            for (var d = 0; d < dest; d++)
            {
                var rowLabel = new TextBlock
                {
                    Text = UiStrings.LabelChannelConvertOutput(d + 1),
                    Margin = new Thickness(0, 0, 8, 2),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                rowLabel.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryForeBrush");
                Grid.SetRow(rowLabel, d + 1);
                Grid.SetColumn(rowLabel, 0);
                _matrixHost.Children.Add(rowLabel);

                for (var s = 0; s < source; s++)
                {
                    var box = PickerChrome.ValueBoxChars(7);
                    box.Width = PickerChrome.CharBoxWidth(7);
                    box.Margin = new Thickness(2);
                    var destIndex = d;
                    var sourceIndex = s;
                    box.GotKeyboardFocus += (sender, _) =>
                    {
                        SelectCell(destIndex, sourceIndex);
                        // Tab / Shift+Tab 移動時も数値全体を選択（小数点で単語分割されないように）。
                        if (sender is TextBox focused)
                        {
                            focused.SelectAll();
                        }
                    };
                    // 未フォーカス時のクリックで全選択（キャレット配置で選択が消えないようにする）。
                    box.PreviewMouseLeftButtonDown += (sender, e) =>
                    {
                        SelectCell(destIndex, sourceIndex);
                        if (sender is TextBox focused && !focused.IsKeyboardFocusWithin)
                        {
                            focused.Focus();
                            focused.SelectAll();
                            e.Handled = true;
                        }
                    };
                    // "100.0 %" は小数点で単語分割されるので、ダブルクリックは常に全選択。
                    box.MouseDoubleClick += (sender, e) =>
                    {
                        if (sender is not TextBox focused)
                        {
                            return;
                        }

                        focused.SelectAll();
                        e.Handled = true;
                    };
                    box.TextChanged += (_, _) =>
                    {
                        if (_updatingCells)
                        {
                            return;
                        }

                        if (!TryParsePercent(box.Text, out var percent))
                        {
                            return;
                        }

                        WriteCell(destIndex, sourceIndex, ChannelMixMatrix.PercentToLinear(percent), keepSign: true);
                        ApplyCellForeground(box, percent);
                    };
                    box.LostKeyboardFocus += (_, _) =>
                    {
                        if (_updatingCells)
                        {
                            return;
                        }

                        // 入力後のフォーカス外れで 100 → 100.0 % などへ整形。
                        RewriteCell(destIndex, sourceIndex);
                    };
                    box.PreviewKeyDown += (_, e) =>
                    {
                        var key = e.Key == Key.System ? e.SystemKey : e.Key;
                        if (key is not (Key.Up or Key.Down))
                        {
                            return;
                        }

                        e.Handled = true;
                        SelectCell(destIndex, sourceIndex);
                        NudgeSelected(key == Key.Up ? 1 : -1, e.IsRepeat);
                    };
                    _cellBoxes[d, s] = box;
                    Grid.SetRow(box, d + 1);
                    Grid.SetColumn(box, s + 1);
                    _matrixHost.Children.Add(box);
                    RewriteCell(d, s);
                }

                var invert = PickerChrome.Option(string.Empty);
                invert.IsChecked = _invertRows[d];
                invert.Margin = new Thickness(8, 0, 8, 0);
                invert.HorizontalAlignment = HorizontalAlignment.Center;
                var capturedDest = d;
                invert.Checked += (_, _) =>
                {
                    _invertRows[capturedDest] = true;
                    MarkPresetDirty();
                };
                invert.Unchecked += (_, _) =>
                {
                    _invertRows[capturedDest] = false;
                    MarkPresetDirty();
                };
                _invertChecks[d] = invert;
                Grid.SetRow(invert, d + 1);
                Grid.SetColumn(invert, source + 1);
                _matrixHost.Children.Add(invert);
            }
        }
        finally
        {
            _updatingCells = false;
        }
    }

    private void RewriteCell(int dest, int source)
    {
        if (_cellBoxes is null)
        {
            return;
        }

        var linear = _matrix[dest, source];
        var percent = ChannelMixMatrix.LinearToPercent(Math.Abs(linear));
        var box = _cellBoxes[dest, source];
        box.Text = UiStrings.FormatChannelConvertPercent(percent);
        ApplyCellForeground(box, percent);
    }

    /// <summary>100% 以上は原色赤、50〜99% はオレンジ、0% は通常色、それ以外はシアン。</summary>
    private static void ApplyCellForeground(TextBox box, double percent)
    {
        var snapped = Math.Round(percent, 1, MidpointRounding.AwayFromZero);
        if (snapped >= 100.0)
        {
            // LoudnessDanger は暗めなので、ゲイン強調用に原色赤を使う。
            box.Foreground = WpfControlHelpers.FrozenBrush(Colors.Red);
            return;
        }

        if (snapped >= 50.0 && snapped <= 99.0)
        {
            box.Foreground = WpfControlHelpers.FrozenBrush(Colors.Orange);
            return;
        }

        var key = Math.Abs(snapped) < 0.05 ? "PrimaryForeBrush" : "AccentCyanBrush";
        box.Foreground = WpfControlHelpers.FrozenBrush(Theme.Get(key));
    }

    private void WriteCell(int dest, int source, float linearAbs, bool keepSign)
    {
        var sign = keepSign && _matrix[dest, source] < 0 ? -1f : 1f;
        var next = sign * Math.Abs(linearAbs);
        if (Math.Abs(_matrix[dest, source] - next) < 1e-6f)
        {
            return;
        }

        _matrix[dest, source] = next;
        MarkPresetDirty();
    }

    private void SelectCell(int dest, int source)
    {
        _selectedDest = dest;
        _selectedSource = source;
    }

    private void NudgeSelected(int direction, bool isRepeat = false)
    {
        if (direction == 0)
        {
            return;
        }

        var step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10.0 : 1.0;
        var linear = _matrix[_selectedDest, _selectedSource];
        // 表示（0.1%）基準で増減しないと、70.710…% が 70.7 停止に毎回引っかかる。
        var current = Math.Round(
            ChannelMixMatrix.LinearToPercent(Math.Abs(linear)),
            1,
            MidpointRounding.AwayFromZero);
        var raw = NextNudgePercent(current, direction, step);
        var proposed = ApplyNudgeSoftStops(current, raw);

        // 押しっぱなしの Key リピートだと、50 / 70.7 / 100 に着地した直後に通過してしまう。
        // 停止点からの離脱は「キーを離して再度押す」ときだけ許可する。
        if (isRepeat && IsNudgeSoftStop(current) && Math.Abs(proposed - current) > 0.05)
        {
            return;
        }

        WriteCell(_selectedDest, _selectedSource, ChannelMixMatrix.PercentToLinear(proposed), keepSign: true);
        _updatingCells = true;
        try
        {
            RewriteCell(_selectedDest, _selectedSource);
        }
        finally
        {
            _updatingCells = false;
        }
    }

    private static bool IsNudgeSoftStop(double percent) =>
        NudgeSoftStops.Any(stop => Math.Abs(percent - stop) < 0.05);

    /// <summary>
    /// 停止点（70.7 など）を離れるときは小数を切り捨て、整数％へ乗せる。
    /// 例: 70.7↑→71、70.7↓→70、70.7 Shift+↑→80。
    /// </summary>
    internal static double NextNudgePercent(double current, int direction, double step)
    {
        step = Math.Abs(step);
        double raw;
        if (IsNudgeSoftStop(current))
        {
            var whole = Math.Floor(current + 1e-9);
            if (direction > 0)
            {
                raw = whole + step;
            }
            else
            {
                // 小数があればまず切り捨て（70.7→70）。整数停止点（100）は step 分下げる。
                raw = Math.Abs(current - whole) < 0.05 ? whole - step : whole;
            }
        }
        else
        {
            raw = current + (direction * step);
        }

        return Math.Clamp(raw, 0, 200);
    }

    /// <summary>↑↓ / Shift+↑↓ 共通の3段階停止（約 −6 dB / −3 dB / 0 dB）。</summary>
    internal static readonly double[] NudgeSoftStops = [50.0, 70.7, 100.0];

    /// <summary>
    /// 停止点に差しかかれば一旦そこへ。すでに停止点にいるときだけ通過できる。
    /// current / proposed は 0.1% 揃え前提。Shift 有無は step 側だけで、停止は共通。
    /// </summary>
    internal static double ApplyNudgeSoftStops(double current, double proposed)
    {
        if (proposed > current)
        {
            foreach (var stop in NudgeSoftStops)
            {
                // 下から stop 未満 → stop 以上へ入ったら止める（ちょうど着地も含む）。
                if (current < stop && proposed >= stop)
                {
                    return stop;
                }
            }
        }
        else if (proposed < current)
        {
            for (var i = NudgeSoftStops.Length - 1; i >= 0; i--)
            {
                var stop = NudgeSoftStops[i];
                if (current > stop && proposed <= stop)
                {
                    return stop;
                }
            }
        }

        return proposed;
    }

    private void SetDestChannels(int destChannels)
    {
        destChannels = Math.Clamp(destChannels, 1, ChannelLayout.MaxChannels);
        if (destChannels == _matrix.DestChannels)
        {
            return;
        }

        // 出力本数変更時は下書きとして自動割当。その後の手動編集は自由。
        _matrix = ChannelMixMatrix.BuildAutoFill(_sourceChannels, destChannels, _sourceLabels);
        _invertRows = new bool[_matrix.DestChannels];
        MarkPresetDirty();
        RebuildMatrixUi();
        _onSizePreview?.Invoke(destChannels);
    }

    private void SyncOutputCombo()
    {
        _updatingOutput = true;
        try
        {
            _outputCombo.SelectedItem = _matrix.DestChannels;
        }
        finally
        {
            _updatingOutput = false;
        }
    }

    private void ApplyPreset(ChannelConvertPreset preset)
    {
        _activePresetId = preset.Id;
        _matrix = preset.ResolveMatrix(_sourceChannels, _sourceLabels);
        _invertRows = new bool[_matrix.DestChannels];
        SyncOutputCombo();
        RebuildMatrixUi();
        CaptureBaseline();
        UpdatePresetActionEnabled();
        PersistSettings(saveToDisk: true);
        _onSizePreview?.Invoke(_matrix.DestChannels);
    }

    private void CaptureBaseline()
    {
        _baselineGains = (float[])_matrix.Gains.Clone();
        _baselineInverts = (bool[])_invertRows.Clone();
        _baselineSourceChannels = _matrix.SourceChannels;
        _baselineDestChannels = _matrix.DestChannels;
    }

    private bool IsDirtyFromBaseline()
    {
        if (_baselineGains is null || _baselineInverts is null)
        {
            return true;
        }

        if (_matrix.SourceChannels != _baselineSourceChannels
            || _matrix.DestChannels != _baselineDestChannels
            || _matrix.Gains.Length != _baselineGains.Length
            || _invertRows.Length != _baselineInverts.Length)
        {
            return true;
        }

        for (var i = 0; i < _invertRows.Length; i++)
        {
            if (_invertRows[i] != _baselineInverts[i])
            {
                return true;
            }
        }

        for (var i = 0; i < _matrix.Gains.Length; i++)
        {
            if (Math.Abs(_matrix.Gains[i] - _baselineGains[i]) > 1e-6f)
            {
                return true;
            }
        }

        return false;
    }

    private void MarkPresetDirty()
    {
        // 選択中のプリセットはそのまま。差分があれば保存を有効にする。
        UpdatePresetActionEnabled();
    }

    private void ReloadPresetCombo()
    {
        _updatingPreset = true;
        try
        {
            var user = ChannelConvertPreset.NormalizeList(AppStorage.Settings.ChannelConvertPresets);
            AppStorage.Settings.ChannelConvertPresets = user;
            var items = new List<PresetItem>
            {
                new() { Id = PresetBlankId, Name = UiStrings.LabelChannelConvertPresetBlank, Preset = null },
            };
            foreach (var preset in ChannelConvertPreset.SystemPresets())
            {
                items.Add(new PresetItem
                {
                    Id = preset.Id,
                    Name = preset.Name,
                    Preset = preset,
                    IsSystem = true,
                });
            }

            foreach (var preset in user)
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
            if (selected.Preset is not null)
            {
                _matrix = selected.Preset.ResolveMatrix(_sourceChannels, _sourceLabels);
                _invertRows = new bool[_matrix.DestChannels];
                SyncOutputCombo();
                RebuildMatrixUi();
                CaptureBaseline();
                _onSizePreview?.Invoke(_matrix.DestChannels);
            }
            else
            {
                _baselineGains = null;
                _baselineInverts = null;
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
        var selected = TryGetSelectedPresetItem();
        var userSelected = selected is { Preset: not null, IsSystem: false };
        _renameButton.IsEnabled = userSelected;
        _deleteButton.IsEnabled = userSelected;
        // プリセット選択中は未変更なら保存不可。空白は新規保存のため常に可。
        _saveButton.IsEnabled = selected?.Preset is null || IsDirtyFromBaseline();
    }

    private void SavePreset() =>
        RunWithAcceptSuppressed(() =>
        {
            if (!_saveButton.IsEnabled)
            {
                return;
            }

            var selected = TryGetSelectedPresetItem();
            var seedName = selected is { IsSystem: false, Preset: { } p } ? p.Name : string.Empty;
            var name = LibraryNameWindow.Ask(
                this,
                UiStrings.TitleChannelConvertPresetSave,
                seedName,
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
                    UiStrings.ErrorChannelConvertPresetNameEmpty,
                    UiStrings.TitleChannelConvertPresetSave,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var presets = ChannelConvertPreset.NormalizeList(AppStorage.Settings.ChannelConvertPresets)
                .Select(p => p.Clone())
                .ToList();
            ChannelConvertPreset? target = null;
            if (selected is { IsSystem: false, Preset: not null }
                && string.Equals(selected.Preset.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                target = presets.FirstOrDefault(p =>
                    string.Equals(p.Id, selected.Preset.Id, StringComparison.OrdinalIgnoreCase));
            }

            target ??= ChannelConvertPreset.FindByName(presets, name);
            if (target is not null
                && (selected?.Preset is null
                    || !string.Equals(target.Id, selected.Preset.Id, StringComparison.OrdinalIgnoreCase)))
            {
                var replace = OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.WarnChannelConvertPresetReplaceName(target.Name),
                    UiStrings.TitleChannelConvertPresetReplace,
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Warning,
                    MessageBoxResult.Cancel);
                if (replace != MessageBoxResult.OK)
                {
                    return;
                }
            }

            var matrix = CurrentMatrix;
            if (target is null)
            {
                target = ChannelConvertPreset.Create(name, matrix);
                presets.Add(target);
            }
            else
            {
                target.Name = name;
                target.SourceChannels = matrix.SourceChannels;
                target.DestChannels = matrix.DestChannels;
                target.Gains = (float[])matrix.Gains.Clone();
            }

            AppStorage.Settings.ChannelConvertPresets = [.. presets];
            _activePresetId = target.Id;
            PersistSettings(saveToDisk: true);
            ReloadPresetCombo();
        });

    private void RenamePreset() =>
        RunWithAcceptSuppressed(() =>
        {
            var selected = TryGetSelectedPresetItem();
            if (selected is not { IsSystem: false, Preset: { } preset })
            {
                return;
            }

            var name = LibraryNameWindow.Ask(
                this,
                UiStrings.TitleChannelConvertPresetRename,
                preset.Name,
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
                    UiStrings.ErrorChannelConvertPresetNameEmpty,
                    UiStrings.TitleChannelConvertPresetRename,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            if (string.Equals(preset.Name, name, StringComparison.Ordinal))
            {
                return;
            }

            var presets = ChannelConvertPreset.NormalizeList(AppStorage.Settings.ChannelConvertPresets)
                .Select(p => p.Clone())
                .ToList();
            var target = presets.FirstOrDefault(p =>
                string.Equals(p.Id, preset.Id, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return;
            }

            var conflict = ChannelConvertPreset.FindByName(presets, name);
            if (conflict is not null
                && !string.Equals(conflict.Id, target.Id, StringComparison.OrdinalIgnoreCase))
            {
                var replace = OwnerCenteredMessageBox.Show(
                    this,
                    UiStrings.WarnChannelConvertPresetReplaceName(conflict.Name),
                    UiStrings.TitleChannelConvertPresetReplace,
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
            AppStorage.Settings.ChannelConvertPresets = [.. presets];
            _activePresetId = target.Id;
            PersistSettings(saveToDisk: true);
            ReloadPresetCombo();
            Dispatcher.BeginInvoke(() => _presetCombo.Focus(), DispatcherPriority.Input);
        });

    private void DeletePreset() =>
        RunWithAcceptSuppressed(() =>
        {
            var selected = TryGetSelectedPresetItem();
            if (selected is not { IsSystem: false, Preset: { } preset })
            {
                return;
            }

            var confirm = OwnerCenteredMessageBox.Show(
                this,
                UiStrings.WarnChannelConvertPresetDelete(preset.Name),
                UiStrings.TitleChannelConvertPresetDelete,
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning,
                MessageBoxResult.Cancel);
            if (confirm != MessageBoxResult.OK)
            {
                return;
            }

            AppStorage.Settings.ChannelConvertPresets = ChannelConvertPreset.NormalizeList(AppStorage.Settings.ChannelConvertPresets)
                .Where(p => !string.Equals(p.Id, preset.Id, StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Clone())
                .ToArray();
            _activePresetId = PresetBlankId;
            PersistSettings(saveToDisk: true);
            ReloadPresetCombo();
        });

    private PresetItem? TryGetSelectedPresetItem() =>
        _presetCombo.SelectedItem as PresetItem;

    private void PersistSettings(bool saveToDisk)
    {
        if (saveToDisk)
        {
            AppStorage.Settings.SaveChannelConvertDialogState(_activePresetId);
            return;
        }

        AppStorage.Settings.ApplyChannelConvertPresetId(_activePresetId);
    }

    private bool TryAccept()
    {
        if (_blockAccept || _accepted || !IsVisible)
        {
            return false;
        }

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

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_blockAccept || HasVisibleOwnedDialog())
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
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

        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.U))
        {
            e.Handled = true;
            _outputCombo.Focus();
            _outputCombo.IsDropDownOpen = true;
            return;
        }

        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.P))
        {
            e.Handled = true;
            FocusPresetCombo();
            _presetCombo.IsDropDownOpen = true;
            return;
        }

        if (key == Key.Space
            && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows))
                == ModifierKeys.None
            && _onPreview is not null
            && !_presetCombo.IsKeyboardFocusWithin
            && !_outputCombo.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            _onPreview(CurrentMatrix);
            return;
        }

        // セルの ↑↓ は TextBox 側のみ（ここで二重に Nudge すると停止点を飛び越す）。

        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.O))
        {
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
            if ((_presetCombo.IsKeyboardFocusWithin && _presetCombo.IsDropDownOpen)
                || (_outputCombo.IsKeyboardFocusWithin && _outputCombo.IsDropDownOpen))
            {
                return;
            }

            if (_swallowNextEnter)
            {
                _swallowNextEnter = false;
                e.Handled = true;
                return;
            }

            if (!e.Handled)
            {
                e.Handled = true;
                TryAccept();
            }
        }
    }

    private void RunWithAcceptSuppressed(Action action)
    {
        BeginDialogDismissBlock();
        try
        {
            action();
        }
        finally
        {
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

    private static ComboBox CreateCombo(double minWidth)
    {
        var combo = new ComboBox
        {
            MinWidth = minWidth,
            Height = 24,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        combo.SetResourceReference(StyleProperty, "LibraryComboBoxStyle");
        combo.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "DarkComboBoxItemStyle");
        return combo;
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

    private static string[] BuildSourceLabels(int channels, string[]? labels)
    {
        var result = new string[channels];
        for (var i = 0; i < channels; i++)
        {
            if (labels is not null && i < labels.Length && !string.IsNullOrWhiteSpace(labels[i]))
            {
                result[i] = labels[i];
            }
            else
            {
                result[i] = UiStrings.LabelChannelConvertSource(i + 1);
            }
        }

        return result;
    }

    private static bool TryParsePercent(string text, out double percent)
    {
        percent = 0;
        text = text.Trim().Replace("%", "", StringComparison.Ordinal).Trim();
        if (text.Length == 0 || text is "+" or "-" or "." or "+." or "-.")
        {
            return false;
        }

        return (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out percent)
                || double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out percent))
            && double.IsFinite(percent);
    }
}
