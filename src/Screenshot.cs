using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class Screenshot
{
    const int Shrink = 4, Passes = 3;
    const int NearBlur = 2, FarBlur = 5;    // blur strength beside the wheel, and out at the edges

    /// Copies one monitor, plus a lightly and a heavily blurred version made from a small copy.
    public static (BitmapSource Sharp, BitmapSource Near, BitmapSource Far) Take(Native.Rect r)
    {
        int w = r.Right - r.Left, h = r.Bottom - r.Top, sw = w / Shrink, sh = h / Shrink;
        nint screen = Native.GetDC(0), a = Native.CreateCompatibleDC(screen), b = Native.CreateCompatibleDC(screen);
        nint full = Native.CreateCompatibleBitmap(screen, w, h), small = Native.CreateCompatibleBitmap(screen, sw, sh);
        nint oldA = Native.SelectObject(a, full), oldB = Native.SelectObject(b, small);
        try
        {
            Native.BitBlt(a, 0, 0, w, h, screen, r.Left, r.Top, 0x00CC0020);
            Native.SetStretchBltMode(b, 4);
            Native.StretchBlt(b, 0, 0, sw, sh, a, 0, 0, w, h, 0x00CC0020);
            Native.SelectObject(a, oldA);
            Native.SelectObject(b, oldB);
            var shrunk = Wrap(small);
            return (Wrap(full), Blur(shrunk, NearBlur), Blur(shrunk, FarBlur));
        }
        finally
        {
            Native.DeleteObject(full); Native.DeleteObject(small);
            Native.DeleteDC(a); Native.DeleteDC(b); Native.ReleaseDC(0, screen);
        }
    }

    static BitmapSource Wrap(nint bitmap)
    {
        var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        var copy = new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0);
        copy.Freeze();
        return copy;
    }

    static BitmapSource Blur(BitmapSource source, int radius)
    {
        int w = source.PixelWidth, h = source.PixelHeight;
        byte[] from = new byte[w * h * 4], to = new byte[from.Length];
        source.CopyPixels(from, w * 4, 0);
        for (int i = 0; i < Passes; i++)
        {
            Pass(from, to, w, h, 4, w * 4, radius);
            Pass(to, from, h, w, w * 4, 4, radius);
        }
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, from, w * 4);
        result.Freeze();
        return result;
    }

    static void Pass(byte[] from, byte[] to, int length, int lines, int step, int lineStep, int radius)
    {
        for (int line = 0; line < lines; line++)
            for (int c = 0; c < 3; c++)
            {
                int start = line * lineStep + c, sum = 0;
                for (int k = -radius; k <= radius; k++) sum += from[start + Math.Clamp(k, 0, length - 1) * step];
                for (int i = 0; i < length; i++)
                {
                    to[start + i * step] = (byte)(sum / (2 * radius + 1));
                    sum += from[start + Math.Min(i + radius + 1, length - 1) * step] - from[start + Math.Max(i - radius, 0) * step];
                }
            }
    }
}
