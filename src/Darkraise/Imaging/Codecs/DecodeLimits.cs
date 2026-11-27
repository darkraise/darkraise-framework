namespace Darkraise.Imaging.Codecs;

/// <summary>The sizes a decode refuses with <see cref="ImageLimitExceededException"/> before allocating for them.</summary>
public sealed record DecodeLimits
{
    /// <summary>Creates limits with every default value.</summary>
    public DecodeLimits() { }

    /// <summary>The limits a decode uses when given none.</summary>
    public static DecodeLimits Default { get; } = new();

    /// <summary>The widest image, in pixels.</summary>
    public int MaxWidth { get; init; } = 65_535;

    /// <summary>The tallest image, in pixels.</summary>
    public int MaxHeight { get; init; } = 65_535;

    /// <summary>The most pixels in one image.</summary>
    public long MaxPixels { get; init; } = 268_435_456;

    /// <summary>The most frames in one file.</summary>
    public int MaxFrames { get; init; } = 10_000;

    /// <summary>The most bytes a decode may decompress.</summary>
    public long MaxDecompressedBytes { get; init; } = 2_147_483_648;

    /// <summary>The deepest nesting of containers or structures.</summary>
    public int MaxNestingDepth { get; init; } = 64;

    /// <summary>The largest input, in bytes.</summary>
    public long MaxInputBytes { get; init; } = 2_147_483_648;

    /// <summary>Refuses an image whose declared size passes <see cref="MaxWidth"/>, <see cref="MaxHeight"/> or <see cref="MaxPixels"/>.</summary>
    /// <param name="width">The declared width.</param>
    /// <param name="height">The declared height.</param>
    /// <exception cref="ImageLimitExceededException">A limit is passed.</exception>
    public void CheckImage(int width, int height)
    {
        if (width > MaxWidth)
        {
            throw new ImageLimitExceededException($"The image is {width} pixels wide; the limit is {MaxWidth}.");
        }

        if (height > MaxHeight)
        {
            throw new ImageLimitExceededException($"The image is {height} pixels tall; the limit is {MaxHeight}.");
        }

        if ((long)width * height > MaxPixels)
        {
            throw new ImageLimitExceededException($"The image has {(long)width * height} pixels; the limit is {MaxPixels}.");
        }
    }
}
