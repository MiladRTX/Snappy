using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Snappy.Editor;

/// <summary>Hides part of an image by replacing it with large blocks of its average color.</summary>
internal static class Pixelation
{
    /// <summary>
    /// Replaces every <paramref name="block"/> x <paramref name="block"/> square of a 4-bytes-per-pixel
    /// buffer with that square's average color. Averages, unlike a blur, can't be sharpened back.
    /// </summary>
    public static void Pixelate(Span<byte> pixels, int width, int height, int block)
    {
        block = Math.Max(2, block);
        for (int top = 0; top < height; top += block)
        for (int left = 0; left < width; left += block)
        {
            int right = Math.Min(left + block, width), bottom = Math.Min(top + block, height);
            long b = 0, g = 0, r = 0;
            for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
            {
                int i = (y * width + x) * 4;
                b += pixels[i];
                g += pixels[i + 1];
                r += pixels[i + 2];
            }
            int count = (right - left) * (bottom - top);
            byte ab = (byte)(b / count), ag = (byte)(g / count), ar = (byte)(r / count);
            for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
            {
                int i = (y * width + x) * 4;
                pixels[i] = ab;
                pixels[i + 1] = ag;
                pixels[i + 2] = ar;
                pixels[i + 3] = 255;
            }
        }
    }

    /// <summary>The pixelated copy of <paramref name="area"/> of <paramref name="source"/>, the same size as the area.</summary>
    public static BitmapSource Create(BitmapSource source, Int32Rect area, int block)
    {
        BitmapSource bgr = source.Format == PixelFormats.Bgr32 || source.Format == PixelFormats.Bgra32 || source.Format == PixelFormats.Pbgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0);
        int stride = area.Width * 4;
        var pixels = new byte[stride * area.Height];
        bgr.CopyPixels(area, pixels, stride, 0);
        Pixelate(pixels, area.Width, area.Height, block);
        var result = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        result.Freeze();
        return result;
    }
}
