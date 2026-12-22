namespace Darkraise.Imaging.Codecs.Bmp;

/// <summary>
/// Options for <see cref="BmpCodec"/> encoding. The ICC profile of <see cref="EncoderOptions.Metadata"/> is embedded;
/// the other metadata blocks are not written.
/// </summary>
public sealed record BmpEncoderOptions : EncoderOptions
{
    /// <summary>Creates the default options: <see cref="BmpDepth.Auto"/>, no run-length encoding, median cut, no dithering.</summary>
    public BmpEncoderOptions() { }

    /// <summary>How the pixels are stored.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="BmpDepth"/>.</exception>
    public BmpDepth Depth
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    } = BmpDepth.Auto;

    /// <summary>
    /// Whether the pixel data is run-length encoded. Only <see cref="BmpDepth.Indexed4"/> and
    /// <see cref="BmpDepth.Indexed8"/> have a run-length form; an encode at another depth is refused.
    /// </summary>
    public bool Rle { get; init; }

    /// <summary>The colour quantizer of an indexed depth whose palette cannot hold the image's colours.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="PaletteQuantizer"/>.</exception>
    public PaletteQuantizer Quantizer
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    } = PaletteQuantizer.MedianCut;

    /// <summary>The dithering method of an indexed depth whose palette cannot hold the image's colours.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="PaletteDither"/>.</exception>
    public PaletteDither Dither
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    } = PaletteDither.None;
}
