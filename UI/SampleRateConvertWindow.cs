using System.Globalization;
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

internal readonly record struct SampleRateConvertResult(bool Accepted, int SampleRate, bool HeaderOnly);

/// <summary>S 用。出力レートとヘッダのみ変更の可否を選ぶモーダル。</summary>
internal sealed class SampleRateConvertWindow : Window
{
    private readonly AudioDocument _document;
    private readonly int _sourceRate;
    private readonly ComboBox _rateCombo;
    private readonly ComboBox _semitoneCombo;
    private readonly TextBox _customBox;
    private readonly CheckBox _headerOnlyBox;
    private readonly TextBlock _sizeText;
    private readonly Brush _sizeNormalBrush;
    private readonly Brush _sizeEditedBrush;
    private readonly RoundedButton _previewButton;
    private readonly RoundedButton _acceptButton;
    private readonly RoundedButton _cancelButton;
    private readonly Action<int, bool>? _onPreview;
    private readonly Action<int, bool>? _onSizePreview;

    private bool _updatingRate;
    private bool _updatingSemitone;
    private bool _updatingCustom;
    private bool _accepted;
    private int _selectedRate;

    private sealed class SemitoneItem(int semitones)
    {
        public int Semitones { get; } = semitones;

        public override string ToString() => UiStrings.FormatSignedSemitones(Semitones);
    }

    public bool HeaderOnly => _headerOnlyBox.IsChecked == true;

    /// <summary>出力サンプルレート一覧（高いレートから順）。</summary>
    internal static IReadOnlyList<int> BuildPresetSampleRates()
    {
        var rates = new int[FormatConvert.SampleRates.Length];
        for (var i = 0; i < rates.Length; i++)
        {
            rates[i] = FormatConvert.SampleRates[rates.Length - 1 - i];
        }

        return rates;
    }

    public static SampleRateConvertResult Show(
        Window owner,
        AudioDocument document,
        int? initialRate = null,
        bool? headerOnly = null,
        Action<SampleRateConvertWindow>? prepare = null,
        Action<int, bool>? onPreview = null,
        Action<int, bool>? onSizePreview = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var dialog = new SampleRateConvertWindow(
            document,
            initialRate,
            headerOnly,
            onPreview,
            onSizePreview)
        {
            Owner = owner,
        };
        prepare?.Invoke(dialog);
        WindowPaintReveal.EnsureRevealedForDialog(owner);
        AcrylicDialogChrome.ShowDialog(dialog);
        return new SampleRateConvertResult(
            dialog._accepted,
            dialog._accepted ? dialog._selectedRate : document.SampleRate,
            dialog._accepted && dialog.HeaderOnly);
    }

