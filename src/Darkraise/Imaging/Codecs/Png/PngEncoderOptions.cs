namespace Darkraise.Imaging.Codecs.Png;

/// <summary>Options for <see cref="PngCodec"/> encoding.</summary>
/// <remarks>
/// <see cref="ColorType"/> and <see cref="BitDepth"/> force the form the image is written in. The depth must be legal for
/// the colour type (gray 1, 2, 4, 8 or 16; RGB 8 or 16; palette 1, 2, 4 or 8; gray-alpha 8 or 16; RGBA 8 or 16) and not
/// above the input's sample depth, and the form must hold every pixel exactly; otherwise encoding throws
/// <see cref="ArgumentException"/> before writing anything. With only one of the two set, the encoder takes the form of
/// that type or depth with the fewest bits per pixel that holds the image. With neither set, the image is written in the
/// input's own form.
/// </remarks>
public sealed record PngEncoderOptions : EncoderOptions
{
    /// <summary>Creates options that write the input's own form, sequentially, with no metadata.</summary>
    public PngEncoderOptions() { }

    /// <summary>The colour type to write, or null to leave it to the encoder.</summary>
    public PngColorType? ColorType { get; init; }

    /// <summary>The bit depth to write, or null to leave it to the encoder.</summary>
    public int? BitDepth { get; init; }

    /// <summary>Whether to write the image Adam7-interlaced.</summary>
    public bool Interlace { get; init; }

    /// <summary>How many times an animation plays; 0, the default, plays it forever.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value set is negative.</exception>
    public int LoopCount
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            field = value;
        }
    }
}
