using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

/// <summary>
/// ラウドネス左の VST インサート（最大 8・左右 4+4）。エディタ専用。
/// Ctrl+クリックでバイパス。Ctrl+Shift+クリックで全バイパス／全オン切替。空スロットは認識済み一覧から選択。
/// 見た目はダイアログの OK／Cancel（<see cref="RoundedButton"/> + <see cref="ActionButtonLooks"/>）に揃える。
/// </summary>
internal sealed class VstInsertRackView : Grid
{
    /// <summary>設定コピー用クリップボード。タブ横断で使うためラックに静的保持。</summary>
    private static VstInsertSlotSnapshot? _settingsClipboard;

    private readonly RoundedButton[] _slots = new RoundedButton[VstInsertChain.MaxSlots];
    private readonly Grid _content;
    private readonly ComboBox _presetCombo;
    private readonly RoundedButton _presetSaveButton;
    private readonly RoundedButton _presetDeleteButton;
    private readonly RoundedButton _allBypassButton;
    private DocumentSession? _session;
    private Action? _onChanged;
    private Action<int>? _openEditor;
    /// <summary>
    /// 割り当てコールバック。第 4 引数は初期 StateBlob、第 5 引数は初期バイパス
    /// （設定ペースト用。通常のインサートは null / false）。
    /// </summary>
    private Action<int, VstPickerEntry, bool, byte[]?, bool>? _assignPlugin;
    private Action<int, int>? _moveSlot;
    private Func<bool>? _canInsertAllTabs;
    /// <summary>永続化前にライブ state をスロットへ書き戻す（MainWindow）。</summary>
    private Action? _captureStates;
    /// <summary>永続内容／バイパスを全タブへ反映する（MainWindow）。</summary>
    private Action? _syncPersistedToAllTabs;
    /// <summary>
    /// 永続化で他タブの設定が消えるとき、置き換えるか中止するかを問う（MainWindow）。
    /// Cancel なら記憶しない。未設定なら確認せず進む。
    /// </summary>
    private Func<int, MessageBoxResult>? _confirmPersistReplace;
    /// <summary>
    /// 使用中スロットへペーストするとき、置き換えるか中止するかを問う（MainWindow）。
    /// 第 2 引数は全タブペーストか。Cancel なら貼らない。
    /// </summary>
    private Func<int, bool, MessageBoxResult>? _confirmPasteReplace;
    /// <summary>
    /// 全タブの同じ番号を空ける（MainWindow）。
    /// 引数はスロット番号と、消す対象の表示名／パス／ClassId（名前一致が必須）。
    /// </summary>
    private Action<int, string?, string?, string?>? _clearMatchingSlotOnAllTabs;
    /// <summary>
    /// 設定クリップボードを全タブの同じスロット番号へだけ貼る（MainWindow）。
    /// 第 3 引数が false のときはアクティブ以外のみ（ロードは呼び出し側の Assign に任せる）。
    /// 他スロットは触らない。
    /// </summary>
    private Action<int, VstInsertSlotSnapshot, bool>? _pasteSettingsToAllTabs;
    /// <summary>
    /// プリセット適用で使用中スロットが消えるとき、置き換えるか中止するかを問う（MainWindow）。
    /// 第 2 引数は全タブ適用か。Cancel なら適用しない。
    /// </summary>
    private Func<VstInsertSlotSnapshot[], bool, MessageBoxResult>? _confirmPresetOverwrite;
    /// <summary>プリセットのスロット組を今のタブ／全タブへ載せる（MainWindow）。</summary>
    private Action<VstInsertSlotSnapshot[], bool>? _applyPresetChain;
    private bool _suppressPresetSelection;
    /// <summary>プルダウンを開いた時点の選択 Id。閉じたときに変わっていれば適用する。</summary>
    private string? _presetIdAtDropDownOpen;
    /// <summary>コンボ先頭の空欄（設定には保存しない）。適用後はここに戻して再適用できるようにする。</summary>
    private const string PresetBlankId = "__blank__";
    private Point _dragStart;
    /// <summary>掴んだ位置（元ボタン内座標）。ゴーストを指の下に貼り付ける。</summary>
    private Point _dragGrabOffset;
    private int _dragFrom = -1;
    private int _dragHover = -1;
    private bool _dragMoved;
    private RoundedButton? _dragSource;
    private readonly Border _dragGhost;
    private readonly TranslateTransform _dragGhostOffset = new();
    private readonly DropShadowEffect _dragGhostShadow = new()
    {
        BlurRadius = 10,
        ShadowDepth = 3,
        Direction = 270,
        Color = Colors.Black,
        Opacity = 0.55,
        RenderingBias = RenderingBias.Performance,
    };

    public VstInsertRackView()
    {
        Width = DesignMetrics.VstInsertRackWidth;
        MinWidth = DesignMetrics.VstInsertRackWidth;
        Height = DesignMetrics.SpectrumHeight;
        VerticalAlignment = VerticalAlignment.Stretch;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        ToolTip = UiStrings.TooltipVstInsertSlot;
        PreviewMouseMove += Rack_PreviewMouseMove;
        PreviewMouseLeftButtonUp += Rack_PreviewMouseLeftButtonUp;
        LostMouseCapture += Rack_LostMouseCapture;

        const int slotRows = VstInsertChain.MaxSlots / 2;
        const int gridRows = slotRows + 1;
        var cellMargin = new Thickness(DesignMetrics.VstInsertSlotMargin);
        var fontSize = DesignMetrics.VstInsertRackFontSize;
        var presetRowHeight = DesignMetrics.SpectrumHeight / gridRows;
        var slotsDesignHeight = DesignMetrics.SpectrumHeight - presetRowHeight;

        // プリセット行は Viewbox の外（他コンボと同じポップアップ見た目・ヒット）。
        // スロットだけ Viewbox で SpectrumHeight 内へ収める。
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(presetRowHeight) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var presetRow = new Grid
        {
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
        };
        presetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        presetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _content = new Grid
        {
            Width = DesignMetrics.VstInsertRackWidth,
            Height = slotsDesignHeight,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
        };
        _content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < slotRows; r++)
        {
            _content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        }

        _dragGhost = new Border
        {
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Opacity = 0.95,
            Padding = new Thickness(6, 1, 6, 1),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Effect = _dragGhostShadow,
            Child = new TextBlock
            {
                FontSize = fontSize,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            },
            RenderTransform = _dragGhostOffset,
        };
        DesignMetrics.BindCorner(_dragGhost);
        Panel.SetZIndex(_dragGhost, 100);

