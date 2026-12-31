namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Automation.Os;

/// <summary>Pictures for <see cref="MenuItem.CustomIcon"/>, and for any other <see cref="CustomIconPainter"/> slot.</summary>
public static class MenuImage
{
    /// <summary>
    /// A painter that draws a copy of a native icon (HICON) in its own colours, or null when <paramref name="hIcon"/>
    /// is zero or not a live icon, so the item falls back to its <see cref="MenuItem.Icon"/>. The icon is fitted into
    /// the slot, at any DPI. The foreground colour is not used, so in a disabled row the picture looks as in an
    /// enabled one.
    /// </summary>
    /// <remarks>
    /// <para>The pixels are copied before this returns and the handle stays the caller's: destroy the icon (dispose the
    /// <see cref="Automation.Os.Icon"/>) right after the call. Call it on any thread.</para>
    /// <para>The painter holds only memory and needs no disposal. It may be shared by items and windows and kept as long
    /// as wanted: each window makes its own device copy when it first paints the picture and releases it when it
    /// closes or loses its device.</para>
    /// <para>Where a masked icon would invert the screen under it, the picture is transparent.</para>
    /// </remarks>
    public static CustomIconPainter? FromIconHandle(nint hIcon)
    {
        return IconPixels.Read(hIcon) is var (pixels, width, height) ? Painter(pixels, width, height) : null;
    }

    /// <summary>A painter that draws a picture of the caller's, fitted into the slot at any DPI, as <see cref="FromIconHandle"/> does.</summary>
    /// <param name="bgraPremultiplied">The pixels, four bytes each; kept, so they are not to change.</param>
    /// <param name="width">Pixels across.</param>
    /// <param name="height">Pixels down.</param>
    public static CustomIconPainter FromPixels(byte[] bgraPremultiplied, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(bgraPremultiplied);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (bgraPremultiplied.Length != (long)width * height * 4)
            throw new ArgumentException("The pixels are not width x height of four bytes.", nameof(bgraPremultiplied));
        return Painter(bgraPremultiplied, width, height);
    }

    private static CustomIconPainter Painter(byte[] source, int sourceWidth, int sourceHeight)
    {
        // The icon, then halves of it. The drawing context samples four pixels per output pixel, so shrinking by more
        // than two would skip some; the painter starts from the smallest copy that still covers the slot.
        List<(byte[] Bgra, int Width, int Height)> copies = [(source, sourceWidth, sourceHeight)];
        while (copies[^1] is var (pixels, width, height) && width > 1 && height > 1 && width % 2 == 0 && height % 2 == 0)
            copies.Add((Halve(pixels, width, height), width / 2, height / 2));

        return (ctx, x, y, size, _) =>
        {
            float pixelSize = size * ctx.PixelScale;
            int covering = copies.FindLastIndex(copy => Math.Max(copy.Width, copy.Height) >= pixelSize);
            var (pixels, width, height) = copies[Math.Max(covering, 0)]; // an icon smaller than the slot is enlarged
            float scale = size / Math.Max(width, height);
            float w = width * scale;
            float h = height * scale;
            // Not an ImageSource: that belongs to the first window that paints it, and every opening of a menu is a new
            // one. DrawImageData keeps one upload per window, for as long as that window lives.
            ctx.DrawImageData(pixels, width, height, x + (size - w) / 2f, y + (size - h) / 2f, w, h);
        };
    }

    // Each output pixel is the mean of the four under it, which premultiplied pixels allow channel by channel.
    private static byte[] Halve(byte[] pixels, int width, int height)
    {
        int stride = width * 4;
        var half = new byte[pixels.Length / 4];
        int to = 0;
        for (int y = 0; y < height; y += 2)
        for (int x = 0; x < stride; x += 8)
        for (int c = 0; c < 4; c++)
        {
            int from = y * stride + x + c;
            half[to++] = (byte)((pixels[from] + pixels[from + 4] + pixels[from + stride] + pixels[from + stride + 4] + 2) / 4);
        }
        return half;
    }
}
