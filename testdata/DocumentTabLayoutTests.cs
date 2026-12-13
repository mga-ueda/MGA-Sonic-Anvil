using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class DocumentTabLayoutTests
{
    [Fact]
    public void MinVisibleText_TakesSixCharacters()
    {
        Assert.Equal("abcdef", DocumentTabLayout.MinVisibleText("abcdefghij"));
        Assert.Equal("abc", DocumentTabLayout.MinVisibleText("abc"));
        Assert.Equal("", DocumentTabLayout.MinVisibleText(""));
        // 日本語は UTF-16 符号単位＝1 文字（BMP）。書記素 6 文字。
        Assert.Equal("カグツチのテ", DocumentTabLayout.MinVisibleText("カグツチのテーマ_260722_スネア.wav"));
    }

    [Fact]
    public void SnapWidthUp_CeilingsToDevicePixels()
    {
        Assert.Equal(156, DocumentTabLayout.SnapWidthUp(155.85, pixelsPerDip: 1), 3);
        // 155.85×1.25=194.8125 → ceil 195 → 156 DIP
        Assert.Equal(156, DocumentTabLayout.SnapWidthUp(155.85, pixelsPerDip: 1.25), 3);
        Assert.Equal(100, DocumentTabLayout.SnapWidthUp(100, pixelsPerDip: 1), 3);
    }

    [Fact]
    public void PreferredWidth_JapaneseTitle_CoversTextBlockAfterLayoutRounding()
    {
        // App.xaml は TextBlock=Display。Ideal 測りだと CJK が狭く CharacterEllipsis する。
        StaTestRunner.Run(() =>
        {
            const double dpi = 1.25;
            const string title = "サンプル波形_take01.wav";
            var preferred = DocumentTabLayout.PreferredWidth(title, dpi);
            AssertSingleTabTitleFits(title, preferred, markerVisible: false);
        });
    }

    [Fact]
    public void SameSessionOrder_RequiresMatchingReferences()
    {
        var a = new object();
        var b = new object();
        var c = new object();
        Assert.True(DocumentTabLayout.SameSessionOrder([a, b], [a, b]));
        Assert.False(DocumentTabLayout.SameSessionOrder([a, b], [a, c]));
        Assert.False(DocumentTabLayout.SameSessionOrder([a], [a, b]));
        Assert.False(DocumentTabLayout.SameSessionOrder([a, b], [b, a]));
    }

    [Fact]
    public void FitsWithoutArrows_WhenPreferredsOverflow_IsFalse()
    {
        DocumentTabSlot[] tabs =
        [
            new(220, 80, KeepWide: true),
            new(180, 80, KeepWide: false),
            new(180, 80, KeepWide: false),
        ];
        // 旧仕様は Min 換算で 380 なら true だったが、希望幅合計 580 なので矢印が要る。
        Assert.False(DocumentTabLayout.FitsWithoutArrows(tabs, hostWidth: 300));
        Assert.False(DocumentTabLayout.FitsWithoutArrows(tabs, hostWidth: 380));
    }

    [Fact]
    public void FitsWithoutArrows_WhenAllPreferredsFit_IsTrue()
    {
        DocumentTabSlot[] tabs =
        [
            new(220, 80, KeepWide: true),
            new(180, 80, KeepWide: false),
            new(180, 80, KeepWide: false),
        ];
        Assert.True(DocumentTabLayout.FitsWithoutArrows(tabs, hostWidth: 580));
    }

    [Fact]
    public void FitsWithoutArrows_KagutsuchiExample_DoesNotSilentlyShrink()
    {
        // 実報: 「カグツチのテーマ_260722_スネア.wav」が、希望幅合計は溢れるが
        // Min（6 文字）換算だと収まる幅のとき、矢印なしで黙って縮められ拡張子が欠けた。
        const double dpi = 1.25;
        const string kagutsuchi = "カグツチのテーマ_260722_スネア.wav";
        var kPref = DocumentTabLayout.PreferredWidth(kagutsuchi, dpi);
        var kMin = DocumentTabLayout.MinWidth(kagutsuchi, dpi);
        var shortPref = DocumentTabLayout.PreferredWidth("kick_01.wav", dpi);
        var shortMin = DocumentTabLayout.MinWidth("kick_01.wav", dpi);
        DocumentTabSlot[] tabs =
        [
            new(kPref, kMin, KeepWide: false),
            new(shortPref, shortMin, KeepWide: true),
            new(shortPref, shortMin, KeepWide: false),
            new(shortPref, shortMin, KeepWide: false),
        ];
        var sumPreferred = kPref + shortPref * 3;
        var sumMinsWithActive = shortPref + kMin + shortMin * 2;
        // Min 換算では収まるが希望幅では溢れる中間幅。
        var host = (sumMinsWithActive + sumPreferred) * 0.5;
        Assert.True(sumMinsWithActive <= host + 0.5);
        Assert.True(sumPreferred > host + 0.5);
        Assert.False(DocumentTabLayout.FitsWithoutArrows(tabs, host));

        var widths = new double[tabs.Length];
        // 矢印あり前提でバー幅＝希望幅合計なら、縮めずフル表示。
        DocumentTabLayout.Allocate(tabs, sumPreferred, widths);
        Assert.Equal(kPref, widths[0], 3);
    }

    [Fact]
    public void PreferredWidth_SingleKagutsuchiTab_KeepsFullNameWithoutEllipsis()
    {
        // 単一タブ実報: タブ間の奪い合いなしでも「カグツチのテーマ_260722_スネア.wav」が見切れた。
        // 原因は Ideal 測り vs App 既定 Display 描画の差（＋丸め）。
        StaTestRunner.Run(() =>
        {
            const string title = "カグツチのテーマ_260722_スネア.wav";
            foreach (var dpi in new[] { 1.0, 1.25, 1.5 })
            {
                var preferred = DocumentTabLayout.PreferredWidth(title, dpi);
                AssertSingleTabTitleFits(title, preferred, markerVisible: false);

                var withMarker = DocumentTabLayout.PreferredWidth(
                    title,
                    dpi,
                    FileNameColorMarkerVisual.SnappedSlotWidth(dpi));
                AssertSingleTabTitleFits(title, withMarker, markerVisible: true);
            }
        });
    }

    /// <summary>CreateTabItem 相当（DockPanel＋マーカー＋Display）で全文が収まるか。</summary>
    private static void AssertSingleTabTitleFits(string title, double preferred, bool markerVisible)
    {
        var titleBlock = new TextBlock
        {
            Text = title,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = DocumentTabLayout.TitleFontSize,
            FontFamily = new FontFamily("Consolas"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, DocumentTabLayout.TitleMarginRight, 0),
        };
        // App.xaml の TextBlock スタイルと同じ。
        TextOptions.SetTextFormattingMode(titleBlock, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(titleBlock, TextRenderingMode.ClearType);

        var marker = FileNameColorMarkerVisual.Create();
        if (markerVisible)
        {
            marker.Background = Brushes.OrangeRed;
            marker.Visibility = Visibility.Visible;
        }

        var titleHost = new DockPanel();
        DockPanel.SetDock(marker, Dock.Left);
        titleHost.Children.Add(marker);
        titleHost.Children.Add(titleBlock);

        var close = new TextBlock
        {
            Text = "×",
            Width = DocumentTabLayout.CloseWidth,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var grid = new Grid
        {
            Margin = new Thickness(DocumentTabLayout.GridPadLeft, 0, DocumentTabLayout.GridPadRight, 0),
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(titleHost, 0);
        Grid.SetColumn(close, 1);
        grid.Children.Add(titleHost);
        grid.Children.Add(close);

        var border = new DocumentTabChrome
        {
            Width = preferred,
            Child = new DockPanel { Children = { grid } },
            UseLayoutRounding = true,
            SnapsToDevicePixels = true,
        };
        border.Measure(new Size(preferred, 40));
        border.Arrange(new Rect(0, 0, preferred, 40));

        var need = new TextBlock
        {
            Text = title,
            FontFamily = new FontFamily("Consolas"),
            FontSize = DocumentTabLayout.TitleFontSize,
        };
        TextOptions.SetTextFormattingMode(need, TextFormattingMode.Display);
        need.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Assert.True(
            titleBlock.ActualWidth + 0.05 >= need.DesiredSize.Width,
            $"single-tab clipped: title={title}, marker={markerVisible}, actual={titleBlock.ActualWidth}, need={need.DesiredSize.Width}, preferred={preferred}, culture={CultureInfo.CurrentUICulture.Name}");
    }

    [Fact]
    public void WidthFor_UsesFullTitleWidthWithoutCap()
    {
        Assert.Equal(DocumentTabLayout.ChromeWidth + 300, DocumentTabLayout.WidthFor(300));
        Assert.True(DocumentTabLayout.WidthFor(300) > 220);
    }

    [Fact]
    public void Allocate_KeepsFullPreferredWhenSpaceAllows()
    {
        DocumentTabSlot[] tabs =
        [
            new(300, 80, KeepWide: true),
            new(250, 80, KeepWide: false),
        ];
        var widths = new double[2];
        DocumentTabLayout.Allocate(tabs, available: 600, widths);
        Assert.Equal(300, widths[0], 3);
        Assert.Equal(250, widths[1], 3);
    }

    [Fact]
    public void Allocate_KeepsActivePreferredAndShrinksOthersEqually()
    {
        DocumentTabSlot[] tabs =
        [
            new(200, 80, KeepWide: true),
            new(200, 80, KeepWide: false),
            new(200, 80, KeepWide: false),
        ];
        var widths = new double[3];
        DocumentTabLayout.Allocate(tabs, available: 480, widths);
        Assert.Equal(200, widths[0], 3);
        Assert.Equal(140, widths[1], 3);
        Assert.Equal(140, widths[2], 3);
    }

    [Fact]
    public void Allocate_StopsAtSixCharMin()
    {
        DocumentTabSlot[] tabs =
        [
            new(200, 80, KeepWide: true),
            new(200, 80, KeepWide: false),
            new(200, 80, KeepWide: false),
        ];
        var widths = new double[3];
        DocumentTabLayout.Allocate(tabs, available: 300, widths);
        Assert.Equal(200, widths[0], 3);
        Assert.Equal(80, widths[1], 3);
        Assert.Equal(80, widths[2], 3);
    }

    [Fact]
    public void Allocate_HitsNearMinFirstThenKeepsShrinkingTheRest()
    {
        DocumentTabSlot[] tabs =
        [
            new(200, 80, KeepWide: true),
            new(100, 90, KeepWide: false),
            new(200, 80, KeepWide: false),
        ];
        var widths = new double[3];
        DocumentTabLayout.Allocate(tabs, available: 400, widths);
        Assert.Equal(200, widths[0], 3);
        Assert.Equal(90, widths[1], 3);
        Assert.Equal(110, widths[2], 3);
    }

    [Fact]
    public void MultiTab_ShrinkInactiveAndShowArrows_WhenPreferredsOverflow()
    {
        // 希望幅合計がバーを超える → 矢印要。Allocate はアクティブ希望幅＋非アクティブ縮め。
        const double dpi = 1.25;
        const string kagutsuchi = "カグツチのテーマ_260722_スネア.wav";
        var kPref = DocumentTabLayout.PreferredWidth(kagutsuchi, dpi);
        var kMin = DocumentTabLayout.MinWidth(kagutsuchi, dpi);
        var shortPref = DocumentTabLayout.PreferredWidth("kick_01.wav", dpi);
        var shortMin = DocumentTabLayout.MinWidth("kick_01.wav", dpi);
        DocumentTabSlot[] tabs =
        [
            new(kPref, kMin, KeepWide: true),
            new(kPref, kMin, KeepWide: false),
            new(shortPref, shortMin, KeepWide: false),
            new(shortPref, shortMin, KeepWide: false),
        ];
        var sumPreferred = kPref * 2 + shortPref * 2;
        var host = sumPreferred * 0.7;
        Assert.False(DocumentTabLayout.FitsWithoutArrows(tabs, host));

        var widths = new double[tabs.Length];
        DocumentTabLayout.Allocate(tabs, host, widths);
        Assert.Equal(kPref, widths[0], 3);
        Assert.True(widths[1] < kPref - 0.5, $"inactive kagutsuchi should shrink: {widths[1]} vs pref {kPref}");
        Assert.True(widths[1] + 0.5 >= kMin, $"inactive kagutsuchi above min: {widths[1]} min={kMin}");
        Assert.True(widths[2] <= shortPref + 0.5);
        Assert.True(widths[3] <= shortPref + 0.5);
    }

    [Fact]
    public void MultiTab_NoShrinkNoArrows_WhenAllPreferredsFit()
    {
        DocumentTabSlot[] tabs =
        [
            new(200, 80, KeepWide: true),
            new(180, 80, KeepWide: false),
            new(160, 80, KeepWide: false),
        ];
        const double host = 540;
        Assert.True(DocumentTabLayout.FitsWithoutArrows(tabs, host));
        var widths = new double[3];
        DocumentTabLayout.Allocate(tabs, host, widths);
        Assert.Equal(200, widths[0], 3);
        Assert.Equal(180, widths[1], 3);
        Assert.Equal(160, widths[2], 3);
    }
}
