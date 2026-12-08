namespace Darkraise.Imaging.Codecs.Pnm;

/// <summary>Options for <see cref="PnmCodec"/> encoding. No Netpbm format holds a metadata block, so none is written.</summary>
public sealed record PnmEncoderOptions : EncoderOptions
{
    /// <summary>Creates the default options: <see cref="PnmFormat.Auto"/>, in the raw form.</summary>
    public PnmEncoderOptions() { }

    /// <summary>The format written. A format takes only the frames its documentation names.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="PnmFormat"/>.</exception>
    public PnmFormat Format
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, null);
    } = PnmFormat.Auto;

    /// <summary>
    /// Whether a <see cref="PnmFormat.Pbm"/>, <see cref="PnmFormat.Pgm"/> or <see cref="PnmFormat.Ppm"/> is written
    /// in its plain form (<c>P1</c> to <c>P3</c>): decimal text in lines of at most 70 characters, each image row
    /// starting a line. The default writes the raw form (<c>P4</c> to <c>P6</c>). An encode that would write a
    /// <see cref="PnmFormat.Pam"/> or a <see cref="PnmFormat.Pfm"/> with this set is refused.
    /// </summary>
    public bool Plain { get; init; }
}
