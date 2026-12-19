using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Snappy.Editor;

internal enum EditorTool
{
    Pen,
    Highlighter,
    Line,
    Arrow,
    Rectangle,
    Ellipse,
    Text,
    Blur,
    Crop,
    Eyedropper,
}

/// <summary>
/// Shows an <see cref="EditorDocument"/> and turns mouse drags into shapes. One unit here is one
/// image pixel; the window zooms it with a layout transform.
/// </summary>
internal sealed class EditorCanvas : FrameworkElement
{
    EditorDocument? _document;
    EditorTool _tool;
    Point? _start;
    List<Point>? _points;
    Shape? _preview;
    Rect? _area; // the rectangle being dragged with the blur or crop tool

    public EditorCanvas()
    {
        Cursor = Cursors.Cross;
        ClipToBounds = true;
    }

    public EditorDocument? Document
    {
        get => _document;
        set
        {
            if (_document is not null) _document.Changed -= OnDocumentChanged;
            _document = value;
            if (_document is not null) _document.Changed += OnDocumentChanged;
            OnDocumentChanged();
        }
    }

    public EditorTool Tool
    {
        get => _tool;
        set
        {
            Cancel();
            _tool = value;
            Cursor = value == EditorTool.Text ? Cursors.IBeam : Cursors.Cross;
        }
    }

    public Color Color { get; set; } = Colors.Red;

    /// <summary>Line thickness in image pixels; the other tools scale from it.</summary>
    public double StrokeSize { get; set; } = 4;

    /// <summary>Screen units per image pixel, so guide lines stay one screen pixel thin.</summary>
    public double Zoom { get; set; } = 1;

    public double FontSize => 12 + StrokeSize * 3;

    /// <summary>The text tool was clicked at this image point.</summary>
    public event Action<Point>? TextRequested;

    /// <summary>The eyedropper picked a color.</summary>
    public event Action<Color>? ColorPicked;

    /// <summary>The pointer is over this image pixel, or over nothing (null).</summary>
    public event Action<Point?>? Hovered;

    /// <summary>Drops a shape that is still being drawn.</summary>
    public void Cancel()
    {
        if (_start is null) return;
        Reset();
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    void Reset()
    {
        _start = null;
        _points = null;
        _preview = null;
        _area = null;
        InvalidateVisual();
    }

    void OnDocumentChanged()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) =>
        _document is null ? default : new Size(_document.Crop.Width, _document.Crop.Height);

