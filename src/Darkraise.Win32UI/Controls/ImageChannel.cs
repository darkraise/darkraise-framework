namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

/// <summary>Which channels of an image an <see cref="ImageInspector"/> shows.</summary>
public enum ImageChannel
{
    /// <summary>The image as it is.</summary>
    All,

    /// <summary>The red channel as grey.</summary>
    Red,

    /// <summary>The green channel as grey.</summary>
    Green,

    /// <summary>The blue channel as grey.</summary>
    Blue,

    /// <summary>The alpha channel as grey.</summary>
    Alpha,
}

internal static class ImageChannelView
{
    /// <summary>
    /// One channel of premultiplied BGRA8 pixels as opaque grey in a new array, a colour channel not premultiplied;
    /// <see cref="ImageChannel.All"/> returns the given array.
    /// </summary>
    [ThemeExempt("Byte offsets and values of BGRA8 pixels, not sizes or colours of the theme.")]
    public static byte[] Extract(byte[] bgraPremultiplied, ImageChannel channel)
    {
        if (channel == ImageChannel.All)
            return bgraPremultiplied;

        int offset = channel switch
        {
            ImageChannel.Blue => 0,
            ImageChannel.Green => 1,
            ImageChannel.Red => 2,
            _ => 3,
        };
        var shown = new byte[bgraPremultiplied.Length];
        for (int i = 0; i + 3 < bgraPremultiplied.Length; i += 4)
        {
            byte alpha = bgraPremultiplied[i + 3];
            byte grey = offset == 3 ? alpha : Straight(bgraPremultiplied[i + offset], alpha);
            shown[i] = grey;
            shown[i + 1] = grey;
            shown[i + 2] = grey;
            shown[i + 3] = 255;
        }

        return shown;
    }

    /// <summary>A premultiplied channel value without its alpha; 0 where the alpha is 0 and the colour is not known.</summary>
    public static byte Straight(byte premultiplied, byte alpha) =>
        alpha == 0 ? (byte)0 : (byte)Math.Min(255, ((premultiplied * 255) + (alpha / 2)) / alpha);
}
