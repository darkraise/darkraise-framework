namespace Darkraise.Imaging.Codecs.Bmp;

/// <summary>How a BMP encode stores its pixels.</summary>
public enum BmpDepth
{
    /// <summary><see cref="Rgb24"/> for an image with no pixel of alpha below 255, <see cref="Argb32"/> otherwise.</summary>
    Auto = 0,

    /// <summary>One bit per pixel and a palette of at most 2 colours; alpha is dropped.</summary>
    Indexed1 = 1,

    /// <summary>Four bits per pixel and a palette of at most 16 colours; alpha is dropped.</summary>
    Indexed4 = 2,

    /// <summary>Eight bits per pixel and a palette of at most 256 colours; alpha is dropped.</summary>
    Indexed8 = 3,

    /// <summary>Sixteen bits per pixel, the top five bits of each channel; alpha is dropped.</summary>
    Rgb555 = 4,

    /// <summary>Sixteen bits per pixel, the top five bits of red and blue and the top six of green; alpha is dropped.</summary>
    Rgb565 = 5,

    /// <summary>Twenty-four bits per pixel; alpha is dropped.</summary>
    Rgb24 = 6,

    /// <summary>Thirty-two bits per pixel with straight alpha.</summary>
    Argb32 = 7,
}
