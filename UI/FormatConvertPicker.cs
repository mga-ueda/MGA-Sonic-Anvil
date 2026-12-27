using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

internal enum FormatConvertKind
{
    SampleRate,
    BitDepth,
    Channels,
}

/// <summary>B 用。ビット深度プリセットの ContextMenu（S／C は各ダイアログ）。</summary>
internal static class FormatConvertPicker
{
    private static readonly PropertyInfo? CurrentSelectionProperty =
        typeof(MenuBase).GetProperty("CurrentSelection", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly DependencyPropertyKey? IsHighlightedKey =
        typeof(MenuItem)
            .GetField("IsHighlightedPropertyKey", BindingFlags.NonPublic | BindingFlags.Static)
            ?.GetValue(null) as DependencyPropertyKey;

    private static readonly DependencyPropertyDescriptor? IsHighlightedDescriptor =
        DependencyPropertyDescriptor.FromProperty(MenuItem.IsHighlightedProperty, typeof(MenuItem));

    private static bool _updatingSelectionChrome;

    private sealed class MenuState
    {
        public Action<int>? OnHighlight { get; init; }
    }

    /// <summary>ビット深度一覧（高いビット深度から順）。</summary>
    internal static int[] BuildPresetBitDepths()
    {
        var depths = new int[FormatConvert.BitDepths.Length];
        for (var i = 0; i < depths.Length; i++)
        {
            depths[i] = FormatConvert.BitDepths[depths.Length - 1 - i];
        }

        return depths;
    }

    public static ContextMenu Show(
        FrameworkElement placementTarget,
        int currentValue,
        Action<int> onCommit,
        Action<int>? onPreview,
        Action<int>? onHighlight = null)
    {
        // S／C はダイアログへ移したので、ここはビット深度専用。
        var allowPreview = onPreview is not null;
        var menu = new ContextMenu
        {
            MinWidth = 0,
            PlacementTarget = placementTarget,
            Placement = PlacementMode.Custom,
            CustomPopupPlacementCallback = (popupSize, targetSize, _) =>
                PopupCursorAvoidance.Callback(
                    popupSize,
                    targetSize,
                    Mouse.GetPosition(placementTarget)),
            Tag = new MenuState
            {
                OnHighlight = onHighlight,
            },
        };

        var presets = BuildPresetBitDepths();
        var matched = Array.IndexOf(presets, currentValue);
        for (var i = 0; i < presets.Length; i++)
        {
            var value = presets[i];
            var item = new MenuItem
            {
                Header = PickerChrome.Numbered(i + 1, $"{value} bit"),
                Tag = value,
                // DarkMenuItemStyle の CheckedAccent（左端ピル）。塗りつぶし Icon は使わない。
                IsChecked = value == currentValue,
            };
            item.Click += (_, _) => onCommit(value);
            menu.Items.Add(item);
        }

        WireHighlightTracking(menu);
        menu.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (Keyboard.Modifiers != ModifierKeys.None)
            {
                return;
            }

            if (key == Key.Space && allowPreview)
            {
                e.Handled = true;
                if (TryHighlightedValue(menu, out var value))
                {
                    onPreview?.Invoke(value);
                }

                return;
            }

            if (TryDigitIndex(key, out var index) && HighlightByIndex(menu, index))
            {
                e.Handled = true;
            }
        };

        menu.Opened += (_, _) =>
        {
            menu.Dispatcher.BeginInvoke(
                () => HighlightByIndex(menu, matched >= 0 ? matched : 0),
                DispatcherPriority.Input);
        };

        PickerChrome.FitListMenu(menu);
        menu.IsOpen = true;
        return menu;
    }

    public static bool HighlightByIndex(ContextMenu menu, int index)
    {
        if ((uint)index >= (uint)menu.Items.Count)
        {
            return false;
        }

        if (menu.Items[index] is not MenuItem target)
        {
            return false;
        }

        HighlightItem(menu, target);
        return true;
    }

    public static bool TryHighlightedValue(ContextMenu menu, out int value)
    {
        value = 0;
        var item = HighlightedItem(menu);
        if (item?.Tag is int preset)
        {
            value = preset;
            return true;
        }

        return false;
    }

