namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>How the GIF encoder dithers a frame that does not fit its palette exactly.</summary>
public enum GifDither
{
    /// <summary>No dithering: each pixel takes its nearest palette entry.</summary>
    None = 0,

    /// <summary>Floyd-Steinberg error diffusion.</summary>
    FloydSteinberg = 1,

    /// <summary>Ordered (Bayer matrix) dithering.</summary>
    Ordered = 2,
}
