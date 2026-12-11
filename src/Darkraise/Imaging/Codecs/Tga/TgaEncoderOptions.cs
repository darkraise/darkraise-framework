namespace Darkraise.Imaging.Codecs.Tga;

/// <summary>Options for <see cref="TgaCodec"/> encoding. A TGA holds no metadata block, so none is written.</summary>
public sealed record TgaEncoderOptions : EncoderOptions
{
    /// <summary>
    /// Creates the default options: <see cref="TgaKind.Auto"/>, no run-length encoding, the top row first, median cut,
    /// no dithering.
    /// </summary>
    public TgaEncoderOptions() { }

    /// <summary>How the pixels are stored. A kind takes only the frames its documentation names.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="TgaKind"/>.</exception>
    public TgaKind Kind
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    } = TgaKind.Auto;

    /// <summary>
    /// Whether the pixel data is run-length encoded: run and raw packets of at most 128 pixels, none of which crosses
    /// the end of a row. Every kind has a run-length form.
    /// </summary>
    public bool Rle { get; init; }

    /// <summary>Whether the rows are stored bottom row first. The default stores the top row first.</summary>
    public bool BottomUp { get; init; }

    /// <summary>The colour quantizer of <see cref="TgaKind.ColorMapped8"/> for an image of more than 256 colours.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="PaletteQuantizer"/>.</exception>
    public PaletteQuantizer Quantizer
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    } = PaletteQuantizer.MedianCut;

    /// <summary>The dithering method of <see cref="TgaKind.ColorMapped8"/> for an image of more than 256 colours.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="PaletteDither"/>.</exception>
    public PaletteDither Dither
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    } = PaletteDither.None;
}