    private static bool TryDigitIndex(Key key, out int index)
    {
        index = key switch
        {
            Key.D1 or Key.NumPad1 => 0,
            Key.D2 or Key.NumPad2 => 1,
            Key.D3 or Key.NumPad3 => 2,
            Key.D4 or Key.NumPad4 => 3,
            Key.D5 or Key.NumPad5 => 4,
            Key.D6 or Key.NumPad6 => 5,
            Key.D7 or Key.NumPad7 => 6,
            Key.D8 or Key.NumPad8 => 7,
            Key.D9 or Key.NumPad9 => 8,
            _ => -1,
        };
        return index >= 0;
    }

    private static MenuItem? HighlightedItem(ContextMenu menu)
    {
        var current = CurrentSelectionProperty?.GetValue(menu) as MenuItem;
        if (ResolveHighlightedItem(menu.Items.OfType<MenuItem>(), current) is { } resolved)
        {
            return resolved;
        }

        return Keyboard.FocusedElement as MenuItem
            ?? (Keyboard.FocusedElement as DependencyObject)?.FindAncestor<MenuItem>();
    }

    /// <summary>
    /// ハイライト切替中は旧項目も IsHighlighted のまま残ることがある。
    /// いま選んでいる項目（preferred）を優先する。
    /// </summary>
    internal static MenuItem? ResolveHighlightedItem(
        IEnumerable<MenuItem> items,
        MenuItem? preferred)
    {
        var list = items as IList<MenuItem> ?? items.ToList();
        if (preferred is not null && preferred.IsHighlighted && Contains(list, preferred))
        {
            return preferred;
        }

        foreach (var item in list)
        {
            if (item.IsHighlighted)
            {
                return item;
            }
        }

        return preferred is not null && Contains(list, preferred) ? preferred : null;
    }

    private static bool Contains(IList<MenuItem> items, MenuItem target)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (ReferenceEquals(items[i], target))
            {
                return true;
            }
        }

        return false;
    }

    private static void WireHighlightTracking(ContextMenu menu)
    {
        if (IsHighlightedDescriptor is null)
        {
            return;
        }

        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            IsHighlightedDescriptor.AddValueChanged(item, OnItemIsHighlightedChanged);
        }

        menu.Closed += OnMenuClosed;
    }

    private static void OnMenuClosed(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu)
        {
            return;
        }

        menu.Closed -= OnMenuClosed;
        if (IsHighlightedDescriptor is null)
        {
            return;
        }

        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            IsHighlightedDescriptor.RemoveValueChanged(item, OnItemIsHighlightedChanged);
        }
    }

    private static void OnItemIsHighlightedChanged(object? sender, EventArgs e)
    {
        if (_updatingSelectionChrome || sender is not MenuItem { IsHighlighted: true } item)
        {
            return;
        }

        var menu = ItemsControl.ItemsControlFromItemContainer(item) as ContextMenu
            ?? item.Parent as ContextMenu;
        if (menu is null)
        {
            return;
        }

        CurrentSelectionProperty?.SetValue(menu, item);
        SyncMarks(menu, item);
        NotifyHighlight(menu, item);
    }

    private static void NotifyHighlight(ContextMenu menu, MenuItem? source = null)
    {
        if (menu.Tag is not MenuState { OnHighlight: { } onHighlight })
        {
            return;
        }

        if (source is not null && source.Tag is int value)
        {
            onHighlight(value);
            return;
        }

        if (TryHighlightedValue(menu, out value))
        {
            onHighlight(value);
        }
    }

    private static void HighlightItem(ContextMenu menu, MenuItem target)
    {
        _updatingSelectionChrome = true;
        try
        {
            foreach (var item in menu.Items.OfType<MenuItem>())
            {
                SetHighlighted(item, ReferenceEquals(item, target));
            }

            target.Focus();
            Keyboard.Focus(target);
            CurrentSelectionProperty?.SetValue(menu, target);
            SyncMarks(menu, target);
        }
        finally
        {
            _updatingSelectionChrome = false;
        }

        NotifyHighlight(menu);
    }

    private static void SyncMarks(ContextMenu menu, MenuItem selected)
    {
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            item.IsChecked = ReferenceEquals(item, selected);
        }
    }

    private static void SetHighlighted(MenuItem item, bool highlighted)
    {
        if (IsHighlightedKey is null)
        {
            return;
        }

        item.SetValue(IsHighlightedKey, highlighted);
    }
}

internal static class VisualTreeExtensions
{
    public static T? FindAncestor<T>(this DependencyObject? origin)
        where T : DependencyObject
    {
        while (origin is not null)
        {
            if (origin is T match)
            {
                return match;
            }

            origin = VisualTreeHelper.GetParent(origin);
        }

        return null;
    }
}
