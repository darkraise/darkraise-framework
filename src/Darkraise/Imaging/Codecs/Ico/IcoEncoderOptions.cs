namespace Darkraise.Imaging.Codecs.Ico;

/// <summary>
/// Options for <see cref="IcoCodec"/> and <see cref="CurCodec"/> encoding. An icon holds no metadata:
/// <see cref="EncoderOptions.Metadata"/> is not written.
/// </summary>
public record IcoEncoderOptions : EncoderOptions
{
    /// <summary>
    /// Creates the default options: <see cref="IconDepth.Argb32"/> bitmap entries, a PNG entry for a frame with a
    /// side of 256 pixels, median cut, no dithering.
    /// </summary>
    public IcoEncoderOptions() { }

    /// <summary>How the pixels of a bitmap entry are stored.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="IconDepth"/>.</exception>
    public IconDepth Depth
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    } = IconDepth.Argb32;

    /// <summary>
    /// The side, 1 to 256 pixels, from which a frame is written as a PNG entry: a frame whose width or height is at
    /// least this is one. Null writes every frame as a bitmap entry.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1 or above 256.</exception>
    public int? PngThreshold
    {
        get;
        init =>
            field = value is null or (>= 1 and <= 256)
                ? value
                : throw new ArgumentOutOfRangeException(nameof(value), value, "The threshold is 1 to 256 pixels, or null.");
    } = 256;

    /// <summary>The colour quantizer of an indexed depth whose palette cannot hold a frame's colours.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="PaletteQuantizer"/>.</exception>
    public PaletteQuantizer Quantizer
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    } = PaletteQuantizer.MedianCut;

    /// <summary>The dithering method of an indexed depth whose palette cannot hold a frame's colours.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="PaletteDither"/>.</exception>
    public PaletteDither Dither
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    } = PaletteDither.None;
}
