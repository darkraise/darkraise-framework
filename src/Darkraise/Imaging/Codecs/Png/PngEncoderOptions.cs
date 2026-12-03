namespace Darkraise.Imaging.Codecs.Png;

/// <summary>Options for <see cref="PngCodec"/> encoding.</summary>
/// <remarks>
/// <see cref="ColorType"/> and <see cref="BitDepth"/> force the form the image is written in. The depth must be legal for
/// the colour type (gray 1, 2, 4, 8 or 16; RGB 8 or 16; palette 1, 2, 4 or 8; gray-alpha 8 or 16; RGBA 8 or 16) and not
/// above the input's sample depth, and the form must hold every pixel exactly; otherwise encoding throws
/// <see cref="ArgumentException"/> before writing anything. With either or both left null, the encoder reads every pixel
/// and takes the form, of that type or depth when one is set, with the fewest bits per pixel that holds the image exactly
/// (ties go to gray, then palette, RGB, gray-alpha and RGBA), so the default writes the smallest lossless form.
/// <para>
/// Several frames write an APNG: every frame must have frame 0's size and pixel format, and the form is chosen over
/// every frame. Each frame's delay is written in whole milliseconds, truncated, or in whole seconds past 65,535 ms; a
/// negative delay or one over 65,535 seconds throws <see cref="ArgumentException"/>. A multi-frame encode, or one whose
/// frames do not report their count (neither an <see cref="ICollection{T}"/> nor an
/// <see cref="IReadOnlyCollection{T}"/>), copies every frame before writing, so it holds the sum of the frames' sizes in
/// memory. Frames that report a count of 1 are encoded in place with no copy; if they then hold a second frame,
/// encoding throws <see cref="ArgumentException"/> after the still image was written.
/// </para>
/// </remarks>
public sealed record PngEncoderOptions : EncoderOptions
{
    /// <summary>Creates options that write the smallest lossless form, sequentially, with no metadata.</summary>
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
