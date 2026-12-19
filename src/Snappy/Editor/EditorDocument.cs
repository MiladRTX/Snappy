using System.Collections.Immutable;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Snappy.Editor;

/// <summary>
/// A capture being edited: the original image, what has been drawn on it and how it is cropped.
/// The original is never changed; every edit is a step that can be undone and redone.
/// </summary>
internal sealed class EditorDocument
{
    sealed record State(ImmutableList<Shape> Shapes, Int32Rect Crop);

    readonly Stack<State> _undo = new();
    readonly Stack<State> _redo = new();
    State _state;
    State _saved;
    BitmapSource? _flattened;

    public EditorDocument(BitmapSource image)
    {
        Image = image;
        _state = _saved = new State([], new Int32Rect(0, 0, image.PixelWidth, image.PixelHeight));
    }

    /// <summary>The untouched capture.</summary>
    public BitmapSource Image { get; }

    /// <summary>The part of the image that is kept, in image pixels.</summary>
    public Int32Rect Crop => _state.Crop;

    public IReadOnlyList<Shape> Shapes => _state.Shapes;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Whether there are edits since the last <see cref="MarkSaved"/>.</summary>
    public bool IsModified => !ReferenceEquals(_state, _saved);

    public event Action? Changed;

    public void Add(Shape shape) => Apply(_state with { Shapes = _state.Shapes.Add(shape) });

    /// <summary>Keeps only <paramref name="area"/> (image pixels); what falls outside the current crop is ignored.</summary>
    public void CropTo(Int32Rect area)
    {
        var kept = Intersect(area, Crop);
        if (kept.Width < 1 || kept.Height < 1 || kept == Crop) return;
        Apply(_state with { Crop = kept });
    }

    public void Undo() => Step(_undo, _redo);

    public void Redo() => Step(_redo, _undo);

    public void MarkSaved()
    {
        _saved = _state;
        Changed?.Invoke();
    }

    /// <summary>Draws the whole edited image in image pixels, uncropped, plus a shape still being drawn.</summary>
    public void Draw(DrawingContext dc, Shape? preview = null)
    {
        dc.DrawImage(Image, new Rect(0, 0, Image.PixelWidth, Image.PixelHeight));
        foreach (var shape in _state.Shapes) shape.Draw(dc);
        preview?.Draw(dc);
    }

    /// <summary>The finished image: cropped, one bitmap pixel per image pixel.</summary>
    public BitmapSource Render()
    {
        var crop = Crop;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor); // the capture's pixels pass through unchanged
        using (var dc = visual.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, crop.Width, crop.Height)));
            dc.PushTransform(new TranslateTransform(-crop.X, -crop.Y));
            Draw(dc);
        }
        var bitmap = new RenderTargetBitmap(crop.Width, crop.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>The edited image's color at an image pixel, or null outside the crop.</summary>
    public Color? PixelAt(int x, int y)
    {
        var crop = Crop;
        if (x < crop.X || y < crop.Y || x >= crop.X + crop.Width || y >= crop.Y + crop.Height) return null;
        _flattened ??= Render();
        var pixel = new byte[4];
        _flattened.CopyPixels(new Int32Rect(x - crop.X, y - crop.Y, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    public static Int32Rect Intersect(Int32Rect a, Int32Rect b)
    {
        int left = Math.Max(a.X, b.X), top = Math.Max(a.Y, b.Y);
        int right = Math.Min(a.X + a.Width, b.X + b.Width), bottom = Math.Min(a.Y + a.Height, b.Y + b.Height);
        return right > left && bottom > top ? new Int32Rect(left, top, right - left, bottom - top) : Int32Rect.Empty;
    }

    void Apply(State next)
    {
        _undo.Push(_state);
        _redo.Clear();
        Set(next);
    }

    void Step(Stack<State> from, Stack<State> to)
    {
        if (from.Count == 0) return;
        to.Push(_state);
        Set(from.Pop());
    }

    void Set(State state)
    {
        _state = state;
        _flattened = null;
        Changed?.Invoke();
    }
}

/// <summary>Colors as people type them: #RRGGBB.</summary>
internal static class HexColor
{
    public static string Format(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    /// <summary>Accepts "#RRGGBB", "RRGGBB", "#RGB" and "RGB", in any case, with spaces around.</summary>
    public static bool TryParse(string? text, out Color color)
    {
        color = default;
        var hex = text?.Trim().TrimStart('#') ?? "";
        if (hex.Length == 3) hex = string.Concat(hex.Select(c => $"{c}{c}"));
        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb)) return false;
        color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return true;
    }
}
