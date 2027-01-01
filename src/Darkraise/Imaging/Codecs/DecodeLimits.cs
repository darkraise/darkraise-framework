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
    /// <remarks>
    /// <see cref="CodecRegistry"/> refuses a longer source before it asks a codec. A codec called directly does not promise
    /// to: one that reads the file through a window ignores this limit, one that loads the file whole or counts what it
    /// reads holds it to that. Whoever calls a codec without the registry compares <c>IByteSource.Length</c> first.
    /// </remarks>
    public long MaxInputBytes { get; init; } = 2_147_483_648;

    /// <summary>
    /// The most metadata bytes (ICC, EXIF, XMP and IPTC together) a decode holds from one file. Only the blocks the codec
    /// keeps are charged, so a skipped block costs nothing; an ICC profile is charged at its assembled size and IPTC at the
    /// concatenated size of its segments. Going over refuses the file with <see cref="ImageLimitExceededException"/>.
    /// </summary>
    public long MaxMetadataBytes { get; init; } = 16_777_216;

    /// <summary>The most scan headers in one file.</summary>
    public int MaxScans { get; init; } = 1_000;

    /// <summary>
    /// The most items one container file may declare (a HEIF meta box's images, tiles, auxiliary images and metadata
    /// items), whatever the decode reads.
    /// </summary>
    public int MaxItems { get; init; } = 10_000;

    /// <summary>The most auxiliary images (alpha, depth and others) one image may carry.</summary>
    public int MaxAuxiliaryItems { get; init; } = 64;

    /// <summary>
    /// The most bytes of one container item's data, or of one property payload a decode keeps (a coded image's
    /// configuration, an auxiliary type); all item data one decode reads together counts against
    /// <see cref="MaxInputBytes"/>, data read twice counting twice.
    /// </summary>
    public long MaxItemBytes { get; init; } = 268_435_456;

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
