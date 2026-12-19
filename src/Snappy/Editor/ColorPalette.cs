using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Snappy.Editor;

/// <summary>Hue (0-360), saturation and value (0-1): the color model a palette square works in.</summary>
internal readonly record struct Hsv(double Hue, double Saturation, double Value)
{
    public static Hsv From(Color color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), delta = max - min;
        double hue = 0;
        if (delta > 0)
        {
            if (max == r) hue = 60 * (((g - b) / delta + 6) % 6);
            else if (max == g) hue = 60 * ((b - r) / delta + 2);
            else hue = 60 * ((r - g) / delta + 4);
        }
        return new Hsv(hue, max == 0 ? 0 : delta / max, max);
    }

    public Color ToColor()
    {
        double h = ((Hue % 360) + 360) % 360 / 60, c = Value * Saturation, x = c * (1 - Math.Abs(h % 2 - 1)), m = Value - c;
        var (r, g, b) = (int)h switch
        {
            0 => (c, x, 0d),
            1 => (x, c, 0d),
            2 => (0d, c, x),
            3 => (0d, x, c),
            4 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        return Color.FromRgb(Channel(r + m), Channel(g + m), Channel(b + m));
    }

    static byte Channel(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
}

/// <summary>
/// A color palette: a square for saturation (left to right) and brightness (bottom to top) of
/// one hue, and a rainbow bar under it to choose the hue. Drag in either.
/// </summary>
internal sealed class ColorPalette : FrameworkElement
{
    const double SquareHeight = 150, Gap = 12, BarHeight = 14, PaletteWidth = 220;

    static readonly LinearGradientBrush Rainbow = MakeRainbow();
    static readonly LinearGradientBrush ToWhite = Frozen(new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), new Point(0, 0), new Point(1, 0)));
    static readonly LinearGradientBrush ToBlack = Frozen(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, new Point(0, 0), new Point(0, 1)));

    Hsv _hsv = new(0, 1, 1);
    bool _draggingHue;

    public ColorPalette() => Cursor = Cursors.Cross;

    public Color Color
    {
        get => _hsv.ToColor();
        set
        {
            if (value == _hsv.ToColor()) return; // keep the hue of a gray or black the user is dragging through
            var hsv = Hsv.From(value);
            // Grays and black have no hue of their own; keep the bar where it was.
            _hsv = hsv.Saturation == 0 || hsv.Value == 0 ? hsv with { Hue = _hsv.Hue } : hsv;
            InvalidateVisual();
        }
    }

    /// <summary>The user chose a color by clicking or dragging.</summary>
    public event Action<Color>? ColorChanged;

    Rect Square => new(0, 0, PaletteWidth, SquareHeight);
    Rect Bar => new(0, SquareHeight + Gap, PaletteWidth, BarHeight);

    protected override Size MeasureOverride(Size availableSize) => new(PaletteWidth, SquareHeight + Gap + BarHeight);

    protected override void OnRender(DrawingContext dc)
    {
        var square = Square;
        var hue = new SolidColorBrush(new Hsv(_hsv.Hue, 1, 1).ToColor());
        dc.DrawRoundedRectangle(hue, null, square, 6, 6);
        dc.DrawRoundedRectangle(ToWhite, null, square, 6, 6);
        dc.DrawRoundedRectangle(ToBlack, null, square, 6, 6);

        var bar = Bar;
        dc.DrawRoundedRectangle(Rainbow, null, bar, BarHeight / 2, BarHeight / 2);

        var ring = new Pen(Brushes.White, 2);
        var shade = new Pen(new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)), 1);
        var spot = new Point(square.X + _hsv.Saturation * square.Width, square.Y + (1 - _hsv.Value) * square.Height);
        dc.DrawEllipse(new SolidColorBrush(_hsv.ToColor()), ring, spot, 7, 7);
        dc.DrawEllipse(null, shade, spot, 8.5, 8.5);

        var knob = new Point(bar.X + _hsv.Hue / 360 * bar.Width, bar.Y + bar.Height / 2);
        dc.DrawEllipse(hue, ring, knob, 8, 8);
        dc.DrawEllipse(null, shade, knob, 9.5, 9.5);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        _draggingHue = p.Y > SquareHeight + Gap / 2;
        CaptureMouse();
        Pick(p);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured) Pick(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    void Pick(Point p)
    {
        double x = Math.Clamp(p.X / PaletteWidth, 0, 1);
        _hsv = _draggingHue
            ? _hsv with { Hue = Math.Min(x * 360, 359.9) }
            : _hsv with { Saturation = x, Value = 1 - Math.Clamp(p.Y / SquareHeight, 0, 1) };
        InvalidateVisual();
        ColorChanged?.Invoke(_hsv.ToColor());
    }

    static LinearGradientBrush MakeRainbow()
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int i = 0; i <= 6; i++) brush.GradientStops.Add(new GradientStop(new Hsv(i * 60 % 360, 1, 1).ToColor(), i / 6.0));
        return Frozen(brush);
    }

    static LinearGradientBrush Frozen(LinearGradientBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
