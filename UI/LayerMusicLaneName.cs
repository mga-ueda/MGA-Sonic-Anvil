using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MgaSonicAnvil.UI;

/// <summary>
/// F3 レーン左上のファイル名。選択範囲に重なる部分だけ文字色を反転する。
/// </summary>
internal sealed class LayerMusicLaneName : Grid
{
    /// <summary>クリップの縁でグリフのはみ出しが切れないための余白。</summary>
    private const double ClipPad = 4;

    private readonly LayerMusicWaveStrip _wave;
    private readonly TextBlock _normal = MakeText();
    private readonly TextBlock _inverted = MakeText();
    private (double X0, double X1, double Width, double Height)? _applied;

    public LayerMusicLaneName(LayerMusicWaveStrip wave)
    {
        _wave = wave;
        IsHitTestVisible = false;
        _inverted.Visibility = Visibility.Hidden;
        Children.Add(_normal);
        Children.Add(_inverted);
        RefreshAppearance();
        _wave.SelectionBandChanged += (_, _) => UpdateClips();
        SizeChanged += (_, _) => UpdateClips();
    }

    public string Text
    {
        get => _normal.Text;
        set
        {
            _normal.Text = value;
            _inverted.Text = value;
        }
    }

    internal TextBlock NormalText => _normal;

    internal TextBlock InvertedText => _inverted;

    public void RefreshAppearance()
    {
        var fore = Theme.Get("PrimaryForeBrush");
        _normal.Foreground = WpfControlHelpers.FrozenBrush(fore);
        _inverted.Foreground = WpfControlHelpers.FrozenBrush(InvertColor(fore));
    }

    internal static Color InvertColor(Color color) =>
        Color.FromArgb(color.A, (byte)(255 - color.R), (byte)(255 - color.G), (byte)(255 - color.B));

    private static TextBlock MakeText() => new()
    {
        TextTrimming = TextTrimming.CharacterEllipsis,
        IsHitTestVisible = false,
    };

    private void UpdateClips()
    {
        var width = ActualWidth;
        var height = ActualHeight;
        var offset = VisualTreeHelper.GetOffset(this).X - VisualTreeHelper.GetOffset(_wave).X;
        if (width <= 0 || height <= 0 || !_wave.TryGetSelectionBand(out var x0, out var x1))
        {
            ClearClips();
            return;
        }

        x0 -= offset;
        x1 -= offset;
        if (x1 <= 0 || x0 >= width)
        {
            ClearClips();
            return;
        }

        var next = (x0, x1, width, height);
        if (_applied == next)
        {
            return;
        }

        _applied = next;
        var top = -ClipPad;
        var clipHeight = height + ClipPad * 2;
        var inside = new RectangleGeometry(new Rect(x0, top, x1 - x0, clipHeight));
        inside.Freeze();

        var outside = new GeometryGroup { FillRule = FillRule.Nonzero };
        var left = -ClipPad;
        var right = width + ClipPad;
        if (x0 > left)
        {
            outside.Children.Add(new RectangleGeometry(new Rect(left, top, x0 - left, clipHeight)));
        }

        if (x1 < right)
        {
            outside.Children.Add(new RectangleGeometry(new Rect(x1, top, right - x1, clipHeight)));
        }

        outside.Freeze();
        _normal.Clip = outside;
        _inverted.Clip = inside;
        _inverted.Visibility = Visibility.Visible;
    }

    private void ClearClips()
    {
        if (_applied is null)
        {
            return;
        }

        _applied = null;
        _normal.Clip = null;
        _inverted.Clip = null;
        _inverted.Visibility = Visibility.Hidden;
    }
}
