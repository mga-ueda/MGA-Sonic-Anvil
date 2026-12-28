using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class DarkRadioButtonStyleTests
{
    [Fact]
    public void DarkRadioButtonStyle_ShowsDotWhenChecked()
    {
        RunSta(() =>
        {
            var radio = CreateRadio("Option");
            var dot = Assert.IsType<Ellipse>(radio.Template.FindName("Dot", radio));
            Assert.Equal(Visibility.Collapsed, dot.Visibility);

            radio.IsChecked = true;
            Assert.Equal(Visibility.Visible, dot.Visibility);
        });
    }

    [Fact]
    public void DarkRadioButtonStyle_ColorsAccessText()
    {
        RunSta(() =>
        {
            var radio = CreateRadio("_Option");
            var access = FindChild<AccessText>(radio);
            Assert.NotNull(access);
            Assert.NotNull(access.Style);
            Assert.Same(Application.Current!.FindResource("PrimaryForeBrush"), access.Foreground);
        });
    }

    private static RadioButton CreateRadio(string content)
    {
        EnsureControls();
        var radio = new RadioButton
        {
            Content = content,
            Style = (Style)Application.Current!.FindResource("DarkRadioButtonStyle"),
        };
        radio.ApplyTemplate();
        radio.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        radio.Arrange(new Rect(radio.DesiredSize));
        radio.UpdateLayout();
        return radio;
    }

    private static T? FindChild<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                return match;
            }

            if (FindChild<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static void EnsureControls()
    {
        if (Application.Current is null)
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        }

        var resources = Application.Current!.Resources;
        if (resources["DarkRadioButtonStyle"] is Style)
        {
            return;
        }

        var assembly = Uri.EscapeDataString(typeof(LibraryBrowserView).Assembly.GetName().Name!);
        resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{assembly};component/Themes/UiColors.xaml", UriKind.Absolute),
        });
        resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{assembly};component/Themes/Controls.xaml", UriKind.Absolute),
        });
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }
}
