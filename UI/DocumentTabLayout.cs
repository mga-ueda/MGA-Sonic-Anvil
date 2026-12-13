using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace MgaSonicAnvil.UI;

internal readonly record struct DocumentTabSlot(double Preferred, double Min, bool KeepWide);

/// <summary>
/// タブバーの幅配分。
/// 希望幅合計がバーに入るときだけ矢印なし（黙って縮めない）。
/// 収まらないときは矢印を出し、あわせて非アクティブを最大 6 文字 Min まで縮める
/// （アクティブ KeepWide は希望幅を保つ）。
/// 希望幅は App 既定の Display 測り＋オーバーハング＋切り上げ
/// （Ideal 測りだと CJK が狭く、単一タブでも CharacterEllipsis する）。
/// </summary>
internal static class DocumentTabLayout
{
    public const int MinVisibleChars = 6;
    public const double TitleFontSize = 11;
    public const double CloseWidth = 14;
    public const double GridPadLeft = 10;
    public const double GridPadRight = 4;
    public const double TitleMarginRight = 6;
    /// <summary>
    /// 末尾省略を避ける追加 DIP。App.xaml の TextBlock=Display 実測と、
    /// UseLayoutRounding で星列が細る分を見込む（Ideal 測り＋2px では足りなかった）。
    /// </summary>
    public const double TitleSafetyPad = 4;
    /// <summary>上下のわずかな余白。</summary>
    public const double GapVertical = 1;
    /// <summary>タブ間のすき間。</summary>
    public const double GapRight = 2;

    /// <summary>
    /// Consolas 優先。日本語などは OS フォールバック（Yu Gothic UI 等）で測る。
    /// TextBlock の FontFamily=Consolas と同じ経路。
    /// </summary>
    private static readonly Typeface TitleTypeface =
        new(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    /// <summary>タブ角の丸み（設定の GUI 角丸に追随）。</summary>
    public static double CornerRadius =>
        Math.Clamp(DesignMetrics.ControlCornerRadius, 0, 10);

    public static double ChromeWidth =>
        GridPadLeft + GridPadRight + TitleMarginRight + CloseWidth;

    public static Thickness ItemMargin => new(0, GapVertical, GapRight, GapVertical);

    /// <summary>
    /// 先頭から最大 <see cref="MinVisibleChars"/> 文字（書記素クラスタ）。
    /// <see cref="string.Length"/>（UTF-16 符号単位）だとサロゲートでズレるため TextElement で切る。
    /// </summary>
    public static string MinVisibleText(string? title)
    {
        title ??= "";
        if (title.Length == 0)
        {
            return "";
        }

        var enumerator = StringInfo.GetTextElementEnumerator(title);
        var count = 0;
        var end = 0;
        while (enumerator.MoveNext())
        {
            count++;
            end = enumerator.ElementIndex + enumerator.GetTextElement().Length;
            if (count >= MinVisibleChars)
            {
                break;
            }
        }

        return count == 0 || end >= title.Length ? title : title[..end];
    }

    /// <summary>DIP 幅をデバイスピクセル境界へ切り上げ（丸めで狭くしない）。</summary>
    public static double SnapWidthUp(double width, double pixelsPerDip)
    {
        if (width <= 0)
        {
            return 0;
        }

        var dpi = Math.Max(1e-6, pixelsPerDip);
        return Math.Ceiling((width * dpi) - 1e-6) / dpi;
    }

    public static double MeasureTitle(string text, double pixelsPerDip)
    {
        var dpi = Math.Max(1e-6, pixelsPerDip);
        // App.xaml の TextBlock は Display。Ideal だと CJK が狭く出て
        // CharacterEllipsis する（単一タブのカグツチ実例）。プレイリスト Name 列と同じ。
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            TitleTypeface,
            TitleFontSize,
            Brushes.Black,
            numberSubstitution: null,
            TextFormattingMode.Display,
            dpi);
        var width = formatted.WidthIncludingTrailingWhitespace;
        if (formatted.OverhangLeading < 0)
        {
            width -= formatted.OverhangLeading;
        }

        if (formatted.OverhangAfter > 0)
        {
            width += formatted.OverhangAfter;
        }

        return width;
    }

    public static double WidthFor(double titleWidth) =>
        ChromeWidth + Math.Max(0, titleWidth);