        // プルダウン内は他コンボと同じ LibraryComboBoxStyle / DarkComboBoxItemStyle に揃える。
        _presetCombo = new ComboBox
        {
            MinHeight = 0,
            MaxHeight = presetRowHeight,
            Margin = cellMargin,
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ToolTip = UiStrings.TooltipVstInsertPreset,
            DisplayMemberPath = nameof(VstInsertChainPreset.Name),
        };
        _presetCombo.SetResourceReference(StyleProperty, "LibraryComboBoxStyle");
        _presetCombo.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "DarkComboBoxItemStyle");
        _presetCombo.SelectedValuePath = nameof(VstInsertChainPreset.Id);
        _presetCombo.DropDownOpened += PresetCombo_DropDownOpened;
        _presetCombo.DropDownClosed += PresetCombo_DropDownClosed;
        _presetCombo.SelectionChanged += (_, _) => UpdatePresetActionEnabled();
        _presetCombo.MouseDoubleClick += (_, _) => RenameSelectedPreset();

        var renameItem = new MenuItem { Header = UiStrings.LabelVstInsertPresetRename };
        renameItem.Click += (_, _) => RenameSelectedPreset();
        _presetCombo.ContextMenu = new ContextMenu { Items = { renameItem } };

        // Save＝青（Accent）、Del＝赤（Clear）。ダイアログの OK／Cancel と同系。
        _presetSaveButton = CreateRackButton(
            UiStrings.LabelVstInsertPresetSave,
            UiStrings.TooltipVstInsertPresetSave,
            accent: true,
            onClick: SavePresetFromCurrentSlots);
        _presetSaveButton.FontSize = fontSize;
        _presetSaveButton.MinHeight = 0;
        _presetSaveButton.Margin = cellMargin;
        _presetSaveButton.Padding = new Thickness(1, 0, 1, 0);
        _presetSaveButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        _presetSaveButton.VerticalAlignment = VerticalAlignment.Stretch;

        _presetDeleteButton = CreateRackButton(
            UiStrings.LabelVstInsertPresetDelete,
            UiStrings.TooltipVstInsertPresetDelete,
            accent: false,
            onClick: DeleteSelectedPreset);
        _presetDeleteButton.FontSize = fontSize;
        _presetDeleteButton.MinHeight = 0;
        _presetDeleteButton.Margin = cellMargin;
        _presetDeleteButton.Padding = new Thickness(1, 0, 1, 0);
        _presetDeleteButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        _presetDeleteButton.VerticalAlignment = VerticalAlignment.Stretch;

        // Delete 右の小型電源（オレンジ）。全バイパス／全オン（Ctrl+Shift+クリックと同じ）。
        _allBypassButton = CreateRackButton(
            UiStrings.LabelVstInsertAllBypass,
            UiStrings.TooltipVstInsertAllBypass,
            accent: false,
            onClick: ToggleAllBypass);
        ApplyAllBypassButtonLook();
        _allBypassButton.FontSize = fontSize;
        _allBypassButton.FontWeight = FontWeights.Normal;
        _allBypassButton.MinHeight = 0;
        _allBypassButton.MinWidth = 0;
        _allBypassButton.Margin = cellMargin;
        _allBypassButton.Padding = new Thickness(2, 0, 2, 0);
        _allBypassButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        _allBypassButton.VerticalAlignment = VerticalAlignment.Stretch;

        var presetActions = new Grid();
        presetActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        presetActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        presetActions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_presetSaveButton, 0);
        Grid.SetColumn(_presetDeleteButton, 1);
        Grid.SetColumn(_allBypassButton, 2);
        presetActions.Children.Add(_presetSaveButton);
        presetActions.Children.Add(_presetDeleteButton);
        presetActions.Children.Add(_allBypassButton);

        Grid.SetColumn(_presetCombo, 0);
        Grid.SetColumn(presetActions, 1);
        presetRow.Children.Add(_presetCombo);
        presetRow.Children.Add(presetActions);

        for (var i = 0; i < VstInsertChain.MaxSlots; i++)
        {
            var index = i;
            var button = CreateRackButton(
                SlotNumberLabel(index),
                UiStrings.TooltipVstInsertSlot,
                accent: false,
                onClick: null);
            ApplySlotButtonLook(button, empty: true, persisted: false);
            button.Tag = index;
            button.FontSize = fontSize;
            button.MinHeight = 0;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Click += (_, _) => Slot_ClickFromButton(index);
            button.PreviewMouseLeftButtonDown += Slot_PreviewMouseLeftButtonDown;
            button.MouseRightButtonUp += Slot_MouseRightButtonUp;
            _slots[i] = button;
            Grid.SetColumn(button, i < slotRows ? 0 : 1);
            Grid.SetRow(button, i % slotRows);
            button.Margin = cellMargin;
            _content.Children.Add(button);
        }

        Grid.SetColumn(_dragGhost, 0);
        Grid.SetColumnSpan(_dragGhost, 2);
        Grid.SetRow(_dragGhost, 0);
        Grid.SetRowSpan(_dragGhost, slotRows);
        _content.Children.Add(_dragGhost);

        var slotsHost = new Viewbox
        {
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            Child = _content,
        };

        Grid.SetRow(presetRow, 0);
        Grid.SetRow(slotsHost, 1);
        Children.Add(presetRow);
        Children.Add(slotsHost);

        ReloadPresetCombo(selectId: null);
        ApplyTheme();
    }

    public void SetSession(
        DocumentSession? session,
        Action? onChanged = null,
        Action<int>? openEditor = null,
        Action<int, VstPickerEntry, bool, byte[]?, bool>? assignPlugin = null,
        Action<int, int>? moveSlot = null,
        Action? captureStates = null,
        Func<bool>? canInsertAllTabs = null,
        Action? syncPersistedToAllTabs = null,
        Action<int, string?, string?, string?>? clearMatchingSlotOnAllTabs = null,
        Func<int, MessageBoxResult>? confirmPersistReplace = null,
        Action<int, VstInsertSlotSnapshot, bool>? pasteSettingsToAllTabs = null,
        Func<int, bool, MessageBoxResult>? confirmPasteReplace = null,
        Func<VstInsertSlotSnapshot[], bool, MessageBoxResult>? confirmPresetOverwrite = null,
        Action<VstInsertSlotSnapshot[], bool>? applyPresetChain = null)
    {
        var gainedSession = _session is null && session is not null;
        _session = session;
        _onChanged = onChanged;
        _openEditor = openEditor;
        _assignPlugin = assignPlugin;
        _moveSlot = moveSlot;
        _captureStates = captureStates;
        _canInsertAllTabs = canInsertAllTabs;
        _syncPersistedToAllTabs = syncPersistedToAllTabs;
        _clearMatchingSlotOnAllTabs = clearMatchingSlotOnAllTabs;
        _confirmPersistReplace = confirmPersistReplace;
        _pasteSettingsToAllTabs = pasteSettingsToAllTabs;
        _confirmPasteReplace = confirmPasteReplace;
        _confirmPresetOverwrite = confirmPresetOverwrite;
        _applyPresetChain = applyPresetChain;
        Refresh();
        // エディタ表示に戻ったとき、設定ファイル上のプリセットをコンボへ載せる。
        if (gainedSession)
        {
            ReloadPresetsFromSettings();
        }
    }

    private static RoundedButton CreateRackButton(string label, string tip, bool accent, Action? onClick)
    {
        var button = new RoundedButton
        {
            Content = label,
            ToolTip = tip,
            FontSize = 11,
            Padding = new Thickness(6, 1, 6, 1),
            Margin = new Thickness(0, 0, 0, 1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Focusable = false,
        };
        ApplyRackLook(button, accent);

        if (onClick is not null)
        {
            button.Click += (_, _) => onClick();
        }

        return button;
    }

    /// <summary>スロット見た目の下地（枠 1px）。空き／通常／永続の色分けは <see cref="ApplySlotButtonLook"/>。</summary>
    private static void ApplyRackLook(RoundedButton button, bool accent)
    {
        if (accent)
        {
            ActionButtonLooks.ApplyAccent(button);
        }
        else
        {
            ActionButtonLooks.ApplyClear(button);
        }

        button.BorderSize = 1;
        button.InvalidateVisual();
    }

    /// <summary>電源ボタン。永続スロットと同系オレンジ、枠はラック他ボタンと同じ 1px。</summary>
    private void ApplyAllBypassButtonLook()
    {
        ActionButtonLooks.ApplyOrange(_allBypassButton);
        _allBypassButton.BorderSize = 1;
        _allBypassButton.InvalidateVisual();
    }

    /// <summary>
    /// 永続化中はオレンジ（空きでも番号だけ表示）。未永続の空きはグレー、通常の使用中は青。
    /// </summary>
    private static void ApplySlotButtonLook(RoundedButton button, bool empty, bool persisted)
    {
        if (persisted)
        {
            ActionButtonLooks.ApplyVstInsertPersist(button);
        }
        else if (empty)
        {
            ActionButtonLooks.ApplyVstInsertEmpty(button);
        }
        else
        {
            ActionButtonLooks.ApplyVstInsertFilled(button);
        }
    }

    private static bool SlotIsPersisted(int index) =>
        DocumentSessionStore.SnapshotHasPluginAt(AppStorage.Settings.DefaultVstInserts, index);

    public void Refresh()
    {
        for (var i = 0; i < VstInsertChain.MaxSlots; i++)
        {
            PaintSlot(i, dropTarget: i == _dragHover);
        }

        UpdatePresetActionEnabled();
    }

    /// <summary>
    /// スロット見た目。ドラッグ中は掴み元を空け、ドロップ先へ移動／入れ替えプレビューを出す。
    /// </summary>
    private void PaintSlot(int index, bool dropTarget)
    {
        var slots = _session?.VstInserts.Slots;
        var slot = slots?[index];
        var empty = slot is null || slot.IsEmpty;
        var lifted = _dragMoved && index == _dragFrom;
        var previewDrop = _dragMoved && dropTarget && _dragFrom >= 0 && slots is not null;
        var swapPreviewOnSource = lifted
            && _dragHover >= 0
            && slots is not null
            && !slots[_dragHover].IsEmpty;
        var button = _slots[index];

        if (previewDrop)
        {
            // ドロップ先に名前だけ載せる。青ハイライトは付けない。
            var from = slots![_dragFrom];
            var persisted = SlotIsPersisted(_dragFrom);
            button.Content = SlotLabel(from)
                ?? "?";
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Opacity = 1;
            ApplySlotButtonLook(button, empty: !persisted, persisted);
            return;
        }

        if (swapPreviewOnSource)
        {
            // 入れ替え時、元スロットには相手が入ってくるプレビュー。
            var incoming = slots![_dragHover];
            PaintFilledSlotLook(
                button,
                incoming,
                SlotIsPersisted(_dragHover),
                opacity: 0.7);
            return;
        }

        if (empty || lifted)
        {
            var persisted = SlotIsPersisted(index);
            button.Content = SlotNumberLabel(index);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.ToolTip = persisted
                ? UiStrings.TooltipVstInsertPersist
                : UiStrings.TooltipVstInsertSlot;
            // 持ち上げた穴は薄く。空き番号だけ残す。
            button.Opacity = lifted ? 0.35 : 1;
            ApplySlotButtonLook(button, empty: true, persisted && !lifted);
            return;
        }

        PaintFilledSlotLook(
            button,
            slot!,
            SlotIsPersisted(index),
            opacity: slot!.Bypassed || slot.Faulted ? 0.55 : 1);
    }

    private static void PaintFilledSlotLook(
        RoundedButton button,
        VstInsertSlot slot,
        bool persisted,
        double opacity)
    {
        button.Content = SlotLabel(slot) ?? "?";
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.ToolTip = UiStrings.TooltipVstInsertSlotFilled
            + (slot.Faulted ? "\n" + UiStrings.ErrorVstInsertLoadFailed : string.Empty)
            + (persisted ? "\n" + UiStrings.TooltipVstInsertPersist : string.Empty);
        button.Opacity = opacity;
        ApplySlotButtonLook(button, empty: false, persisted);
    }

    /// <summary>このタブをオフラインでバウンスできるか（有効スロットがあり、波形が空でない）。</summary>
    internal static bool SessionCanBounce(DocumentSession? session) =>
        session is not null
        && session.VstInserts.HasProcessableSlot
        && session.Document.FrameCount > 0;

    public void ApplyTheme()
    {
        _dragGhostShadow.Color = Theme.Get("UiDropShadowBrush");
        Refresh();
        _presetCombo.ToolTip = UiStrings.TooltipVstInsertPreset;
        _presetSaveButton.Content = UiStrings.LabelVstInsertPresetSave;
        _presetSaveButton.ToolTip = UiStrings.TooltipVstInsertPresetSave;
        ApplyRackLook(_presetSaveButton, accent: true);
        _presetDeleteButton.Content = UiStrings.LabelVstInsertPresetDelete;
        _presetDeleteButton.ToolTip = UiStrings.TooltipVstInsertPresetDelete;
        ApplyRackLook(_presetDeleteButton, accent: false);
        _allBypassButton.Content = UiStrings.LabelVstInsertAllBypass;
        _allBypassButton.ToolTip = UiStrings.TooltipVstInsertAllBypass;
        ApplyAllBypassButtonLook();
        if (_presetCombo.ContextMenu?.Items.OfType<MenuItem>().FirstOrDefault() is { } rename)
        {
            rename.Header = UiStrings.LabelVstInsertPresetRename;
        }

        // 空欄の表示名（Effect Preset）もテーマ／言語切替で更新する。
        ReloadPresetCombo(CurrentPresetComboId());
        UpdatePresetActionEnabled();
    }

    /// <summary>設定ファイル上のプリセット一覧をコンボへ載せ直す（選択は維持）。</summary>
    public void ReloadPresetsFromSettings() =>
        ReloadPresetCombo(CurrentPresetComboId());

    private static VstInsertChainPreset CreateBlankPresetItem() => new()
    {
        Id = PresetBlankId,
        Name = UiStrings.LabelVstInsertPresetBlank,
        Slots = [],
    };

    private static bool IsBlankPresetId(string? id) =>
        string.IsNullOrEmpty(id) || string.Equals(id, PresetBlankId, StringComparison.Ordinal);

    private static bool IsBlankPreset(VstInsertChainPreset? preset) =>
        preset is null || IsBlankPresetId(preset.Id);

    private string? CurrentPresetComboId() =>
        (_presetCombo.SelectedItem as VstInsertChainPreset)?.Id
        ?? _presetCombo.SelectedValue as string;

    /// <summary>空欄以外の、設定に保存されている選択中プリセット。</summary>
    private VstInsertChainPreset? TryGetSelectedStoredPreset()
    {
        if (_presetCombo.SelectedItem is not VstInsertChainPreset selected || IsBlankPreset(selected))
        {
            return null;
        }

        return VstInsertChainPreset.FindById(AppStorage.Settings.VstInsertChainPresets, selected.Id)
            ?? selected;
    }

    private void ReloadPresetCombo(string? selectId)
    {
        _suppressPresetSelection = true;
        try
        {
            var presets = VstInsertChainPreset.NormalizeList(AppStorage.Settings.VstInsertChainPresets);
            AppStorage.Settings.VstInsertChainPresets = presets;
            var blank = CreateBlankPresetItem();
            var items = new VstInsertChainPreset[presets.Length + 1];
            items[0] = blank;
            Array.Copy(presets, 0, items, 1, presets.Length);

            _presetCombo.ItemsSource = null;
            _presetCombo.ItemsSource = items;

            // null / 空欄 Id → 先頭の空欄。それ以外は保存済みプリセット。
            if (IsBlankPresetId(selectId))
            {
                _presetCombo.SelectedItem = blank;
                _presetCombo.SelectedValue = blank.Id;
                _presetCombo.SelectedIndex = 0;
            }
            else
            {
                var selected = VstInsertChainPreset.FindById(items, selectId);
                if (selected is not null && !IsBlankPreset(selected))
                {
                    _presetCombo.SelectedValue = selected.Id;
                    _presetCombo.SelectedItem = selected;
                }
                else
                {
                    _presetCombo.SelectedItem = blank;
                    _presetCombo.SelectedValue = blank.Id;
                    _presetCombo.SelectedIndex = 0;
                }
            }
        }
        finally
        {
            _suppressPresetSelection = false;
        }

        UpdatePresetActionEnabled();
    }

    private void UpdatePresetActionEnabled()
    {
        var selected = TryGetSelectedStoredPreset();
        var hasStoredSelection = selected is not null;
        _presetDeleteButton.IsEnabled = hasStoredSelection;
        if (_presetCombo.ContextMenu is { } menu)
        {
            menu.IsEnabled = hasStoredSelection;
        }

        _presetSaveButton.IsEnabled = CanSavePreset(selected);
        UpdateAllBypassButtonLook();
    }

    /// <summary>
    /// 電源ボタン。使用中スロットが無ければ無効。全バイパス時はスロット同様に薄く。
    /// </summary>
    private void UpdateAllBypassButtonLook()
    {
        var anyFilled = false;
        var anyOn = false;
        if (_session is not null)
        {
            var slots = _session.VstInserts.Slots;
            for (var i = 0; i < VstInsertChain.MaxSlots; i++)
            {
                var slot = slots[i];
                if (slot.IsEmpty)
                {
                    continue;
                }

                anyFilled = true;
                if (!slot.Bypassed)
                {
                    anyOn = true;
                    break;
                }
            }
        }

        _allBypassButton.IsEnabled = anyFilled;
        _allBypassButton.Opacity = anyFilled && !anyOn ? 0.55 : 1;
    }

    /// <summary>
    /// 選中プリセットと同じ内容なら Save 不要。空欄でスロットも空なら新規保存する物もない。
    /// </summary>
    private bool CanSavePreset(VstInsertChainPreset? selected)
    {
        if (_session is null)
        {
            return false;
        }

        var current = DocumentSessionStore.CaptureChain(_session.VstInserts);
        if (selected is not null)
        {
            return !DocumentSessionStore.ChainSnapshotsEqual(current, selected.Slots);
        }

        return DocumentSessionStore.SnapshotHasAnyPlugin(current);
    }

    private void PresetCombo_DropDownOpened(object? sender, EventArgs e)
    {
        _presetIdAtDropDownOpen = CurrentPresetComboId();
        // 開いているあいだはラック全体のスロット用 Tip が前面に出ないようにする。
        ToolTip = null;
        _presetCombo.ToolTip = null;
    }

    private void PresetCombo_DropDownClosed(object? sender, EventArgs e)
    {
        ToolTip = UiStrings.TooltipVstInsertSlot;
        _presetCombo.ToolTip = UiStrings.TooltipVstInsertPreset;
        if (_suppressPresetSelection || _session is null)
        {
            return;
        }

        if (_presetCombo.SelectedItem is not VstInsertChainPreset preset)
        {
            ReloadPresetCombo(PresetBlankId);
            return;
        }

        // 開いたときと同じ項目のまま閉じた（Escape など）ときは何もしない。
        if (string.Equals(preset.Id, _presetIdAtDropDownOpen, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // 空欄へ戻しただけ。適用はしない。
        if (IsBlankPreset(preset))
        {
            return;
        }

        ApplySelectedPreset(preset, _presetIdAtDropDownOpen);
    }

    private void ApplySelectedPreset(VstInsertChainPreset preset, string? previousSelectedId)
    {
        if (IsBlankPreset(preset))
        {
            ReloadPresetCombo(PresetBlankId);
            return;
        }

        if (_session is null || _applyPresetChain is null)
        {
            ReloadPresetCombo(previousSelectedId);
            return;
        }

        // コンボ上の参照ではなく、設定に保存された最新スナップショットを使う。
        var stored = VstInsertChainPreset.FindById(AppStorage.Settings.VstInsertChainPresets, preset.Id)
            ?? preset;
        var slots = DocumentSessionStore.NormalizeDefaultInserts(stored.Slots);
        var allTabs = false;
        if (_canInsertAllTabs?.Invoke() == true)
        {
            var scope = OwnerCenteredMessageBox.Show(
                Window.GetWindow(this),
                UiStrings.AskVstInsertPresetApplyScope,
                UiStrings.TitleVstInsertPresetApply,
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question,
                MessageBoxResult.Yes,
                UiStrings.ButtonVstInsertPresetThisTab,
                UiStrings.ButtonVstInsertPresetAllTabs);
            if (scope == MessageBoxResult.Cancel)
            {
                // 適用はしないが選択は残す（続けて削除／改名できるようにする）。
                ReloadPresetCombo(stored.Id);
                return;
            }

            allTabs = scope == MessageBoxResult.No;
        }

        if (_confirmPresetOverwrite?.Invoke(slots, allTabs) == MessageBoxResult.Cancel)
        {
            ReloadPresetCombo(stored.Id);
            return;
        }

        _captureStates?.Invoke();
        _applyPresetChain(slots, allTabs);
        // 適用後も選択を残す（削除／改名ができるようにする）。
        // 同じプリセットの再適用は、いったん Effect Preset（空欄）を選んでから選び直す。
        ReloadPresetCombo(stored.Id);
    }

    private void SavePresetFromCurrentSlots()
    {
        if (_session is null)
        {
            return;
        }

        _captureStates?.Invoke();
        var slots = DocumentSessionStore.CaptureChain(_session.VstInserts);
        var selected = TryGetSelectedStoredPreset();
        var owner = Window.GetWindow(this);
        var name = LibraryNameWindow.Ask(
            owner,
            UiStrings.TitleVstInsertPresetSave,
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
                owner,
                UiStrings.ErrorVstInsertPresetNameEmpty,
                UiStrings.TitleVstInsertPresetSave,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var presets = VstInsertChainPreset.NormalizeList(AppStorage.Settings.VstInsertChainPresets)
            .Select(p => p.Clone())
            .ToList();

        // 選択中と同名ならそのプリセットを更新。別名で既存があれば上書き確認。
        VstInsertChainPreset? target = null;
        if (selected is not null
            && string.Equals(selected.Name, name, StringComparison.OrdinalIgnoreCase))
        {
            target = presets.FirstOrDefault(p =>
                string.Equals(p.Id, selected.Id, StringComparison.OrdinalIgnoreCase));
        }

        target ??= VstInsertChainPreset.FindByName(presets, name);
        if (target is not null
            && (selected is null
                || !string.Equals(target.Id, selected.Id, StringComparison.OrdinalIgnoreCase)))
        {
            var replace = OwnerCenteredMessageBox.Show(
                owner,
                UiStrings.WarnVstInsertPresetReplaceName(target.Name),
                UiStrings.TitleVstInsertPresetReplace,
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
            target = VstInsertChainPreset.Create(name, slots);
            presets.Add(target);
        }
        else
        {
            target.Name = name;
            target.Slots = DocumentSessionStore.NormalizeDefaultInserts(slots);
        }

        AppStorage.Settings.VstInsertChainPresets = [.. presets];
        AppStorage.Save();
        // 保存したプリセットを選択したままにする（続けて削除／改名できるようにする）。
        ReloadPresetCombo(target.Id);
    }

    private void DeleteSelectedPreset()
    {
        var selected = TryGetSelectedStoredPreset();
        if (selected is null)
        {
            return;
        }

        var owner = Window.GetWindow(this);
        var confirm = OwnerCenteredMessageBox.Show(
            owner,
            UiStrings.WarnVstInsertPresetDelete(selected.Name),
            UiStrings.TitleVstInsertPresetDelete,
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);
        if (confirm != MessageBoxResult.OK)
        {
            return;
        }

        var presets = VstInsertChainPreset.NormalizeList(AppStorage.Settings.VstInsertChainPresets)
            .Where(p => !string.Equals(p.Id, selected.Id, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Clone())
            .ToArray();
        AppStorage.Settings.VstInsertChainPresets = presets;
        AppStorage.Save();
        ReloadPresetCombo(PresetBlankId);
    }

    private void RenameSelectedPreset()
    {
        var selected = TryGetSelectedStoredPreset();
        if (selected is null)
        {
            return;
        }

        var owner = Window.GetWindow(this);
        var name = LibraryNameWindow.Ask(
            owner,
            UiStrings.TitleVstInsertPresetRename,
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
                owner,
                UiStrings.ErrorVstInsertPresetNameEmpty,
                UiStrings.TitleVstInsertPresetRename,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (string.Equals(selected.Name, name, StringComparison.Ordinal))
        {
            return;
        }

        var presets = VstInsertChainPreset.NormalizeList(AppStorage.Settings.VstInsertChainPresets)
            .Select(p => p.Clone())
            .ToList();
        var target = presets.FirstOrDefault(p =>
            string.Equals(p.Id, selected.Id, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return;
        }

        var conflict = VstInsertChainPreset.FindByName(presets, name);
        if (conflict is not null
            && !string.Equals(conflict.Id, target.Id, StringComparison.OrdinalIgnoreCase))
        {
            var replace = OwnerCenteredMessageBox.Show(
                owner,
                UiStrings.WarnVstInsertPresetReplaceName(conflict.Name),
                UiStrings.TitleVstInsertPresetReplace,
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
        AppStorage.Settings.VstInsertChainPresets = [.. presets];
        AppStorage.Save();
        ReloadPresetCombo(target.Id);
    }

    /// <summary>
    /// ショートカット用。空きならインサートメニュー、使用中ならエディタを開く（バイパスはしない）。
    /// </summary>
    public bool ActivateSlot(int index)
    {
        if (_session is null || (uint)index >= VstInsertChain.MaxSlots)
        {
            return false;
        }

        var slot = _session.VstInserts.Slots[index];
        if (slot.IsEmpty)
        {
            ShowEmptyInsertMenu(index, _slots[index]);
        }
        else
        {
            _openEditor?.Invoke(index);
        }

        return true;
    }

    /// <summary>
    /// ショートカット用。バイパス中なら解除する。解除した場合 true。
    /// </summary>
    public bool ClearBypassIfSet(int index)
    {
        if (_session is null || (uint)index >= VstInsertChain.MaxSlots)
        {
            return false;
        }

        var slot = _session.VstInserts.Slots[index];
        if (slot.IsEmpty || !slot.Bypassed)
        {
            return false;
        }

        slot.Bypassed = false;
        SyncPersistedBypass(index, false);
        Refresh();
        _onChanged?.Invoke();
        return true;
    }

    private bool SlotIsEmpty(int index)
    {
        var slot = _session?.VstInserts.Slots[index];
        return slot is null || slot.IsEmpty;
    }

    private void Slot_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragMoved = false;
        _dragFrom = -1;
        _dragHover = -1;
        _dragSource = null;
        HideDragGhost();
        if (sender is not RoundedButton { Tag: int index } button
            || _session is null
            || e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        // Ctrl+クリック／Ctrl+Shift+クリックはバイパス操作。ドラッグは開始しない。
        if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            return;
        }

        if (_session.VstInserts.Slots[index].IsEmpty)
        {
            return;
        }

        _dragFrom = index;
        _dragSource = button;
        _dragStart = e.GetPosition(_content);
        _dragGrabOffset = e.GetPosition(button);
        // ラック全体で Capture。小さなボタン外へ出ても Move/Up を取りこぼさない。
        CaptureMouse();
        e.Handled = true;
    }

    private void Rack_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragFrom < 0 || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var pos = e.GetPosition(_content);
        if (!_dragMoved)
        {
            if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            _dragMoved = true;
            Cursor = Cursors.SizeAll;
            ShowDragGhost(_dragFrom);
            // 掴んだ元スロットを空けて「持ち上げた」状態にする。
            RefreshDragSurface(pos);
            return;
        }

        RefreshDragSurface(pos);
    }

    private void RefreshDragSurface(Point pos)
    {
        var hover = HitTestSlotIndex(pos);
        if (hover == _dragFrom)
        {
            hover = -1;
        }

        _dragHover = hover;
        for (var i = 0; i < _slots.Length; i++)
        {
            PaintSlot(i, dropTarget: i == hover);
        }

        MoveDragGhost(pos);
    }

    private void ShowDragGhost(int from)
    {
        var slot = _session?.VstInserts.Slots[from];
        var source = _slots[from];
        if (slot is null || slot.IsEmpty || _dragGhost.Child is not TextBlock label)
        {
            HideDragGhost();
            return;
        }

        var name = SlotLabel(slot) ?? "?";
        var persisted = SlotIsPersisted(from);
        label.Text = name;
        label.Foreground = WpfControlHelpers.FrozenBrush(Theme.Get(
            persisted ? "VstInsertSlotPersistForeBrush" : "VstInsertSlotFilledForeBrush"));
        // RoundedButton の OnRender と同じく中央寄せ（左寄せだと持ち上げ時だけズレて見える）。
        label.HorizontalAlignment = HorizontalAlignment.Stretch;
        label.TextAlignment = TextAlignment.Center;
        label.FontWeight = FontWeights.Bold;
        _dragGhost.Background = WpfControlHelpers.FrozenBrush(Theme.Get(
            persisted ? "VstInsertSlotPersistFillBrush" : "VstInsertSlotFilledFillBrush"));
        _dragGhost.BorderBrush = WpfControlHelpers.FrozenBrush(Theme.Get(
            persisted ? "VstInsertSlotPersistBackBrush" : "VstInsertSlotFilledBackBrush"));
        _dragGhost.BorderThickness = new Thickness(1);
        // 元スロットと同じ大きさのカードを持ち上げる。
        _dragGhost.Width = Math.Max(1, source.ActualWidth);
        _dragGhost.Height = Math.Max(1, source.ActualHeight);
        _dragGhost.Visibility = Visibility.Visible;
    }

    private void MoveDragGhost(Point pos)
    {
        if (_dragGhost.Visibility != Visibility.Visible)
        {
            return;
        }

        // 掴んだ点を指の下に保ったまま追従（カードを持っている感じ）。
        _dragGhostOffset.X = pos.X - _dragGrabOffset.X;
        _dragGhostOffset.Y = pos.Y - _dragGrabOffset.Y;
    }

    private void HideDragGhost()
    {
        _dragGhost.Visibility = Visibility.Collapsed;
        _dragGhost.Width = double.NaN;
        _dragGhost.Height = double.NaN;
        _dragGhostOffset.X = 0;
        _dragGhostOffset.Y = 0;
    }

    private void Rack_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragFrom < 0)
        {
            return;
        }

        e.Handled = true;
        var from = _dragFrom;
        var moved = _dragMoved;
        var to = moved ? HitTestSlotIndex(e.GetPosition(_content)) : -1;
        EndDragArm();

        if (moved)
        {
            if ((uint)to < VstInsertChain.MaxSlots && to != from && _session is not null && !SlotIsEmpty(from))
            {
                CommitSlotMove(from, to);
            }
            else
            {
                Refresh();
            }

            return;
        }

        Slot_Click(from);
    }

    private void Rack_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_dragFrom < 0)
        {
            return;
        }

        EndDragArm();
        Refresh();
    }

    private void CommitSlotMove(int from, int to)
    {
        if (_moveSlot is not null)
        {
            _moveSlot(from, to);
            return;
        }

        if (_session is null)
        {
            return;
        }

        _session.VstInserts.MoveSlot(from, to);
        DocumentSessionStore.MoveDefaultInsertSlot(AppStorage.Settings, from, to);
        AppStorage.Save();
        Refresh();
        _onChanged?.Invoke();
    }

    private int HitTestSlotIndex(Point pos)
    {
        for (var i = 0; i < _slots.Length; i++)
        {
            var slot = _slots[i];
            var topLeft = slot.TranslatePoint(new Point(0, 0), _content);
            var bounds = new Rect(topLeft, slot.RenderSize);
            // Margin 内側の見た目に合わせ、少し広げて掴みやすくする。
            bounds.Inflate(2, 2);
            if (bounds.Contains(pos))
            {
                return i;
            }
        }

        return -1;
    }

    private void EndDragArm()
    {
        _dragFrom = -1;
        _dragHover = -1;
        _dragSource = null;
        _dragMoved = false;
        Cursor = Cursors.Arrow;
        HideDragGhost();
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
    }

    /// <summary>Button.Click 用。ドラッグ武装中（Handled 済み）の使用中スロットでは来ない。</summary>
    private void Slot_ClickFromButton(int index)
    {
        if (_dragMoved || _dragFrom >= 0)
        {
            return;
        }

        Slot_Click(index);
    }

    private void Slot_Click(int index)
    {
        if (_session is null)
        {
            return;
        }

        var mods = Keyboard.Modifiers;
        if ((mods & (ModifierKeys.Control | ModifierKeys.Shift))
            == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ToggleAllBypass();
            return;
        }

        if ((mods & ModifierKeys.Control) == ModifierKeys.Control)
        {
            ToggleBypass(index);
            return;
        }

        var slot = _session.VstInserts.Slots[index];
        if (slot.IsEmpty)
        {
            // 空きは左／右クリックともインサート／設定ペーストメニュー。
            ShowEmptyInsertMenu(index, _slots[index]);
        }
        else
        {
            _openEditor?.Invoke(index);
        }
    }

    private void Slot_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not RoundedButton { Tag: int index } || _session is null)
        {
            return;
        }

        e.Handled = true;
        if (_session.VstInserts.Slots[index].IsEmpty)
        {
            ShowEmptyInsertMenu(index, sender as UIElement);
            return;
        }

        ShowFilledMenu(index, sender as UIElement);
    }

    private void ToggleBypass(int index)
    {
        if (_session is null)
        {
            return;
        }

        var slot = _session.VstInserts.Slots[index];
        if (slot.IsEmpty)
        {
            return;
        }

        slot.Bypassed = !slot.Bypassed;
        SyncPersistedBypass(index, slot.Bypassed);
        Refresh();
        _onChanged?.Invoke();
    }

    /// <summary>
    /// 使用中スロットを一括切替。1 つでもオンなら全バイパス、全部バイパスなら全オン。
    /// </summary>
    private void ToggleAllBypass()
    {
        if (_session is null)
        {
            return;
        }

        var slots = _session.VstInserts.Slots;
        var anyFilled = false;
        var anyOn = false;
        for (var i = 0; i < VstInsertChain.MaxSlots; i++)
        {
            var slot = slots[i];
            if (slot.IsEmpty)
            {
                continue;
            }

            anyFilled = true;
            if (!slot.Bypassed)
            {
                anyOn = true;
                break;
            }
        }

        if (!anyFilled)
        {
            return;
        }

        var bypass = anyOn;
        for (var i = 0; i < VstInsertChain.MaxSlots; i++)
        {
            var slot = slots[i];
            if (slot.IsEmpty || slot.Bypassed == bypass)
            {
                continue;
            }

            slot.Bypassed = bypass;
            SyncPersistedBypass(i, bypass);
        }

        Refresh();
        _onChanged?.Invoke();
    }

    private void ShowFilledMenu(int index, UIElement? placement)
    {
        if (_session is null)
        {
            return;
        }

        var menu = new ContextMenu { MaxHeight = VstInsertPluginMenu.ResolveMaxHeight() };
        var bypass = new MenuItem
        {
            Header = UiStrings.LabelVstInsertBypass,
            IsCheckable = true,
            IsChecked = _session.VstInserts.Slots[index].Bypassed,
        };
        bypass.Click += (_, _) =>
        {
            var slot = _session.VstInserts.Slots[index];
            slot.Bypassed = bypass.IsChecked;
            SyncPersistedBypass(index, slot.Bypassed);
            Refresh();
            _onChanged?.Invoke();
        };
        menu.Items.Add(bypass);

        var open = new MenuItem { Header = UiStrings.LabelVstInsertOpenEditor };
        open.Click += (_, _) => _openEditor?.Invoke(index);
        menu.Items.Add(open);

        menu.Items.Add(new Separator());
        AddSettingsClipboardMenuItems(menu, index);

        menu.Items.Add(new Separator());
        AddInsertMenuItems(menu, index);

        menu.Items.Add(new Separator());
        AddPersistMenuItems(menu, index, allowPersist: true);

        var remove = new MenuItem { Header = UiStrings.LabelVstInsertRemove };
        remove.Click += (_, _) => ClearSlot(index, allTabs: false);
        menu.Items.Add(remove);

        // 永続化は既に全タブ共通なので「全てのタブから削除」は不要（グレー）。
        var removeAllTabs = new MenuItem
        {
            Header = UiStrings.LabelVstInsertRemoveAllTabs,
            IsEnabled = !SlotIsPersisted(index) && (_canInsertAllTabs?.Invoke() ?? false),
        };
        removeAllTabs.Click += (_, _) =>
        {
            if (SlotIsPersisted(index) || _canInsertAllTabs?.Invoke() != true)
            {
                return;
            }

            ClearSlot(index, allTabs: true);
        };
        menu.Items.Add(removeAllTabs);

        menu.Items.Add(new Separator());
        // 1 タブしか無いときは「すべて削除」も他の全タブ系と同じくグレー。
        var removeAll = new MenuItem
        {
            Header = UiStrings.LabelVstInsertRemoveAll,
            IsEnabled = _canInsertAllTabs?.Invoke() ?? false,
        };
        removeAll.Click += (_, _) =>
        {
            if (_canInsertAllTabs?.Invoke() != true)
            {
                return;
            }

            ClearAllSlots();
        };
        menu.Items.Add(removeAll);

        OpenContextMenu(menu, placement);
    }

    private void ShowEmptyInsertMenu(int index, UIElement? placement)
    {
        var menu = new ContextMenu { MaxHeight = VstInsertPluginMenu.ResolveMaxHeight() };
        AddInsertMenuItems(menu, index);

        menu.Items.Add(new Separator());
        AddSettingsClipboardMenuItems(menu, index, includeCopy: false);

        // 空きでも永続中なら「永続化を解除」を出す（グレーの永続化は出さない）。
        if (SlotIsPersisted(index))
        {
            menu.Items.Add(new Separator());
            AddPersistMenuItems(menu, index, allowPersist: false);
        }

        OpenContextMenu(menu, placement);
    }

    private void AddSettingsClipboardMenuItems(ContextMenu menu, int index, bool includeCopy = true)
    {
        if (includeCopy)
        {
            var copy = new MenuItem { Header = UiStrings.LabelVstInsertCopySettings };
            copy.Click += (_, _) => CopySlotSettings(index);
            menu.Items.Add(copy);
        }

        var canPaste = CanPasteSlotSettings(index);
        var paste = new MenuItem
        {
            Header = UiStrings.LabelVstInsertPasteSettings,
            IsEnabled = canPaste,
        };
        paste.Click += (_, _) => PasteSlotSettings(index, allTabs: false);
        menu.Items.Add(paste);

        // 永続化は既に全タブ共通なので、そのときはグレー（削除の全タブ項目と同じ）。
        var pasteAll = new MenuItem
        {
            Header = UiStrings.LabelVstInsertPasteSettingsAllTabs,
            IsEnabled = canPaste
                && !SlotIsPersisted(index)
                && (_canInsertAllTabs?.Invoke() ?? false),
        };
        pasteAll.Click += (_, _) =>
        {
            if (!CanPasteSlotSettings(index)
                || SlotIsPersisted(index)
                || _canInsertAllTabs?.Invoke() != true)
            {
                return;
            }

            PasteSlotSettings(index, allTabs: true);
        };
        menu.Items.Add(pasteAll);
    }

    /// <summary>このスロットの設定だけをクリップボードへ入れる（他スロットは含めない）。</summary>
    private void CopySlotSettings(int index)
    {
        if (_session is null || (uint)index >= VstInsertChain.MaxSlots)
        {
            return;
        }

        var slot = _session.VstInserts.Slots[index];
        if (slot.IsEmpty)
        {
            return;
        }

        // ライブで刺さっているパラメータをスロットへ戻してからコピーする。
        _captureStates?.Invoke();
        _settingsClipboard = DocumentSessionStore.CaptureSlot(slot);
    }

    private bool CanPasteSlotSettings(int index)
    {
        // 使用中でも可（実行時に置き換え確認）。クリップボードがあれば有効。
        return _session is not null
            && (uint)index < VstInsertChain.MaxSlots
            && _settingsClipboard is not null
            && !string.IsNullOrWhiteSpace(_settingsClipboard.PluginPath);
    }

    /// <summary>
    /// 設定をこのスロットへだけ貼る。
    /// <paramref name="allTabs"/> なら全タブの同じ番号へ。チェーン全体はコピーしない。
    /// 使用中スロットへ貼るときは確認ダイアログを出す。
    /// </summary>
    private void PasteSlotSettings(int index, bool allTabs)
    {
        if (_session is null || (uint)index >= VstInsertChain.MaxSlots || _settingsClipboard is null)
        {
            return;
        }

        if (_confirmPasteReplace?.Invoke(index, allTabs) == MessageBoxResult.Cancel)
        {
            return;
        }

        // 全タブ・非永続: 当該スロット番号だけ。チェーン全体はコピーしない。
        if (allTabs && !SlotIsPersisted(index) && _pasteSettingsToAllTabs is not null)
        {
            var wasEmpty = _session.VstInserts.Slots[index].IsEmpty;
            var samePlugin = DocumentSessionStore.SlotMatchesPlugin(
                _session.VstInserts.Slots[index],
                _settingsClipboard);
            if (wasEmpty || !samePlugin)
            {
                // 空き／別プラグイン: 他タブへデータ、アクティブは Assign でロード／差し替え。
                _pasteSettingsToAllTabs(index, _settingsClipboard, false);
                PasteInsertFromClipboard(index);
            }
            else
            {
                _pasteSettingsToAllTabs(index, _settingsClipboard, true);
            }

            return;
        }

        var slot = _session.VstInserts.Slots[index];
        if (slot.IsEmpty
            || !DocumentSessionStore.SlotMatchesPlugin(slot, _settingsClipboard))
        {
            // 空きまたは別プラグインは通常の Assign（差し替え）経路。
            PasteInsertFromClipboard(index);
            return;
        }

        if (!DocumentSessionStore.TryPasteSlotSettings(slot, _settingsClipboard))
        {
            return;
        }

        // 永続化中なら記憶も更新し、全タブの同じスロットへ載せる。
        if (SlotIsPersisted(index)
            && DocumentSessionStore.TrySyncDefaultInsertFromSlot(AppStorage.Settings, index, slot))
        {
            AppStorage.Save();
            _syncPersistedToAllTabs?.Invoke();
        }

        Refresh();
        _onChanged?.Invoke();
    }

    /// <summary>空きスロットへ、コピー済みプラグインを設定付きでインサートする（このタブ・このスロットだけ）。</summary>
    private void PasteInsertFromClipboard(int index)
    {
        if (_settingsClipboard is null || string.IsNullOrWhiteSpace(_settingsClipboard.PluginPath))
        {
            return;
        }

        if (!DocumentSessionStore.TryDecodeStateBlob(_settingsClipboard, out var state))
        {
            return;
        }

        var path = _settingsClipboard.PluginPath!;
        var name = string.IsNullOrWhiteSpace(_settingsClipboard.DisplayName)
            ? System.IO.Path.GetFileNameWithoutExtension(path)
            : _settingsClipboard.DisplayName!;
        var entry = new VstPickerEntry(
            name,
            path,
            string.Empty,
            string.Empty,
            _settingsClipboard.ClassId);

        // 単タブのロード経路。全タブ展開は呼び出し側でスロット単位に行う。
        AssignPlugin(index, entry, allTabs: false, state, _settingsClipboard.Bypassed);
    }

    private void AddInsertMenuItems(ContextMenu menu, int index)
    {
        var insert = new MenuItem { Header = UiStrings.LabelVstInsert };
        insert.Click += (_, _) => ShowPluginPicker(index, allTabs: false);
        menu.Items.Add(insert);

        var insertAll = new MenuItem
        {
            Header = UiStrings.LabelVstInsertAllTabs,
            IsEnabled = _canInsertAllTabs?.Invoke() ?? false,
        };
        insertAll.Click += (_, _) =>
        {
            if (_canInsertAllTabs?.Invoke() != true)
            {
                return;
            }

            ShowPluginPicker(index, allTabs: true);
        };
        menu.Items.Add(insertAll);
    }

    private void AddPersistMenuItems(ContextMenu menu, int index, bool allowPersist)
    {
        var alreadyPersisted = SlotIsPersisted(index);
        var matchesCurrent = alreadyPersisted
            && _session is not null
            && DocumentSessionStore.SlotMatchesPersisted(
                AppStorage.Settings.DefaultVstInserts,
                index,
                _session.VstInserts.Slots[index]);
        if (allowPersist)
        {
            var persist = new MenuItem
            {
                Header = UiStrings.LabelVstInsertPersist,
                ToolTip = UiStrings.TooltipVstInsertPersist,
                // 同じ内容が既に記憶済みのときだけグレー。差し替え後は再度永続化できる。
                IsEnabled = !matchesCurrent,
                // 黄色い閉じた鍵。
                Icon = CreateMenuIcon(TransportIcon.Lock, Theme.Get("KeepTargetLockForeBrush")),
            };
            persist.Click += (_, _) => PersistSlot(index);
            menu.Items.Add(persist);
        }

        var clear = new MenuItem
        {
            Header = UiStrings.LabelVstInsertPersistClear,
            ToolTip = UiStrings.TooltipVstInsertPersistClear,
            IsEnabled = alreadyPersisted,
            // 黄色い開いた鍵。
            Icon = CreateMenuIcon(TransportIcon.Unlock, Theme.Get("KeepTargetLockForeBrush")),
        };
        clear.Click += (_, _) =>
        {
            if (!SlotIsPersisted(index))
            {
                return;
            }

            ClearPersistedSlot(index);
        };
        menu.Items.Add(clear);
    }

    private void PersistSlot(int index)
    {
        if (_session is null || (uint)index >= VstInsertChain.MaxSlots)
        {
            return;
        }

        var slot = _session.VstInserts.Slots[index];
        if (slot.IsEmpty)
        {
            return;
        }

        // ライブで刺さっている state をスロットへ戻してから、他タブを消すか確認する。
        _captureStates?.Invoke();
        if (_confirmPersistReplace?.Invoke(index) == MessageBoxResult.Cancel)
        {
            return;
        }

        DocumentSessionStore.SetDefaultInsertSlot(
            AppStorage.Settings,
            index,
            DocumentSessionStore.CaptureSlot(slot));
        AppStorage.Save();
        // 永続化は全タブ共通。他タブの同じスロットにも載せる。
        _syncPersistedToAllTabs?.Invoke();
        Refresh();
    }

    private void ClearPersistedSlot(int index)
    {
        // 記憶だけ外す。スロット上のプラグインは残す（着色は空き／通常へ戻る）。
        DocumentSessionStore.ClearDefaultInsertSlot(AppStorage.Settings, index);
        AppStorage.Save();
        Refresh();
    }

    /// <summary>永続化中なら、今刺さっている内容で記憶を更新する。</summary>
    private void SyncPersistedFromCurrent(int index)
    {
        if (_session is null || (uint)index >= VstInsertChain.MaxSlots)
        {
            return;
        }

        var slot = _session.VstInserts.Slots[index];
        if (slot.IsEmpty)
        {
            return;
        }

        _captureStates?.Invoke();
        if (DocumentSessionStore.TrySyncDefaultInsertFromSlot(AppStorage.Settings, index, slot))
        {
            AppStorage.Save();
            Refresh();
        }
    }

    /// <summary>永続化済みスロットなら、バイパス変更を記憶と全タブへ反映する。</summary>
    private void SyncPersistedBypass(int index, bool bypassed)
    {
        if (_session is null)
        {
            if (DocumentSessionStore.TrySyncDefaultInsertBypass(AppStorage.Settings, index, bypassed))
            {
                AppStorage.Save();
                _syncPersistedToAllTabs?.Invoke();
            }

            return;
        }

        _session.VstInserts.Slots[index].Bypassed = bypassed;
        if (!SlotIsPersisted(index))
        {
            return;
        }

        // バイパスだけでなく、刺さっている実体全体を記憶し直し、全タブへ載せる。
        SyncPersistedFromCurrent(index);
        _syncPersistedToAllTabs?.Invoke();
    }

    private static void OpenContextMenu(ContextMenu menu, UIElement? placement)
    {
        // スロットは 10/Bold。DarkContextMenuStyle でも抑えるが、ここでも明示する。
        menu.FontSize = 12;
        menu.FontWeight = FontWeights.Normal;
        if (placement is not null)
        {
            menu.PlacementTarget = placement;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        }

        menu.IsOpen = true;
    }

    private static TransportIconGlyph CreateMenuIcon(TransportIcon icon, Color? fore = null) =>
        new()
        {
            Icon = icon,
            Width = 18,
            Height = 18,
            ForeOverride = fore,
        };

    private void ShowPluginPicker(int index, bool allTabs)
    {
        if (_session is null)
        {
            return;
        }

        var recognized = Vst3PluginList.Load().Plugins.Where(p => p.IsRecognized);
        var hostChannels = Math.Max(1, _session.Document.Channels);
        var plugins = CollectPickerEntries(recognized, hostChannels);
        var owner = Window.GetWindow(this) ?? Application.Current?.MainWindow;
        var picked = VstInsertPluginPickerWindow.Show(owner, plugins);
        if (picked is { } entry)
        {
            AssignPlugin(index, entry, allTabs);
        }
    }

    /// <summary>
    /// 認識済みをチャンネル適合で絞ったフラット一覧。選択ウィンドウの入力。
    /// WaveShell はスキャン時に ClassId 付きで展開済みであること（ここでは展開しない）。
    /// hostChannels に対し、Mono/Stereo 併記はトラック幅に合う方だけ残す（DAW 流儀）。
    /// </summary>
    internal static List<VstPickerEntry> CollectPickerEntries(
        IEnumerable<Vst3PluginEntry> recognized,
        int hostChannels = 2)
    {
        var collected = new List<VstPickerEntry>();
        foreach (var plugin in recognized)
        {
            if (Vst3FactoryProbe.IsWaveShellPath(plugin.Path)
                && string.IsNullOrWhiteSpace(plugin.ClassId))
            {
                continue;
            }

            var entry = VstPickerEntry.From(plugin);
            if (collected.Any(e =>
                    string.Equals(e.Name, entry.Name, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(e.ClassId, entry.ClassId, StringComparison.Ordinal)
                    && string.Equals(NormalizeVendorKey(e.Vendor), NormalizeVendorKey(entry.Vendor), StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            // Waves Shell 展開後の Vendor 表記を揃える。
            if (NormalizeVendorKey(entry.Vendor).Contains("WaveShell", StringComparison.OrdinalIgnoreCase))
            {
                entry = entry with { Vendor = "Waves" };
            }

            collected.Add(entry);
        }

        return VstPluginChannelFit.FilterSiblings(collected, e => e.Name, hostChannels);
    }

    private static string NormalizeVendorKey(string? vendor) =>
        string.IsNullOrWhiteSpace(vendor)
            ? UiStrings.LabelVstInsertVendorUnknown
            : vendor.Trim();

    private void AssignPlugin(
        int index,
        VstPickerEntry entry,
        bool allTabs,
        byte[]? initialState = null,
        bool bypassed = false)
    {
        if (_session is null)
        {
            return;
        }

        // 差し替えは MainWindow 側でアンロード→ロードの二段階にする
        if (_assignPlugin is not null)
        {
            _assignPlugin(index, entry, allTabs, initialState, bypassed);
            return;
        }

        var slot = _session.VstInserts.Slots[index];
        slot.PluginPath = entry.Path;
        slot.DisplayName = entry.Name;
        slot.ClassId = entry.ClassId;
        slot.StateBlob = initialState is null ? null : (byte[])initialState.Clone();
        slot.Bypassed = bypassed;
        slot.Faulted = false;
        Refresh();
        _openEditor?.Invoke(index);
    }

    /// <param name="allTabs">
    /// true のとき、同じスロット番号かつ表示名が一致するプラグインだけ全タブから外す。
    /// 永続中は「全てのタブにインサート」扱いなので、false でも全タブから外す。
    /// </param>
    private void ClearSlot(int index, bool allTabs)
    {
        if (_session is null || (uint)index >= VstInsertChain.MaxSlots)
        {
            return;
        }

        var slot = _session.VstInserts.Slots[index];
        if (slot.IsEmpty)
        {
            return;
        }

        var displayName = slot.DisplayName;
        var pluginPath = slot.PluginPath;
        var classId = slot.ClassId;
        var persisted = SlotIsPersisted(index);

        // 永続中なら記憶も外す（着色を戻し、再適用で蘇らないようにする）。
        if (persisted)
        {
            DocumentSessionStore.ClearDefaultInsertSlot(AppStorage.Settings, index);
            AppStorage.Save();
        }

        // 永続化は全タブ共通。メニューの「全てのタブから削除」をグレーにする前提と揃える。
        if (ShouldClearSlotAcrossTabs(allTabs, persisted) && _clearMatchingSlotOnAllTabs is not null)
        {
            _clearMatchingSlotOnAllTabs(index, displayName, pluginPath, classId);
        }
        else
        {
            _session.VstInserts.ClearSlot(index);
        }

        Refresh();
        _onChanged?.Invoke();
    }

    private void ClearAllSlots()
    {
        if (_session is null || _session.VstInserts.IsEmpty)
        {
            return;
        }

        var settings = AppStorage.Settings;
        var clearedPersist = false;
        for (var i = 0; i < VstInsertChain.MaxSlots; i++)
        {
            var slot = _session.VstInserts.Slots[i];
            if (slot.IsEmpty)
            {
                continue;
            }

            // 「すべて削除」の非永続は今のタブのみ。永続は全タブ挿入扱いなので他タブも空ける。
            var persisted = SlotIsPersisted(i);
            if (persisted)
            {
                DocumentSessionStore.ClearDefaultInsertSlot(settings, i);
                clearedPersist = true;
            }

            if (ShouldClearSlotAcrossTabs(allTabsRequested: false, persisted)
                && _clearMatchingSlotOnAllTabs is not null)
            {
                _clearMatchingSlotOnAllTabs(i, slot.DisplayName, slot.PluginPath, slot.ClassId);
            }
            else
            {
                _session.VstInserts.ClearSlot(i);
            }
        }

        if (clearedPersist)
        {
            AppStorage.Save();
        }

        Refresh();
        _onChanged?.Invoke();
    }

    /// <summary>
    /// 永続中は「全てのタブにインサート」扱い。削除要求が単タブでも全タブから外す。
    /// </summary>
    internal static bool ShouldClearSlotAcrossTabs(bool allTabsRequested, bool persisted) =>
        allTabsRequested || persisted;

    /// <summary>表示名が取れるときは名前一致。無いときだけパス／ClassId。</summary>
    internal static bool SlotMatchesPluginForClear(
        VstInsertSlot slot,
        string? displayName,
        string? pluginPath,
        string? classId)
    {
        if (slot.IsEmpty)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(displayName))
        {
            return string.Equals(slot.DisplayName, displayName, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(slot.PluginPath, pluginPath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(slot.ClassId ?? string.Empty, classId ?? string.Empty, StringComparison.Ordinal);
    }

    private static string SlotNumberLabel(int index) => (index + 1).ToString();

    /// <summary>表示名。幅に応じた省略は <see cref="RoundedButton"/> の TextTrimming に任せる。</summary>
    private static string? SlotLabel(VstInsertSlot slot)
    {
        if (!string.IsNullOrWhiteSpace(slot.DisplayName))
        {
            return slot.DisplayName;
        }

        return System.IO.Path.GetFileNameWithoutExtension(slot.PluginPath);
    }
}

/// <summary>メニュー行。WaveShell 展開後は ClassId 必須。</summary>
internal readonly record struct VstPickerEntry(
    string Name,
    string Path,
    string Vendor,
    string Category,
    string? ClassId)
{
    public static VstPickerEntry From(Vst3PluginEntry entry) =>
        new(entry.Name, entry.Path, entry.Vendor, entry.Category, entry.ClassId);
}
