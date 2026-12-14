namespace Darkraise.Imaging.Resampling;

/// <summary>The reconstruction filter a resize weighs source pixels with.</summary>
public enum ResampleFilter : byte
{
    /// <summary>The nearest source pixel, unfiltered: the pixel under each output pixel's centre.</summary>
    Nearest,

    /// <summary>The triangle filter, one pixel wide on each side: linear interpolation.</summary>
    Bilinear,

    /// <summary>The Keys cubic with a = −0.5 (Catmull-Rom), two pixels wide on each side.</summary>
    Bicubic,

    /// <summary>The Lanczos windowed sinc with three lobes, three pixels wide on each side: the sharpest.</summary>
    Lanczos3,

    /// <summary>The box filter, half a pixel wide on each side: the average of the pixels an output pixel covers.</summary>
    Box,

    /// <summary>The Mitchell-Netravali cubic with B = C = 1/3, two pixels wide on each side: smoother than
    /// <see cref="Bicubic"/>, with less ringing.</summary>
    Mitchell,
}
