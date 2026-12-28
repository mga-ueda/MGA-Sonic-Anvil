using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

/// <summary>フォルダ名／ファイル名を1行で聞く。</summary>
internal static class LibraryNameWindow
{
    public static string? Ask(Window? owner, string title, string initial, bool selectStem)
    {
        var dialog = new NameDialog(title, initial, selectStem);
        if (owner is not null)
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (owner is not null)
        {
            WindowPaintReveal.EnsureRevealedForDialog(owner);
        }

        AcrylicDialogChrome.ShowDialog(dialog);
        return dialog.Accepted ? dialog.Typed : null;
    }

    private sealed class NameDialog : Window
    {
        private readonly TextBox _box;

        public bool Accepted { get; private set; }

        public string Typed => _box.Text;

        public NameDialog(string title, string initial, bool selectStem)
        {
            Title = title;
            Foreground = (System.Windows.Media.Brush)FindResource("PrimaryForeBrush");
            AcrylicDialogChrome.Prepare(this);
            _box = new TextBox
            {
                Text = initial,
                MinWidth = 320,
                Height = DesignMetrics.AudioInputHeight,
                Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(0, 0, 0, 16),
            };
            _box.SetResourceReference(StyleProperty, "DarkTextBoxStyle");
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            var ok = new RoundedButton
            {
                Content = UiStrings.ButtonOkMnemonic,
                MinWidth = DesignMetrics.ConfirmSaveButtonWidth,
                Height = DesignMetrics.AudioDialogButtonHeight,
                Margin = new Thickness(8, 0, 0, 0),
            };
            var cancel = new RoundedButton
            {
                Content = UiStrings.ButtonCancelMnemonic,
                MinWidth = DesignMetrics.ConfirmSaveButtonWidth,
                Height = DesignMetrics.AudioDialogButtonHeight,
                Margin = new Thickness(8, 0, 0, 0),
            };
            AppDialogKeys.PrepareActionButton(ok, isDefault: true, isCancel: false);
            AppDialogKeys.PrepareActionButton(cancel, isDefault: false);
            ActionButtonLooks.ApplyAccent(ok);
            ActionButtonLooks.ApplyClear(cancel);
            // マウスは Down で閉じ、Up が親 OK へ貫通して Click になるのを防ぐ。
            ok.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (e.ChangedButton != MouseButton.Left || e.ClickCount != 1)
                {
                    return;
                }

                Accepted = true;
                Close();
                e.Handled = true;
            };
            ok.Click += (_, _) =>
            {
                if (!IsVisible)
                {
                    return;
                }

                Accepted = true;
                Close();
            };
            cancel.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (e.ChangedButton != MouseButton.Left || e.ClickCount != 1)
                {
                    return;
                }

                Close();
                e.Handled = true;
            };
            cancel.Click += (_, _) =>
            {
                if (IsVisible)
                {
                    Close();
                }
            };
            row.Children.Add(ok);
            row.Children.Add(cancel);
            var root = new StackPanel();
            root.Children.Add(_box);
            root.Children.Add(row);
            AcrylicDialogChrome.SetBody(this, root, DesignMetrics.AudioPad);
            Loaded += (_, _) =>
            {
                _box.Focus();
                var length = selectStem ? DocumentFileNames.StemSelectLength(_box.Text) : _box.Text.Length;
                _box.Select(0, length);
            };
            AppDialogKeys.Attach(this, Close, closeOnEscape: true);
        }
    }
}