    protected override void OnRender(DrawingContext dc)
    {
        if (_document is null) return;
        var crop = _document.Crop;
        dc.PushTransform(new TranslateTransform(-crop.X, -crop.Y));
        _document.Draw(dc, _preview);

        if (_area is { } area)
        {
            double pixel = 1 / Math.Max(Zoom, 0.01);
            if (_tool == EditorTool.Crop)
            {
                var outside = new CombinedGeometry(GeometryCombineMode.Exclude,
                    new RectangleGeometry(new Rect(crop.X, crop.Y, crop.Width, crop.Height)), new RectangleGeometry(area));
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), null, outside);
            }
            // Black under white dashes: visible on any picture.
            dc.DrawRectangle(null, new Pen(Brushes.Black, pixel), area);
            dc.DrawRectangle(null, new Pen(Brushes.White, pixel) { DashStyle = new DashStyle([4, 4], 0) }, area);
        }
        dc.Pop();
    }

    Point ToImage(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        var crop = _document!.Crop;
        return new Point(p.X + crop.X, p.Y + crop.Y);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_document is null) return;
        var p = ToImage(e);
        switch (_tool)
        {
            case EditorTool.Text:
                TextRequested?.Invoke(p);
                e.Handled = true; // keep the focus the text box is about to take
                return;
            case EditorTool.Eyedropper:
                if (_document.PixelAt((int)p.X, (int)p.Y) is { } color) ColorPicked?.Invoke(color);
                return;
        }

        _start = p;
        _points = _tool is EditorTool.Pen or EditorTool.Highlighter ? [p] : null;
        CaptureMouse();
        Update(p);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_document is null) return;
        var p = ToImage(e);
        Hovered?.Invoke(p);
        if (_start is not null) Update(p);
    }

    protected override void OnMouseLeave(MouseEventArgs e) => Hovered?.Invoke(null);

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (_start is not null) Reset(); // the drag was interrupted (Alt+Tab, another window)
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_document is null || _start is not { } start) return;
        Update(ToImage(e));
        var shape = _preview;
        var area = _area;
        var points = _points;
        Reset();
        ReleaseMouseCapture();

        switch (_tool)
        {
            case EditorTool.Blur when area is { } r && ToPixels(r) is { Width: >= 2, Height: >= 2 } pixels:
                _document.Add(new PixelateShape(pixels, Pixelation.Create(_document.Image, pixels, (int)(4 + StrokeSize * 2))));
                break;
            case EditorTool.Crop when area is { } r && ToPixels(r) is { Width: >= 4, Height: >= 4 } pixels:
                _document.CropTo(pixels);
                break;
            case EditorTool.Pen or EditorTool.Highlighter when shape is StrokeShape stroke && points is not null:
                _document.Add(stroke with { Points = points.ToArray() });
                break;
            case EditorTool.Line or EditorTool.Arrow when shape is LineShape line && (line.To - line.From).Length >= 2:
                _document.Add(line);
                break;
            case EditorTool.Rectangle when shape is RectangleShape { Bounds: { Width: >= 2 } or { Height: >= 2 } }:
            case EditorTool.Ellipse when shape is EllipseShape { Bounds: { Width: >= 2 } or { Height: >= 2 } }:
                _document.Add(shape);
                break;
        }
    }

    /// <summary>Rebuilds the shape being drawn for the pointer at <paramref name="p"/>. Shift keeps lines at 45° steps and boxes square.</summary>
    void Update(Point p)
    {
        if (_start is not { } start) return;
        bool constrain = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (_tool)
        {
            case EditorTool.Pen or EditorTool.Highlighter:
                if ((p - _points![^1]).Length >= 1) _points.Add(p);
                bool highlighter = _tool == EditorTool.Highlighter;
                _preview = new StrokeShape(_points, Color, highlighter ? StrokeSize * 4 : StrokeSize, highlighter);
                break;
            case EditorTool.Line or EditorTool.Arrow:
                _preview = new LineShape(start, constrain ? SnapAngle(start, p) : p, Color, StrokeSize, _tool == EditorTool.Arrow);
                break;
            case EditorTool.Rectangle:
                _preview = new RectangleShape(Box(start, p, constrain), Color, StrokeSize);
                break;
            case EditorTool.Ellipse:
                _preview = new EllipseShape(Box(start, p, constrain), Color, StrokeSize);
                break;
            case EditorTool.Blur or EditorTool.Crop:
                _area = Box(start, p, constrain);
                break;
        }
        InvalidateVisual();
    }

    /// <summary>The whole image pixels a dragged rectangle touches, inside the current crop.</summary>
    Int32Rect ToPixels(Rect r)
    {
        int left = (int)Math.Floor(r.Left), top = (int)Math.Floor(r.Top);
        int right = (int)Math.Ceiling(r.Right), bottom = (int)Math.Ceiling(r.Bottom);
        return EditorDocument.Intersect(new Int32Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top)), _document!.Crop);
    }

    internal static Rect Box(Point a, Point b, bool square)
    {
        if (square)
        {
            double side = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
            b = new Point(a.X + (b.X < a.X ? -side : side), a.Y + (b.Y < a.Y ? -side : side));
        }
        return new Rect(a, b);
    }

    /// <summary><paramref name="to"/> moved onto the nearest 45° direction from <paramref name="from"/>.</summary>
    internal static Point SnapAngle(Point from, Point to)
    {
        var v = to - from;
        double angle = Math.Round(Math.Atan2(v.Y, v.X) / (Math.PI / 4)) * (Math.PI / 4);
        return from + new Vector(Math.Cos(angle), Math.Sin(angle)) * v.Length;
    }
}
