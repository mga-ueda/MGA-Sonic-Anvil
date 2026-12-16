using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MgaSonicAnvil.UI;

internal sealed class RoundedButton : Button
{
    private bool _hover;
    private bool _pressed;

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(double), typeof(RoundedButton),
            new FrameworkPropertyMetadata(DesignMetrics.ControlCornerRadiusDefault, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HoverBackColorProperty =
        DependencyProperty.Register(nameof(HoverBackColor), typeof(Color?), typeof(RoundedButton),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FocusBackColorProperty =
        DependencyProperty.Register(nameof(FocusBackColor), typeof(Color?), typeof(RoundedButton),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PressedBackColorProperty =
        DependencyProperty.Register(nameof(PressedBackColor), typeof(Color?), typeof(RoundedButton),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DisabledBackColorProperty =
        DependencyProperty.Register(nameof(DisabledBackColor), typeof(Color), typeof(RoundedButton),
            new FrameworkPropertyMetadata(Color.FromRgb(0x1A, 0x1B, 0x26), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DisabledForeColorProperty =
        DependencyProperty.Register(nameof(DisabledForeColor), typeof(Color), typeof(RoundedButton),
            new FrameworkPropertyMetadata(Color.FromRgb(0x96, 0x96, 0x96), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderColorProperty =
        DependencyProperty.Register(nameof(BorderColor), typeof(Color?), typeof(RoundedButton),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HoverBorderColorProperty =
        DependencyProperty.Register(nameof(HoverBorderColor), typeof(Color?), typeof(RoundedButton),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PressedBorderColorProperty =
        DependencyProperty.Register(nameof(PressedBorderColor), typeof(Color?), typeof(RoundedButton),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DisabledBorderColorProperty =
        DependencyProperty.Register(nameof(DisabledBorderColor), typeof(Color?), typeof(RoundedButton),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BorderSizeProperty =
        DependencyProperty.Register(nameof(BorderSize), typeof(double), typeof(RoundedButton),
            new FrameworkPropertyMetadata(
                0d,
                FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    static RoundedButton()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(RoundedButton),
            new FrameworkPropertyMetadata(typeof(RoundedButton)));
        FocusVisualStyleProperty.OverrideMetadata(typeof(RoundedButton), new FrameworkPropertyMetadata(null));
    }

    public RoundedButton()
    {
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        Padding = new Thickness(8, 2, 8, 2);
        // OverridesDefaultStyle のため Button 既定スタイルの Center が来ない。Control 既定の Left を打ち消す。
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        Cursor = Cursors.Hand;
        FontWeight = FontWeights.Bold;
        FontSize = 12;
        OverridesDefaultStyle = true;
        FocusVisualStyle = null;
        Effect = null;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        Template = new ControlTemplate(typeof(Button));
        KeyboardNavigation.SetAcceptsReturn(this, true);
        IsEnabledChanged += (_, _) => InvalidateVisual();
        Loaded += (_, _) => InvalidateVisual();
        DesignMetrics.BindCorner(this);
    }

    public double CornerRadius
    {
        get => (double)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public Color? HoverBackColor
    {
        get => (Color?)GetValue(HoverBackColorProperty);
        set => SetValue(HoverBackColorProperty, value);
    }

    public Color? FocusBackColor
    {
        get => (Color?)GetValue(FocusBackColorProperty);
        set => SetValue(FocusBackColorProperty, value);
    }

    public Color? PressedBackColor
    {
        get => (Color?)GetValue(PressedBackColorProperty);
        set => SetValue(PressedBackColorProperty, value);
    }

    public Color DisabledBackColor
    {
        get => (Color)GetValue(DisabledBackColorProperty);
        set => SetValue(DisabledBackColorProperty, value);
    }

    public Color DisabledForeColor
    {
        get => (Color)GetValue(DisabledForeColorProperty);
        set => SetValue(DisabledForeColorProperty, value);
    }

    public Color? BorderColor
    {
        get => (Color?)GetValue(BorderColorProperty);
        set => SetValue(BorderColorProperty, value);
    }

    public Color? HoverBorderColor
    {
        get => (Color?)GetValue(HoverBorderColorProperty);
        set => SetValue(HoverBorderColorProperty, value);
    }

    public Color? PressedBorderColor
    {
        get => (Color?)GetValue(PressedBorderColorProperty);
        set => SetValue(PressedBorderColorProperty, value);
    }

    public Color? DisabledBorderColor
    {
        get => (Color?)GetValue(DisabledBorderColorProperty);
        set => SetValue(DisabledBorderColorProperty, value);
    }

    public double BorderSize
    {
        get => (double)GetValue(BorderSizeProperty);
        set => SetValue(BorderSizeProperty, value);
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        _hover = true;
        InvalidateVisual();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hover = false;
        _pressed = false;
        InvalidateVisual();
        base.OnMouseLeave(e);
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters)
    {
        if (new Rect(RenderSize).Contains(hitTestParameters.HitPoint))
        {
            return new PointHitTestResult(this, hitTestParameters.HitPoint);
        }

        return null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _pressed = true;
        InvalidateVisual();
        base.OnMouseLeftButtonDown(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _pressed = false;
        InvalidateVisual();
        base.OnMouseLeftButtonUp(e);
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        InvalidateVisual();
        base.OnGotKeyboardFocus(e);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        InvalidateVisual();
        base.OnLostKeyboardFocus(e);
    }

    protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
    {
        InvalidateVisual();
        base.OnIsPressedChanged(e);
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size constraint)
    {
        var raw = Content as string ?? Content?.ToString() ?? string.Empty;
        var text = ResolveAccessDisplayText(raw, out _);
        var stroke = Math.Max(0d, BorderSize);
        // 枠線＋日本語 Bold のはみ出し余裕
        var width = Padding.Left + Padding.Right + stroke * 2d + 2d;
        var height = Padding.Top + Padding.Bottom + stroke * 2d;
        if (!string.IsNullOrEmpty(text))
        {
            var formatted = new FormattedText(
                text,
                CultureInfo.CurrentUICulture,
                FlowDirection,
                new Typeface(FontFamily, FontStyle, FontWeight, FontStretch),
                FontSize,
                Brushes.Black,
                UiDpi.Get(this).PixelsPerDip);
            width += formatted.WidthIncludingTrailingWhitespace;
            height += formatted.Height;
        }

        width = Math.Max(width, MinWidth);
        height = Math.Max(height, MinHeight);
        if (!double.IsNaN(Width) && !double.IsInfinity(Width))
        {
            width = Width;
        }

        if (!double.IsNaN(Height) && !double.IsInfinity(Height))
        {
            height = Height;
        }

        // 明示 Max のみで縮める。親制約で Desired を切ると文字が見切れる。
        if (!double.IsInfinity(MaxWidth) && MaxWidth > 0d)
        {
            width = Math.Min(width, MaxWidth);
        }

        if (!double.IsInfinity(MaxHeight) && MaxHeight > 0d)
        {
            height = Math.Min(height, MaxHeight);
        }

        return new Size(Math.Max(0d, width), Math.Max(0d, height));
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0d || height <= 0d)
        {
            return;
        }

        var stroke = Math.Max(0d, BorderSize);
        var inset = stroke / 2d;
        var bounds = new Rect(inset, inset, Math.Max(0d, width - stroke), Math.Max(0d, height - stroke));
        var radius = Math.Max(0d, CornerRadius - inset);
        var geometry = WpfControlHelpers.RoundedRectGeometry(bounds, radius);

        Pen? pen = null;
        if (stroke > 0d && ResolveBorderColor() is Color border)
        {
            pen = new Pen(WpfControlHelpers.FrozenBrush(border), stroke)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            if (pen.CanFreeze)
            {
                pen.Freeze();
            }
        }

        dc.DrawGeometry(WpfControlHelpers.FrozenBrush(ResolveFillColor()), pen, geometry);

        var raw = Content as string ?? Content?.ToString() ?? string.Empty;
        var text = ResolveAccessDisplayText(raw, out var underlineIndex);
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var textColor = IsEnabled
            ? Foreground is SolidColorBrush solid ? solid.Color : Theme.Get("PrimaryForeBrush")
            : DisabledForeColor == DisabledForeBootstrap
                ? Theme.Get("MutedForeBrush")
                : DisabledForeColor;
        var brush = WpfControlHelpers.FrozenBrush(textColor);
        var innerW = Math.Max(1d, ActualWidth - Padding.Left - Padding.Right - stroke * 2d);
        var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        var dip = UiDpi.Get(this).PixelsPerDip;
        var natural = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection,
            typeface,
            FontSize,
            brush,
            dip);
        var formatted = natural;
        if (natural.WidthIncludingTrailingWhitespace > innerW + 0.5d)
        {
            formatted = new FormattedText(
                text,
                CultureInfo.CurrentUICulture,
                FlowDirection,
                typeface,
                FontSize,
                brush,
                dip)
            {
                MaxTextWidth = innerW,
                Trimming = TextTrimming.CharacterEllipsis,
            };
        }

        var alignPad = HorizontalContentAlignment switch
        {
            HorizontalAlignment.Left => 0d,
            HorizontalAlignment.Right => Math.Max(0d, innerW - formatted.Width),
            _ => Math.Max(0d, (innerW - formatted.Width) / 2d),
        };
        var textX = Padding.Left + stroke + alignPad;
        var textY = (ActualHeight - formatted.Height) / 2d;
        dc.DrawText(formatted, new Point(textX, textY));

        if ((uint)underlineIndex < (uint)text.Length)
        {
            var prefix = text[..underlineIndex];
            var mark = text.Substring(underlineIndex, 1);
            var prefixW = prefix.Length == 0
                ? 0d
                : new FormattedText(
                    prefix,
                    CultureInfo.CurrentUICulture,
                    FlowDirection,
                    typeface,
                    FontSize,
                    brush,
                    dip).WidthIncludingTrailingWhitespace;
            var markW = new FormattedText(
                mark,
                CultureInfo.CurrentUICulture,
                FlowDirection,
                typeface,
                FontSize,
                brush,
                dip).WidthIncludingTrailingWhitespace;
            if (markW > 0.5d)
            {
                var y = textY + formatted.Height - Math.Max(1d, FontSize * 0.08d);
                var underline = new Pen(brush, Math.Max(1d, FontSize * 0.06d));
                if (underline.CanFreeze)
                {
                    underline.Freeze();
                }

                dc.DrawLine(
                    underline,
                    new Point(textX + prefixW, y),
                    new Point(textX + prefixW + markW, y));
            }
        }
    }

    /// <summary>WPF AccessText と同様に先頭の <c>_X</c> をニーモニック、 <c>__</c> を文字 "_" とする。</summary>
    private static string ResolveAccessDisplayText(string text, out int underlineIndex)
    {
        underlineIndex = -1;
        if (string.IsNullOrEmpty(text) || text.IndexOf('_') < 0)
        {
            return text;
        }

        var chars = new char[text.Length];
        var n = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '_' && i + 1 < text.Length)
            {
                if (text[i + 1] == '_')
                {
                    chars[n++] = '_';
                    i++;
                    continue;
                }

                if (underlineIndex < 0)
                {
                    underlineIndex = n;
                }

                chars[n++] = text[i + 1];
                i++;
                continue;
            }

            chars[n++] = text[i];
        }

        return new string(chars, 0, n);
    }

    private static readonly Color DisabledBackBootstrap = Color.FromRgb(0x1A, 0x1B, 0x26);
    private static readonly Color DisabledForeBootstrap = Color.FromRgb(0x96, 0x96, 0x96);

    private Color ResolveFillColor()
    {
        if (!IsEnabled)
        {
            // 型既定のままなら色設定のクローム背景を使う（ActionButtonLooks で上書きしたものは優先）。
            return DisabledBackColor == DisabledBackBootstrap
                ? Theme.Get("ChromeBackBrush")
                : DisabledBackColor;
        }

        if ((_pressed || IsPressed) && PressedBackColor is Color pressed)
        {
            return pressed;
        }

        if (IsKeyboardFocused && FocusBackColor is Color focus)
        {
            return focus;
        }

        if (_hover && HoverBackColor is Color hover)
        {
            return hover;
        }

        if (Background is SolidColorBrush back)
        {
            return back.Color;
        }

        return Theme.Get("ChromeBackBrush");
    }

    private Color? ResolveBorderColor()
    {
        if (!IsEnabled)
        {
            return DisabledBorderColor ?? BorderColor;
        }

        if (_pressed || IsPressed)
        {
            return PressedBorderColor ?? BorderColor;
        }

        if (_hover || IsKeyboardFocused)
        {
            return HoverBorderColor ?? BorderColor;
        }

        return BorderColor;
    }
}

internal static class ActionButtonLooks
{
    public static void ApplyClear(RoundedButton button) =>
        Apply(
            button,
            Theme.Get("ClearButtonFillBrush"),
            Theme.Get("ClearButtonFocusFillBrush"),
            Theme.Get("ClearButtonHoverFillBrush"),
            Theme.Get("ClearButtonBackBrush"),
            Theme.Get("ClearButtonHoverBackBrush"),
            Theme.Get("ClearButtonPressedBackBrush"),
            Theme.Get("ClearButtonForeBrush"));

    public static void ApplyAccent(RoundedButton button) =>
        Apply(
            button,
            Theme.Get("ExportButtonFillBrush"),
            Theme.Get("ExportButtonFocusFillBrush"),
            Theme.Get("ExportButtonHoverFillBrush"),
            Theme.Get("ExportButtonBackBrush"),
            Theme.Get("ExportButtonHoverBackBrush"),
            Theme.Get("ExportButtonPressedBackBrush"),
            Theme.Get("ExportButtonForeBrush"));

    /// <summary>警告寄り（永続スロットと同系のオレンジ）。ダイアログ枠は 2px。</summary>
    public static void ApplyOrange(RoundedButton button) =>
        Apply(
            button,
            Theme.Get("VstInsertSlotPersistFillBrush"),
            Theme.Get("VstInsertSlotPersistFocusFillBrush"),
            Theme.Get("VstInsertSlotPersistHoverFillBrush"),
            Theme.Get("VstInsertSlotPersistBackBrush"),
            Theme.Get("VstInsertSlotPersistHoverBackBrush"),
            Theme.Get("VstInsertSlotPersistPressedBackBrush"),
            Theme.Get("VstInsertSlotPersistForeBrush"));

    /// <summary>F3 ソロ・オン。オレンジ塗りで IN／OUT と同じ枠付きボタン。</summary>
    public static void ApplyOrangeOn(RoundedButton button) =>
        Apply(
            button,
            Theme.Get("VstInsertSlotPersistBackBrush"),
            Theme.Get("VstInsertSlotPersistHoverBackBrush"),
            Theme.Get("VstInsertSlotPersistHoverBackBrush"),
            Theme.Get("VstInsertSlotPersistHoverBackBrush"),
            Theme.Get("VstInsertSlotPersistBackBrush"),
            Theme.Get("VstInsertSlotPersistPressedBackBrush"),
            Theme.Get("VstInsertSlotPersistForeBrush"));

    /// <summary>F3 ミュート・オン。Cancel 系の赤塗りで IN／OUT と同じ枠付きボタン。</summary>
    public static void ApplyRedOn(RoundedButton button) =>
        Apply(
            button,
            Theme.Get("ClearButtonBackBrush"),
            Theme.Get("ClearButtonHoverBackBrush"),
            Theme.Get("ClearButtonHoverBackBrush"),
            Theme.Get("ClearButtonHoverBackBrush"),
            Theme.Get("ClearButtonBackBrush"),
            Theme.Get("ClearButtonPressedBackBrush"),
            Theme.Get("ClearButtonForeBrush"));

    public static void ApplyVstInsertEmpty(RoundedButton button) =>
        Apply(
            button,
            Theme.Get("VstInsertSlotEmptyFillBrush"),
            Theme.Get("VstInsertSlotEmptyFocusFillBrush"),
            Theme.Get("VstInsertSlotEmptyHoverFillBrush"),
            Theme.Get("VstInsertSlotEmptyBackBrush"),
            Theme.Get("VstInsertSlotEmptyHoverBackBrush"),
            Theme.Get("VstInsertSlotEmptyPressedBackBrush"),
            Theme.Get("VstInsertSlotEmptyForeBrush"),
            borderSize: 1);

    public static void ApplyVstInsertFilled(RoundedButton button) =>
        Apply(
            button,
            Theme.Get("VstInsertSlotFilledFillBrush"),
            Theme.Get("VstInsertSlotFilledFocusFillBrush"),
            Theme.Get("VstInsertSlotFilledHoverFillBrush"),
            Theme.Get("VstInsertSlotFilledBackBrush"),
            Theme.Get("VstInsertSlotFilledHoverBackBrush"),
            Theme.Get("VstInsertSlotFilledPressedBackBrush"),
            Theme.Get("VstInsertSlotFilledForeBrush"),
            borderSize: 1);

    public static void ApplyVstInsertPersist(RoundedButton button) =>
        Apply(
            button,
            Theme.Get("VstInsertSlotPersistFillBrush"),
            Theme.Get("VstInsertSlotPersistFocusFillBrush"),
            Theme.Get("VstInsertSlotPersistHoverFillBrush"),
            Theme.Get("VstInsertSlotPersistBackBrush"),
            Theme.Get("VstInsertSlotPersistHoverBackBrush"),
            Theme.Get("VstInsertSlotPersistPressedBackBrush"),
            Theme.Get("VstInsertSlotPersistForeBrush"),
            borderSize: 1);

    public static void ApplyStatusExport(RoundedButton button)
    {
        Apply(
            button,
            Theme.Get("StatusExportButtonFillBrush"),
            Theme.Get("StatusExportButtonHoverFillBrush"),
            Theme.Get("StatusExportButtonHoverFillBrush"),
            Theme.Get("StatusExportButtonBackBrush"),
            Theme.Get("StatusExportButtonHoverBackBrush"),
            Theme.Get("StatusExportButtonPressedBackBrush"),
            Theme.Get("StatusExportButtonForeBrush"),
            borderSize: 1);
        button.DisabledBackColor = Theme.Get("PlayerComboDisabledFillBrush");
        button.DisabledBorderColor = Theme.Get("PlayerComboDisabledFillBrush");
        button.InvalidateVisual();
    }

    private static void Apply(
        RoundedButton button,
        Color fill,
        Color focusFill,
        Color hoverFill,
        Color border,
        Color hoverBorder,
        Color pressedBorder,
        Color fore,
        double borderSize = 2)
    {
        button.Background = WpfControlHelpers.FrozenBrush(fill);
        button.FocusBackColor = focusFill;
        button.HoverBackColor = hoverFill;
        button.PressedBackColor = fill;
        button.DisabledBackColor = Theme.Get("ChromeBackBrush");
        button.DisabledForeColor = Theme.Get("TransportDisabledForeBrush");
        button.BorderColor = border;
        button.HoverBorderColor = hoverBorder;
        button.PressedBorderColor = pressedBorder;
        button.DisabledBorderColor = Theme.Get("ChromeBorderBrush");
        button.BorderSize = borderSize;
        button.Foreground = WpfControlHelpers.FrozenBrush(fore);
        button.InvalidateVisual();
    }
}
