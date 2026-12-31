using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;

namespace Darkraise.Imaging.Serving;

/// <summary>One image a serve writes: its destination, format, size and the steps applied on the way.</summary>
public sealed record ServeOutput
{
    /// <summary>The stream the encoded file is written to, only after every output has encoded.</summary>
    public required Stream Destination { get; init; }

    /// <summary>
    /// The id of the format to encode, such as <c>webp</c>, <c>jpeg</c>, <c>png</c>, <c>gif</c> or <c>avif</c>. <c>jxl</c>
    /// is refused while <c>JpegXlCodec</c> is the registry's encoder for it, because no memory budget of it is measured: a
    /// host serves <c>jxl</c> through an encoder of its own added above <see cref="CodecPriority.Default"/>.
    /// </summary>
    public required string FormatId { get; init; }

    /// <summary>The box for <see cref="ResizeMode.Fit"/> and <see cref="ResizeMode.Cover"/>, or the size for <see cref="ResizeMode.Exact"/>.</summary>
    public required SizeI Size { get; init; }

    /// <summary>How <see cref="Size"/> is reached.</summary>
    public ResizeMode Mode { get; init; } = ResizeMode.Fit;

    /// <summary>
    /// Whether <see cref="ResizeMode.Fit"/> and <see cref="ResizeMode.Cover"/> may enlarge the source;
    /// <see cref="ResizeMode.Exact"/> always reaches <see cref="Size"/>.
    /// </summary>
    public bool AllowUpscale { get; init; }

    /// <summary>The resampling filter.</summary>
    public ResampleFilter Filter { get; init; } = ResampleFilter.Lanczos3;

    /// <summary>Whether to resize in linear light, through the sRGB curve, for gray and RGB sources.</summary>
    public bool LinearLight { get; init; }

    /// <summary>
    /// Whether to keep the source's frames; the format's codec needs multi-frame encoding, and ICO and CUR are refused.
    /// A still source gives one frame.
    /// </summary>
    public bool Animate { get; init; }

    /// <summary>
    /// The RGB display profile to convert to and embed, or null for sRGB with no embedded profile.
    /// </summary>
    public ColorProfile? Profile { get; init; }

    /// <summary>The source metadata the output keeps.</summary>
    public MetadataScope Metadata { get; init; } = MetadataScope.None;

    /// <summary>The colour alpha is flattened over for a format that carries none; its own alpha is ignored.</summary>
    public ColorRgba Background { get; init; } = new(255, 255, 255, 255);

    /// <summary>
    /// The format's encoder options, or null for its defaults. Its <see cref="EncoderOptions.Metadata"/> must be null,
    /// since the serve writes the metadata.
    /// </summary>
    public EncoderOptions? Encoder { get; init; }

    /// <summary>The loop count of an animated output, or null for the source's.</summary>
    public int? LoopCount { get; init; }
}
