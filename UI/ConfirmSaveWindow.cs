using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

internal enum ConfirmSaveChoice
{
    Cancel,
    Save,
    Discard,
    SaveAll,
    DiscardAll,
}

/// <summary>未保存が複数あるときの保存確認。OK／No／Cancel に加え、残りをまとめて閉じられる。</summary>
internal sealed class ConfirmSaveWindow : Window
{
    public ConfirmSaveChoice Choice { get; private set; } = ConfirmSaveChoice.Cancel;

    private readonly Dictionary<ConfirmSaveChoice, RoundedButton> _choiceButtons = new();

    public static ConfirmSaveChoice Show(Window owner, string displayName, int remainingDirty) =>
        Show(owner, displayName, remainingDirty, closing: true);

    public static ConfirmSaveChoice Show(Window owner, string displayName, int remainingDirty, bool closing)
    {
        // 起動クローク中の本体を Owner にすると、ダイアログも見えず操作不能になる。
        WindowPaintReveal.EnsureRevealedForDialog(owner);
        var dialog = new ConfirmSaveWindow(displayName, remainingDirty, closing) { Owner = owner };
        AcrylicDialogChrome.ShowDialog(dialog);
        return dialog.Choice;
    }

    /// <summary>
    /// Alt+O／N／C／S／D の割当。
    /// OK は O、No は N、Cancel は C、まとめて保存は S、まとめて破棄は D。
    /// </summary>
    internal static ConfirmSaveChoice? ChoiceForAltKey(Key key) =>
        key switch
        {
            Key.O => ConfirmSaveChoice.Save,
            Key.N => ConfirmSaveChoice.Discard,
            Key.C => ConfirmSaveChoice.Cancel,
            Key.S => ConfirmSaveChoice.SaveAll,
            Key.D => ConfirmSaveChoice.DiscardAll,
            _ => null,
        };

    private ConfirmSaveWindow(string displayName, int remainingDirty, bool closing)
    {
        Title = UiStrings.AppName;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Foreground = (Brush)FindResource("PrimaryForeBrush");
        AcrylicDialogChrome.Prepare(this);
        var message = new TextBlock
        {
            Text = remainingDirty >= 2
                ? UiStrings.ConfirmSaveFor(displayName) + Environment.NewLine + (closing
                    ? UiStrings.ConfirmSaveBatchHint(remainingDirty)
                    : UiStrings.ConfirmSaveBeforePlayerHint(remainingDirty))
                : UiStrings.ConfirmSaveFor(displayName),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 420,
            Margin = new Thickness(0, 0, 0, 16),
        };

        var yes = CreateButton(UiStrings.ButtonOkMnemonic, ConfirmSaveChoice.Save, accent: true, isDefault: true);
        var no = CreateButton(UiStrings.ButtonNoMnemonic, ConfirmSaveChoice.Discard);
        var saveAll = CreateButton(
            closing ? UiStrings.ButtonSaveAllAndClose : UiStrings.ButtonSaveAll,
            ConfirmSaveChoice.SaveAll);
        var discardAll = CreateButton(
            closing ? UiStrings.ButtonDiscardAllAndClose : UiStrings.ButtonDiscardAll,
            ConfirmSaveChoice.DiscardAll);
        var cancel = CreateButton(
            UiStrings.ButtonCancelMnemonic,
            ConfirmSaveChoice.Cancel,
            isCancel: true);

        var first = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 0, 8),
        };
        first.Children.Add(yes);
        first.Children.Add(no);
        first.Children.Add(cancel);

        var second = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        second.Children.Add(saveAll);
        second.Children.Add(discardAll);

        var root = new StackPanel();
        root.Children.Add(message);
        root.Children.Add(first);
        root.Children.Add(second);

        AcrylicDialogChrome.SetBody(this, root, DesignMetrics.AudioPad);
        AppDialogKeys.Attach(
            this,
            () =>
            {
                Choice = ConfirmSaveChoice.Cancel;
                Close();
            },
            closeOnEscape: true);
        // RoundedButton は AccessKeyManager に載らないので、N／S／D を明示で拾う（O／C は AppDialogKeys）。
        PreviewKeyDown += OnChoicePreviewKeyDown;
        OwnerCenteredMessageBox.PlayFor(MessageBoxImage.Question);
    }

    private void OnChoicePreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (key is not (Key.N or Key.S or Key.D)
            || !AppDialogKeys.IsAltLetter(key, modifiers, key))
        {
            return;
        }

        if (e.Handled)
        {
            return;
        }

        var choice = ChoiceForAltKey(key);
        if (choice is null || !TryClickChoice(choice.Value))
        {
            return;
        }

        e.Handled = true;
    }

    private bool TryClickChoice(ConfirmSaveChoice choice)
    {
        if (!_choiceButtons.TryGetValue(choice, out var button) || !button.IsEnabled)
        {
            return false;
        }

        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        return true;
    }

    private RoundedButton CreateButton(
        string text,
        ConfirmSaveChoice choice,
        bool accent = false,
        bool isDefault = false,
        bool isCancel = false)
    {
        var button = new RoundedButton
        {
            Content = text,
            MinWidth = choice is ConfirmSaveChoice.SaveAll or ConfirmSaveChoice.DiscardAll
                ? DesignMetrics.SaveBatchButtonWidth
                : DesignMetrics.ConfirmSaveButtonWidth,
            Height = DesignMetrics.AudioDialogButtonHeight,
            Margin = new Thickness(8, 0, 0, 0),
        };
        AppDialogKeys.PrepareActionButton(button, isDefault, isCancel);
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
            Choice = choice;
            DialogResult = choice != ConfirmSaveChoice.Cancel;
            Close();
        };
        _choiceButtons[choice] = button;
        return button;
    }
}
