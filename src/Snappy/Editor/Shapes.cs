using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Snappy.Editor;

/// <summary>Something drawn on a capture. Coordinates are image pixels.</summary>
internal abstract record Shape
{
    public abstract void Draw(DrawingContext dc);

    protected static SolidColorBrush BrushOf(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>A freehand stroke. The highlighter is wide, see-through and square-ended, like a marker.</summary>
internal sealed record StrokeShape(IReadOnlyList<Point> Points, Color Color, double Width, bool Highlighter) : Shape
{
    public override void Draw(DrawingContext dc)
    {
        if (Points.Count == 0) return;
        var brush = BrushOf(Highlighter ? Color.FromArgb(0x66, Color.R, Color.G, Color.B) : Color);
        if (Points.Count == 1)
        {
            if (Highlighter) dc.DrawRectangle(brush, null, new Rect(Points[0].X - Width / 2, Points[0].Y - Width / 2, Width, Width));
            else dc.DrawEllipse(brush, null, Points[0], Width / 2, Width / 2);
            return;
        }

        var cap = Highlighter ? PenLineCap.Square : PenLineCap.Round;
        var pen = new Pen(brush, Width) { StartLineCap = cap, EndLineCap = cap, LineJoin = PenLineJoin.Round };
        // One geometry, so a see-through stroke doesn't darken where it crosses itself.
        var path = new StreamGeometry();
        using (var ctx = path.Open())
        {
            ctx.BeginFigure(Points[0], isFilled: false, isClosed: false);
            for (int i = 1; i < Points.Count; i++) ctx.LineTo(Points[i], isStroked: true, isSmoothJoin: true);
        }
        dc.DrawGeometry(null, pen, path);
    }
}

internal sealed record LineShape(Point From, Point To, Color Color, double Width, bool Arrow) : Shape
{
    public override void Draw(DrawingContext dc)
    {
        var brush = BrushOf(Color);
        var pen = new Pen(brush, Width) { StartLineCap = PenLineCap.Round, EndLineCap = Arrow ? PenLineCap.Flat : PenLineCap.Round };
        var direction = To - From;
        double length = direction.Length;
        if (!Arrow || length < 1)
        {
            dc.DrawLine(pen, From, To);
            return;
        }

        direction.Normalize();
        double head = Math.Min(length, Math.Max(12, Width * 4.5));
        var back = To - direction * head;
        var side = new Vector(-direction.Y, direction.X) * (head * 0.45);
        dc.DrawLine(pen, From, To - direction * (head * 0.8)); // stops inside the head, so the tip stays sharp

        var tip = new StreamGeometry();
        using (var ctx = tip.Open())
        {
            ctx.BeginFigure(To, isFilled: true, isClosed: true);
            ctx.LineTo(back + side, true, false);
            ctx.LineTo(back - side, true, false);
        }
        dc.DrawGeometry(brush, null, tip);
    }
}

internal sealed record RectangleShape(Rect Bounds, Color Color, double Width) : Shape
{
    public override void Draw(DrawingContext dc) =>
        dc.DrawRectangle(null, new Pen(BrushOf(Color), Width) { LineJoin = PenLineJoin.Round }, Bounds);
}

internal sealed record EllipseShape(Rect Bounds, Color Color, double Width) : Shape
{
    public override void Draw(DrawingContext dc) =>
        dc.DrawEllipse(null, new Pen(BrushOf(Color), Width),
            new Point(Bounds.X + Bounds.Width / 2, Bounds.Y + Bounds.Height / 2), Bounds.Width / 2, Bounds.Height / 2);
}

internal sealed record TextShape(Point Origin, string Text, Color Color, double FontSize) : Shape
{
    public static readonly Typeface Typeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public override void Draw(DrawingContext dc) =>
        dc.DrawText(new FormattedText(Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface, FontSize, BrushOf(Color), 1.0), Origin);
}

/// <summary>An area of the capture replaced by large blocks, to hide what was there.</summary>
internal sealed record PixelateShape(Int32Rect Area, BitmapSource Pixels) : Shape
{
    public override void Draw(DrawingContext dc) =>
        dc.DrawImage(Pixels, new Rect(Area.X, Area.Y, Area.Width, Area.Height));
}