    private SampleRateConvertWindow(
        AudioDocument document,
        int? initialRate,
        bool? headerOnly,
        Action<int, bool>? onPreview,
        Action<int, bool>? onSizePreview)
    {
        _document = document;
        _sourceRate = FormatConvert.IsValidSampleRate(document.SampleRate)
            ? document.SampleRate
            : DefaultAudioFormat.SampleRate;
        _selectedRate = initialRate is int initial && FormatConvert.IsValidSampleRate(initial)
            ? initial
            : _sourceRate;
        _onPreview = onPreview;
        _onSizePreview = onSizePreview;
        _sizeNormalBrush = (Brush)FindResource("PrimaryForeBrush");
        _sizeEditedBrush = WpfControlHelpers.FrozenBrush(Theme.Get("StatusBarErrorDetailForeBrush"));

        Title = UiStrings.LabelSampleRateConvert;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Foreground = (Brush)FindResource("PrimaryForeBrush");
        AcrylicDialogChrome.Prepare(
            this,
            onPainted: ScheduleDialogFocus,
            activateOnReveal: true);

        _rateCombo = CreateCombo(140);
        foreach (var rate in BuildPresetSampleRates())
        {
            _rateCombo.Items.Add(new AudioRateItem(rate));
        }

        _rateCombo.SelectionChanged += (_, _) =>
        {
            if (_updatingRate || _rateCombo.SelectedItem is not AudioRateItem item)
            {
                return;
            }

            SetSelectedRate(item.Hertz, syncRateCombo: false, syncCustom: true, syncSemitone: true);
        };

        _semitoneCombo = CreateCombo(140);
        for (var semi = PitchShift.MaxSemitones; semi >= PitchShift.MinSemitones; semi--)
        {
            _semitoneCombo.Items.Add(new SemitoneItem(semi));
        }

        _semitoneCombo.SelectionChanged += (_, _) =>
        {
            if (_updatingSemitone || _semitoneCombo.SelectedItem is not SemitoneItem item)
            {
                return;
            }

            var rate = FormatConvert.SampleRateFromSemitoneOffset(_sourceRate, item.Semitones);
            SetSelectedRate(rate, syncRateCombo: true, syncCustom: true, syncSemitone: false);
        };

        _customBox = PickerChrome.ValueBoxChars(PickerChrome.CustomRateChars);
        _customBox.Text = _selectedRate.ToString(CultureInfo.InvariantCulture);
        _customBox.TextChanged += (_, _) =>
        {
            if (_updatingCustom)
            {
                return;
            }

            if (TryReadCustom(_customBox, out var customRate))
            {
                SetSelectedRate(customRate, syncRateCombo: true, syncCustom: false, syncSemitone: true);
            }
            else
            {
                NotifySizePreview();
            }
        };
        _customBox.LostKeyboardFocus += (_, _) => RewriteCustomBox();
        _customBox.PreviewMouseWheel += (_, e) =>
        {
            if (TryNudgeCustom(Math.Sign(e.Delta)))
            {
                e.Handled = true;
            }
        };
        _customBox.PreviewKeyDown += OnCustomPreviewKeyDown;

        _headerOnlyBox = PickerChrome.Option(UiStrings.LabelSampleRateHeaderOnly);
        _headerOnlyBox.IsChecked = headerOnly ?? AppStorage.Settings.SampleRateHeaderOnly;
        _headerOnlyBox.Checked += (_, _) =>
        {
            PersistSettings(saveToDisk: true);
            NotifySizePreview();
        };
        _headerOnlyBox.Unchecked += (_, _) =>
        {
            PersistSettings(saveToDisk: true);
            NotifySizePreview();
        };

        _sizeText = PickerChrome.MonoValue();
        _sizeText.TextAlignment = TextAlignment.Left;
        _sizeText.MinWidth = PickerChrome.CharBoxWidth(28);

        _previewButton = CreateActionButton(UiStrings.ButtonSampleRateConvertPreview);
        _previewButton.Click += (_, _) => TryPreview();
        _previewButton.IsEnabled = _onPreview is not null;
        _previewButton.Visibility = _onPreview is null ? Visibility.Collapsed : Visibility.Visible;

        _acceptButton = CreateDialogButton(UiStrings.ButtonOkMnemonic, accept: true, accent: true, isDefault: true);
        _cancelButton = CreateDialogButton(UiStrings.ButtonCancelMnemonic, accept: false);

        var rateLabelWidth = PickerChrome.LabelColumnWidth(
            UiStrings.LabelSampleRateConvertOutput,
            UiStrings.LabelSampleRateConvertSemitones,
            UiStrings.LabelSampleRateConvertCustom,
            UiStrings.LabelSampleRateConvertSize);
        var root = new StackPanel { MinWidth = 420 };
        root.Children.Add(BuildLabeledRow(UiStrings.LabelSampleRateConvertOutput, _rateCombo, rateLabelWidth));
        root.Children.Add(BuildLabeledRow(
            UiStrings.LabelSampleRateConvertSemitones,
            _semitoneCombo,
            rateLabelWidth,
            topMargin: 8));
        root.Children.Add(BuildCustomRow(rateLabelWidth));
        root.Children.Add(_headerOnlyBox);
        root.Children.Add(BuildSizeRow(rateLabelWidth));

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0),
        };
        buttons.Children.Add(_previewButton);
        buttons.Children.Add(_acceptButton);
        buttons.Children.Add(_cancelButton);
        root.Children.Add(buttons);

        AcrylicDialogChrome.SetBody(this, root, DesignMetrics.AudioPad);
        PickerChrome.ReleaseInputOnBlankClick(this);
        AppDialogKeys.Attach(this, CancelAndClose);
        PreviewKeyDown += OnWindowPreviewKeyDown;

        SyncRateCombo();
        SyncSemitoneCombo();
        NotifySizePreview();
        Loaded += (_, _) => ScheduleDialogFocus();
        Activated += (_, _) =>
        {
            if (!IsEnabled || IsKeyboardFocusWithin)
            {
                return;
            }

            ScheduleDialogFocus();
        };
        Closed += (_, _) => PersistSettings(saveToDisk: true);
    }

    private void ScheduleDialogFocus()
    {
        if (!IsEnabled || WindowPaintReveal.IsPending(this))
        {
            return;
        }

        Dispatcher.BeginInvoke(EnsureDialogFocus, DispatcherPriority.Input);
        Dispatcher.BeginInvoke(EnsureDialogFocus, DispatcherPriority.ContextIdle);
    }

    private void EnsureDialogFocus()
    {
        if (!IsVisible || !IsEnabled || WindowPaintReveal.IsPending(this))
        {
            return;
        }

        if (!_rateCombo.IsKeyboardFocusWithin
            && !_semitoneCombo.IsKeyboardFocusWithin
            && !_customBox.IsKeyboardFocusWithin)
        {
            _rateCombo.Focus();
        }
    }

    private StackPanel BuildCustomRow(double labelWidth)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 8, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(CreateAccessLabel(UiStrings.LabelSampleRateConvertCustom, _customBox, labelWidth));
        row.Children.Add(_customBox);
        row.Children.Add(PickerChrome.Unit(UiStrings.LabelHertz));
        return row;
    }

    private StackPanel BuildSizeRow(double labelWidth)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 10, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var label = new TextBlock
        {
            Text = UiStrings.LabelSampleRateConvertSize,
            MinWidth = Math.Ceiling(Math.Max(labelWidth, PickerChrome.LabelColumnWidth(UiStrings.LabelSampleRateConvertSize))),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryForeBrush");
        row.Children.Add(label);
        row.Children.Add(_sizeText);
        return row;
    }

    private static StackPanel BuildLabeledRow(
        string caption,
        UIElement field,
        double labelWidth,
        double topMargin = 0)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, topMargin, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(CreateAccessLabel(caption, field, labelWidth));
        row.Children.Add(field);
        return row;
    }

    private void SetSelectedRate(int rate, bool syncRateCombo, bool syncCustom, bool syncSemitone)
    {
        if (!FormatConvert.IsValidSampleRate(rate))
        {
            return;
        }

        _selectedRate = rate;
        if (syncRateCombo)
        {
            SyncRateCombo();
        }

        if (syncCustom)
        {
            RewriteCustomBox();
        }

        if (syncSemitone)
        {
            SyncSemitoneCombo();
        }

        NotifySizePreview();
    }

    private void SyncRateCombo()
    {
        _updatingRate = true;
        try
        {
            // プルダウンはプリセット固定。任意 Hz のナッジで項目を増やさない。
            AudioRateItem? match = null;
            foreach (AudioRateItem item in _rateCombo.Items)
            {
                if (item.Hertz == _selectedRate)
                {
                    match = item;
                    break;
                }
            }

            _rateCombo.SelectedItem = match;
        }
        finally
        {
            _updatingRate = false;
        }
    }

    private void SyncSemitoneCombo()
    {
        _updatingSemitone = true;
        try
        {
            SemitoneItem? match = null;
            if (FormatConvert.TrySemitoneOffsetFromSampleRates(_sourceRate, _selectedRate, out var semis))
            {
                foreach (SemitoneItem item in _semitoneCombo.Items)
                {
                    if (item.Semitones == semis)
                    {
                        match = item;
                        break;
                    }
                }
            }

            _semitoneCombo.SelectedItem = match;
        }
        finally
        {
            _updatingSemitone = false;
        }
    }

    private void RewriteCustomBox()
    {
        var text = _selectedRate.ToString(CultureInfo.InvariantCulture);
        if (string.Equals(_customBox.Text, text, StringComparison.Ordinal))
        {
            return;
        }

        _updatingCustom = true;
        try
        {
            _customBox.Text = text;
        }
        finally
        {
            _updatingCustom = false;
        }
    }

    private bool TryNudgeCustom(int direction)
    {
        if (direction == 0)
        {
            return false;
        }

        var current = TryReadCustom(_customBox, out var parsed) ? parsed : _selectedRate;
        var step = FormatConvert.SampleRateNudgeStep(
            (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift,
            (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control
                && (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.None);
        var next = FormatConvert.ApplySampleRateNudge(current, direction, step);
        SetSelectedRate(next, syncRateCombo: true, syncCustom: true, syncSemitone: true);
        return true;
    }

    private void NotifySizePreview()
    {
        RefreshEstimatedSize();
        UpdatePreviewEnabled();
        _onSizePreview?.Invoke(_selectedRate, HeaderOnly);
    }

    private void UpdatePreviewEnabled()
    {
        if (_onPreview is null)
        {
            _previewButton.IsEnabled = false;
            return;
        }

        _previewButton.IsEnabled =
            FormatConvert.IsValidSampleRate(_selectedRate) && _selectedRate != _sourceRate;
    }

    private void TryPreview()
    {
        if (_onPreview is null
            || !FormatConvert.IsValidSampleRate(_selectedRate)
            || _selectedRate == _sourceRate)
        {
            return;
        }

        _onPreview(_selectedRate, HeaderOnly);
    }

    private void RefreshEstimatedSize()
    {
        // ヘッダのみはフレーム数が変わらない。通常変換はレート比で尺（＝容量）が変わる。
        var estimateRate = HeaderOnly ? _sourceRate : _selectedRate;
        if (!FormatConvert.IsValidSampleRate(_selectedRate))
        {
            return;
        }

        var estimated = _document.EstimateFileBytesFor(
            estimateRate,
            _document.BitsPerSample,
            _document.Channels);
        _sizeText.Text = UiStrings.FormatFileBytes(estimated);
        _sizeText.Foreground = estimated != _document.CommittedFileBytes
            ? _sizeEditedBrush
            : _sizeNormalBrush;
    }

    private void PersistSettings(bool saveToDisk)
    {
        if (saveToDisk)
        {
            AppStorage.Settings.SaveSampleRateDialogState(HeaderOnly);
            return;
        }

        AppStorage.Settings.ApplySampleRateDialogState(HeaderOnly);
    }

    private bool TryAccept()
    {
        if (_accepted || !IsVisible)
        {
            return false;
        }

        if (!TryReadCustom(_customBox, out var rate))
        {
            rate = _selectedRate;
        }

        if (!FormatConvert.IsValidSampleRate(rate))
        {
            return false;
        }

        if (rate == _sourceRate)
        {
            CancelAndClose();
            return true;
        }

        _selectedRate = rate;
        PersistSettings(saveToDisk: true);
        _accepted = true;
        DialogResult = true;
        Close();
        return true;
    }

    private void CancelAndClose()
    {
        if (_accepted)
        {
            return;
        }

        _accepted = false;
        DialogResult = false;
        Close();
    }

    private void OnCustomPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Up or Key.Down)
        {
            if (TryNudgeCustom(key == Key.Up ? 1 : -1))
            {
                e.Handled = true;
            }

            return;
        }

        if (key == Key.Enter)
        {
            e.Handled = true;
            TryAccept();
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;

        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.R))
        {
            e.Handled = true;
            _rateCombo.Focus();
            _rateCombo.IsDropDownOpen = true;
            return;
        }

        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.T))
        {
            e.Handled = true;
            _semitoneCombo.Focus();
            _semitoneCombo.IsDropDownOpen = true;
            return;
        }

        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.Z))
        {
            e.Handled = true;
            _customBox.Focus();
            _customBox.SelectAll();
            return;
        }

        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.H))
        {
            e.Handled = true;
            _headerOnlyBox.IsChecked = _headerOnlyBox.IsChecked != true;
            return;
        }

        if (AppDialogKeys.IsAltLetter(key, modifiers, Key.V))
        {
            e.Handled = true;
            if (_previewButton.IsEnabled)
            {
                TryPreview();
            }

            return;
        }

        // レート／半音 Combo にフォーカスがあるときは一覧の移動だけ。任意 Hz の 1Hz ナッジは
        // カスタム欄フォーカス時（OnCustomPreviewKeyDown）に限る。
        if (key is Key.Up or Key.Down
            && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows))
                == ModifierKeys.None
            && !_rateCombo.IsKeyboardFocusWithin
            && !_semitoneCombo.IsKeyboardFocusWithin
            && !_customBox.IsKeyboardFocusWithin)
        {
            if (TryNudgeCustom(key == Key.Up ? 1 : -1))
            {
                e.Handled = true;
            }
        }
    }

    private RoundedButton CreateActionButton(string text)
    {
        var button = new RoundedButton
        {
            Content = text,
            MinWidth = DesignMetrics.ConfirmSaveButtonWidth,
            Height = DesignMetrics.AudioDialogButtonHeight,
            Margin = new Thickness(8, 0, 0, 0),
        };
        ActionButtonLooks.ApplyOrange(button);
        return button;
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
            Margin = new Thickness(0, 0, 8, 0),
        };
        label.SetResourceReference(ForegroundProperty, "PrimaryForeBrush");
        var access = new Style(typeof(AccessText));
        access.Setters.Add(new Setter(TextElement.ForegroundProperty, new DynamicResourceExtension("PrimaryForeBrush")));
        label.Resources.Add(typeof(AccessText), access);
        return label;
    }

    private static bool TryReadCustom(TextBox box, out int value)
    {
        value = 0;
        var text = box.Text.Trim().Replace(",", "", StringComparison.Ordinal);
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
            && FormatConvert.IsValidSampleRate(value);
    }
}
