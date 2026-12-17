using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

/// <summary>
/// 環境の全初期化の確認。警告を示し、OK で確定する。
/// </summary>
internal sealed class ConfirmEnvironmentResetWindow : Window
{
    public bool Confirmed { get; private set; }

    public static bool Show(Window owner)
    {
        WindowPaintReveal.EnsureRevealedForDialog(owner);
        var dialog = new ConfirmEnvironmentResetWindow { Owner = owner };
        AcrylicDialogChrome.ShowDialog(dialog);
        return dialog.Confirmed;
    }

    private ConfirmEnvironmentResetWindow()
    {
        Title = UiStrings.TitleEnvironmentReset;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Foreground = (Brush)FindResource("PrimaryForeBrush");
        AcrylicDialogChrome.Prepare(this);

        var title = new TextBlock
        {
            Text = UiStrings.TitleEnvironmentReset,
            FontWeight = FontWeights.Bold,
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 10),
        };
        var message = new TextBlock
        {
            Text = UiStrings.MessageEnvironmentReset,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 440,
            Margin = new Thickness(0, 0, 0, 14),
        };

        var ok = new RoundedButton
        {
            Content = UiStrings.ButtonOkMnemonic,
            Height = DesignMetrics.AudioInputHeight,
            MinWidth = 88,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(0, 0, 8, 0),
            IsDefault = true,
        };
        ActionButtonLooks.ApplyAccent(ok);
        AppDialogKeys.PrepareActionButton(ok);
        ok.Click += (_, _) =>
        {
            Confirmed = true;
            DialogResult = true;
            Close();
        };

        var cancel = new RoundedButton
        {
            Content = UiStrings.ButtonCancelMnemonic,
            Height = DesignMetrics.AudioInputHeight,
            MinWidth = 88,
            Padding = new Thickness(12, 0, 12, 0),
            IsCancel = true,
        };
        ActionButtonLooks.ApplyClear(cancel);
        AppDialogKeys.PrepareActionButton(cancel, isCancel: true);
        cancel.Click += (_, _) =>
        {
            Confirmed = false;
            DialogResult = false;
            Close();
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var root = new StackPanel();
        root.Children.Add(title);
        root.Children.Add(message);
        root.Children.Add(buttons);

        AcrylicDialogChrome.SetBody(this, root, DesignMetrics.AudioPad);
        AppDialogKeys.Attach(
            this,
            () =>
            {
                Confirmed = false;
                Close();
            },
            closeOnEscape: true);
        OwnerCenteredMessageBox.PlayFor(MessageBoxImage.Warning);
    }
}
