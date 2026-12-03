namespace Darkraise.Imaging.Codecs.Png;

/// <summary>A PNG colour type, as stored in the IHDR chunk.</summary>
public enum PngColorType : byte
{
    /// <summary>Grayscale samples.</summary>
    Gray = 0,

    /// <summary>Red, green and blue samples.</summary>
    Rgb = 2,

    /// <summary>Palette indices.</summary>
    Palette = 3,

    /// <summary>Grayscale and alpha samples.</summary>
    GrayAlpha = 4,

    /// <summary>Red, green, blue and alpha samples.</summary>
    Rgba = 6,
}
