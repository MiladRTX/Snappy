using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snappy.Editor;

namespace Snappy.Tests;

public class EditorTests
{
    /// <summary>A w x h image whose pixels encode their own coordinates: blue = x, green = y, red = 200.</summary>
    static BitmapSource Image(int w, int h)
    {
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = (y * w + x) * 4;
            pixels[i] = (byte)x;
            pixels[i + 1] = (byte)y;
            pixels[i + 2] = 200;
        }
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, w * 4);
        image.Freeze();
        return image;
    }

    static byte[] Pixels(BitmapSource image)
    {
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(pixels, image.PixelWidth * 4, 0);
        return pixels;
    }

    [Fact]
    public void An_untouched_capture_renders_pixel_for_pixel()
    {
        var document = new EditorDocument(Image(40, 30));

        var result = document.Render();

        Assert.Equal(40, result.PixelWidth);
        Assert.Equal(30, result.PixelHeight);
        var pixels = Pixels(result);
        for (int y = 0; y < 30; y++)
        for (int x = 0; x < 40; x++)
        {
            int i = (y * 40 + x) * 4;
            Assert.Equal((x, y, 200), (pixels[i], pixels[i + 1], pixels[i + 2]));
        }
    }

    [Fact]
    public void Cropping_keeps_exactly_the_chosen_pixels()
    {
        var document = new EditorDocument(Image(40, 30));

        document.CropTo(new Int32Rect(10, 5, 20, 10));

        var result = document.Render();
        Assert.Equal((20, 10), (result.PixelWidth, result.PixelHeight));
        var pixels = Pixels(result);
        Assert.Equal((10, 5), (pixels[0], pixels[1]));                 // top-left is image pixel (10, 5)
        int last = (9 * 20 + 19) * 4;
        Assert.Equal((29, 14), (pixels[last], pixels[last + 1]));      // bottom-right is (29, 14)
    }

    [Fact]
    public void A_second_crop_is_measured_in_image_pixels_and_stays_inside_the_first()
    {
        var document = new EditorDocument(Image(40, 30));
        document.CropTo(new Int32Rect(10, 5, 20, 10));

        document.CropTo(new Int32Rect(0, 0, 15, 30)); // only x 10..15 overlaps the first crop

        Assert.Equal(new Int32Rect(10, 5, 5, 10), document.Crop);
    }

    [Fact]
    public void Drawing_changes_pixels_and_undo_restores_them()
    {
        var document = new EditorDocument(Image(40, 30));
        var green = Color.FromRgb(0, 255, 0);

        document.Add(new RectangleShape(new Rect(10, 10, 10, 10), green, 4));
        Assert.Equal(green, document.PixelAt(10, 15));          // on the rectangle's left edge
        Assert.Equal(Color.FromRgb(200, 15, 15), document.PixelAt(15, 15)); // its inside is untouched

        document.Undo();
        Assert.Equal(Color.FromRgb(200, 15, 10), document.PixelAt(10, 15));
        Assert.False(document.CanUndo);
        Assert.True(document.CanRedo);

        document.Redo();
        Assert.Equal(green, document.PixelAt(10, 15));
    }

    [Fact]
    public void A_new_edit_after_undo_drops_the_redo_steps()
    {
        var document = new EditorDocument(Image(40, 30));
        document.Add(new LineShape(new Point(0, 0), new Point(10, 10), Colors.Red, 2, Arrow: false));
        document.Undo();

        document.CropTo(new Int32Rect(0, 0, 10, 10));

        Assert.False(document.CanRedo);
        Assert.Empty(document.Shapes);
    }

    [Fact]
    public void Modified_tracks_the_last_save_through_undo_and_redo()
    {
        var document = new EditorDocument(Image(40, 30));
        Assert.False(document.IsModified);

        document.Add(new EllipseShape(new Rect(5, 5, 10, 10), Colors.Red, 2));
        Assert.True(document.IsModified);

        document.MarkSaved();
        Assert.False(document.IsModified);

        document.Undo();
        Assert.True(document.IsModified); // differs from what was saved
        document.Redo();
        Assert.False(document.IsModified);
    }

    [Fact]
    public void Pixels_outside_the_crop_have_no_color()
    {
        var document = new EditorDocument(Image(40, 30));
        document.CropTo(new Int32Rect(10, 5, 20, 10));

        Assert.Null(document.PixelAt(9, 5));
        Assert.Equal(Color.FromRgb(200, 5, 10), document.PixelAt(10, 5));
    }

    [Fact]
    public void Pixelating_replaces_each_block_with_its_average()
    {
        // 4 x 2: left block is 10 and 30 (average 20), right block is all 100.
        byte[] pixels =
        [
            10, 10, 10, 0,  30, 30, 30, 0,  100, 100, 100, 0,  100, 100, 100, 0,
            30, 30, 30, 0,  10, 10, 10, 0,  100, 100, 100, 0,  100, 100, 100, 0,
        ];

        Pixelation.Pixelate(pixels, width: 4, height: 2, block: 2);

        for (int i = 0; i < 8; i++)
        {
            byte expected = i % 4 < 2 ? (byte)20 : (byte)100;
            Assert.Equal(expected, pixels[i * 4]);
            Assert.Equal(255, pixels[i * 4 + 3]);
        }
    }

    [Fact]
    public void A_pixelated_area_hides_the_detail_under_it_only()
    {
        var image = Image(40, 30);
        var document = new EditorDocument(image);
        var area = new Int32Rect(8, 8, 16, 16);

        document.Add(new PixelateShape(area, Pixelation.Create(image, area, block: 8)));

        // Inside, a whole 8 px block has one color; outside, pixels still differ.
        Assert.Equal(document.PixelAt(8, 8), document.PixelAt(15, 15));
        Assert.NotEqual(document.PixelAt(0, 0), document.PixelAt(7, 7));
        Assert.Equal(Color.FromRgb(200, 0, 0), document.PixelAt(0, 0));
    }

    [Theory]
    [InlineData("#EF4444", 0xEF, 0x44, 0x44)]
    [InlineData("ef4444", 0xEF, 0x44, 0x44)]
    [InlineData(" #0aF ", 0x00, 0xAA, 0xFF)]
    public void Hex_colors_parse(string text, byte r, byte g, byte b)
    {
        Assert.True(HexColor.TryParse(text, out var color));
        Assert.Equal(Color.FromRgb(r, g, b), color);
        Assert.Equal(7, HexColor.Format(color).Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("#12")]
    [InlineData("#GGGGGG")]
    [InlineData("#1234567")]
    [InlineData(null)]
    public void Things_that_are_not_hex_colors_are_refused(string? text) => Assert.False(HexColor.TryParse(text, out _));

    [Fact]
    public void Shift_snaps_lines_to_45_degrees_and_boxes_to_squares()
    {
        var snapped = EditorCanvas.SnapAngle(new Point(0, 0), new Point(100, 8));
        Assert.Equal(0, snapped.Y, 6);
        Assert.True(snapped.X > 99);

        var diagonal = EditorCanvas.SnapAngle(new Point(0, 0), new Point(50, 60));
        Assert.Equal(diagonal.X, diagonal.Y, 6);

        Assert.Equal(new Rect(-30, 0, 30, 30), EditorCanvas.Box(new Point(0, 0), new Point(-30, 10), square: true));
    }

    [Theory]
    [InlineData(0xEF, 0x44, 0x44)]
    [InlineData(0x22, 0xC5, 0x5E)]
    [InlineData(0x3B, 0x82, 0xF6)]
    [InlineData(0xFF, 0xFF, 0xFF)]
    [InlineData(0x00, 0x00, 0x00)]
    [InlineData(0x80, 0x80, 0x80)]
    [InlineData(0x09, 0x09, 0x0B)]
    public void Colors_survive_the_trip_through_the_palette(byte r, byte g, byte b)
    {
        var color = Color.FromRgb(r, g, b);

        Assert.Equal(color, Hsv.From(color).ToColor());
    }

    [Fact]
    public void Palette_positions_mean_what_they_show()
    {
        Assert.Equal(Colors.Red, new Hsv(0, 1, 1).ToColor());
        Assert.Equal(Color.FromRgb(0, 255, 0), new Hsv(120, 1, 1).ToColor());
        Assert.Equal(Colors.Blue, new Hsv(240, 1, 1).ToColor());
        Assert.Equal(Colors.White, new Hsv(200, 0, 1).ToColor()); // top-left of the square
        Assert.Equal(Colors.Black, new Hsv(200, 1, 0).ToColor()); // bottom edge
        Assert.Equal(120, Hsv.From(Color.FromRgb(0, 128, 0)).Hue, 6);
    }

    [Fact]
    public void The_saved_png_holds_exactly_the_edited_pixels()
    {
        var document = new EditorDocument(Image(40, 30));
        document.Add(new RectangleShape(new Rect(10, 10, 10, 10), Color.FromRgb(0, 255, 0), 4));
        document.CropTo(new Int32Rect(4, 4, 30, 20));
        var rendered = document.Render();

        var png = Snappy.Output.CaptureOutput.EncodePng(rendered);
        var decoded = new PngBitmapDecoder(new System.IO.MemoryStream(png), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];

        Assert.Equal((30, 20), (decoded.PixelWidth, decoded.PixelHeight));
        Assert.Equal(Pixels(rendered), Pixels(new FormatConvertedBitmap(decoded, PixelFormats.Pbgra32, null, 0)));
    }
}
