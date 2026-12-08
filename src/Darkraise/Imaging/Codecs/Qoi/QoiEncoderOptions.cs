namespace Darkraise.Imaging.Codecs.Qoi;

/// <summary>Options for <see cref="QoiCodec"/> encoding. A QOI holds no metadata block, so none is written.</summary>
public sealed record QoiEncoderOptions : EncoderOptions
{
    /// <summary>Creates the default options: the colourspace byte 0, sRGB colours with a linear alpha.</summary>
    public QoiEncoderOptions() { }

    /// <summary>
    /// Whether the header's colourspace byte is 1, which says every channel is linear, and not 0, which says the
    /// colours are sRGB and the alpha linear. The byte describes the pixels and changes none of them.
    /// </summary>
    public bool LinearColorspace { get; init; }
}
