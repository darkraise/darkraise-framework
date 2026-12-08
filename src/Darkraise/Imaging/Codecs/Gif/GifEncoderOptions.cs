namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>Options for <see cref="GifCodec"/> encoding.</summary>
public sealed record GifEncoderOptions : EncoderOptions
{
    /// <summary>Creates the default options: median cut, no dithering, 256 colours, looping forever, local palettes.</summary>
    public GifEncoderOptions() { }

    /// <summary>The colour quantizer.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="PaletteQuantizer"/>.</exception>
    public PaletteQuantizer Quantizer
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    } = PaletteQuantizer.MedianCut;

    /// <summary>The dithering method.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="PaletteDither"/>.</exception>
    public PaletteDither Dither
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    } = PaletteDither.None;

    /// <summary>The most colours a palette holds, 2 to 256.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 2-256.</exception>
    public int MaxColors
    {
        get;
        init => field = value is >= 2 and <= 256 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    } = 256;

    /// <summary>
    /// How many times an animation plays, 0 for forever (the default). 1 writes no loop extension; a count <c>k</c> of 2
    /// or more writes <c>k - 1</c> repeats.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 0-65,536.</exception>
    public int LoopCount
    {
        get;
        init => field = value is >= 0 and <= 65_536 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    }

    /// <summary>
    /// Whether an animation's frames share one global colour table or each carry their own. <see cref="GifPaletteMode.Local"/>
    /// keeps three canvas-sized copies of 4 bytes per pixel (the previous, current and next frame), because the
    /// caller may reuse a frame's buffer once the next frame is pulled. <see cref="GifPaletteMode.Global"/> needs the
    /// table before the first byte, so it copies every frame (4 bytes per pixel each) before writing anything.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="GifPaletteMode"/>.</exception>
    public GifPaletteMode Palette
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    } = GifPaletteMode.Local;
}
