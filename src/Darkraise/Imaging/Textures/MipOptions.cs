namespace Darkraise.Imaging.Textures;

/// <summary>The filter <see cref="MipChain"/> weighs a level's pixels with to make the next one.</summary>
public enum MipFilter
{
    /// <summary>The average of the pixels each output pixel covers: fast, and what most engines use.</summary>
    Box,

    /// <summary>The triangle (tent) filter, one output pixel wide on each side: softer than <see cref="Box"/>.</summary>
    Triangle,

    /// <summary>A Kaiser-windowed sinc, three output pixels wide on each side: the sharpest, with slight ringing.</summary>
    Kaiser,
}

/// <summary>How <see cref="MipChain.Generate"/> builds a mip chain.</summary>
public sealed record MipOptions
{
    /// <summary>Creates the default options, changed with an object initializer.</summary>
    public MipOptions() { }

    /// <summary>The downsampling filter. The default is <see cref="MipFilter.Box"/>.</summary>
    public MipFilter Filter { get; init; } = MipFilter.Box;

    /// <summary>
    /// Whether colour is averaged in linear light: the colour channels, never alpha, are taken as sRGB-encoded, decoded
    /// before the filter and encoded again afterwards. Ignored when <see cref="NormalMap"/> is set. The default is false.
    /// </summary>
    public bool SrgbCorrect { get; init; }

    /// <summary>
    /// Whether each level's alpha is scaled so that the share of pixels passing <see cref="AlphaCutoff"/> stays what it
    /// is in the source, which keeps alpha-tested foliage and hair from thinning out in the distance. The default is false.
    /// </summary>
    public bool PreserveAlphaCoverage { get; init; }

    /// <summary>The alpha test reference, 0 to 1, that <see cref="PreserveAlphaCoverage"/> keeps the coverage of. The default is 0.5.</summary>
    public float AlphaCutoff { get; init; } = 0.5f;

    /// <summary>The most levels to return, the source included; null, the default, goes down to 1x1.</summary>
    public int? MaxLevels { get; init; }

    /// <summary>
    /// Whether the image is a tangent-space normal map: the colour channels are decoded to vectors, filtered, and
    /// renormalised to unit length at every level. The default is false.
    /// </summary>
    public bool NormalMap { get; init; }

    /// <summary>Whether filter taps past an edge read the opposite edge (a tiling texture) and not the edge pixel. The default is false.</summary>
    public bool Wrap { get; init; }
}