    public static double PreferredWidth(string? title, double pixelsPerDip, double extra = 0) =>
        SnapWidthUp(
            WidthFor(MeasureTitle(title ?? "", pixelsPerDip) + Math.Max(0, extra) + TitleSafetyPad),
            pixelsPerDip);

    public static double MinWidth(string? title, double pixelsPerDip, double extra = 0) =>
        SnapWidthUp(
            WidthFor(MeasureTitle(MinVisibleText(title), pixelsPerDip) + Math.Max(0, extra) + TitleSafetyPad),
            pixelsPerDip);

    /// <summary>
    /// 全タブを希望幅のまま置けるか。旧くは非アクティブを Min（6 文字）換算していたため、
    /// 希望幅合計が溢れていても矢印が出ず、非アクティブだけが黙って縮められていた。
    /// </summary>
    public static bool FitsWithoutArrows(ReadOnlySpan<DocumentTabSlot> tabs, double hostWidth)
    {
        if (hostWidth <= 0)
        {
            return true;
        }

        var need = 0d;
        foreach (var tab in tabs)
        {
            need += Math.Max(tab.Min, tab.Preferred);
        }

        return need <= hostWidth + 0.5;
    }

    public static void Allocate(ReadOnlySpan<DocumentTabSlot> tabs, double available, Span<double> widths)
    {
        if (widths.Length < tabs.Length)
        {
            throw new ArgumentException("widths is shorter than tabs.", nameof(widths));
        }

        var sum = 0d;
        for (var i = 0; i < tabs.Length; i++)
        {
            var min = Math.Max(0, tabs[i].Min);
            var preferred = Math.Max(min, tabs[i].Preferred);
            widths[i] = preferred;
            sum += preferred;
        }

        var overflow = sum - available;
        while (overflow > 0.5)
        {
            var shrinkable = 0;
            for (var i = 0; i < tabs.Length; i++)
            {
                if (!tabs[i].KeepWide && widths[i] > tabs[i].Min + 1e-3)
                {
                    shrinkable++;
                }
            }

            if (shrinkable == 0)
            {
                break;
            }

            var cut = overflow / shrinkable;
            var shrunk = 0d;
            for (var i = 0; i < tabs.Length; i++)
            {
                if (tabs[i].KeepWide || widths[i] <= tabs[i].Min + 1e-3)
                {
                    continue;
                }

                var take = Math.Min(cut, widths[i] - tabs[i].Min);
                widths[i] -= take;
                shrunk += take;
            }

            if (shrunk <= 1e-6)
            {
                break;
            }

            overflow -= shrunk;
        }
    }

    /// <summary>
    /// 送り／戻し。wrap なら端で反対側へ回る。長押し連続では wrap=false で端に一旦止まる。
    /// skip が true の位置は飛ばす。
    /// </summary>
    public static int AdjacentIndex(
        int index,
        int count,
        int delta,
        Func<int, bool>? skip = null,
        bool wrap = true)
    {
        if (count <= 0)
        {
            return 0;
        }

        index = Math.Clamp(index, 0, count - 1);
        if (count == 1 || delta == 0)
        {
            return index;
        }

        var step = delta > 0 ? 1 : -1;
        if (!wrap)
        {
            for (var i = index + step; i >= 0 && i < count; i += step)
            {
                if (skip is null || !skip(i))
                {
                    return i;
                }
            }

            return index;
        }

        var next = index;
        for (var n = 1; n < count; n++)
        {
            next = (next + step + count) % count;
            if (skip is null || !skip(next))
            {
                return next;
            }
        }

        return index;
    }

    /// <summary>
    /// 先頭から見て、skip が false の最初の位置。全部 skip、または count が 0 なら -1。
    /// </summary>
    public static int FirstVisibleIndex(int count, Func<int, bool>? skip = null)
    {
        if (count <= 0)
        {
            return -1;
        }

        for (var i = 0; i < count; i++)
        {
            if (skip is null || !skip(i))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>タブバーの Tag 順がセッション順と一致するか（再利用可否）。</summary>
    public static bool SameSessionOrder(
        IReadOnlyList<object?> tabTags,
        IReadOnlyList<object?> sessions)
    {
        if (tabTags.Count != sessions.Count)
        {
            return false;
        }

        for (var i = 0; i < tabTags.Count; i++)
        {
            if (!ReferenceEquals(tabTags[i], sessions[i]))
            {
                return false;
            }
        }

        return true;
    }
}
