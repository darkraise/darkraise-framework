using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs;

/// <summary>What <see cref="IImageCodec.Identify"/> and <see cref="IImageCodec.Decode"/> report about an image.</summary>
public sealed record ImageInfo
{
    /// <summary>Creates an empty description, filled in with an object initializer.</summary>
    public ImageInfo() { }

    /// <summary>The id of the format the image is stored in.</summary>
    public required string FormatId { get; init; }

    /// <summary>The stored width in pixels, before orientation.</summary>
    public required int Width { get; init; }

    /// <summary>The stored height in pixels, before orientation.</summary>
    public required int Height { get; init; }

    /// <summary>The format the codec decodes to without conversion.</summary>
    public required PixelFormat PixelFormat { get; init; }

    /// <summary>
    /// The bit depth of one sample in the source, for a palette image the index depth; it may differ from
    /// <see cref="PixelFormat"/>'s.
    /// </summary>
    public required int BitsPerSample { get; init; }

    /// <summary>The number of frames, or null when only a full scan could tell.</summary>
    public int? FrameCount { get; init; }

    /// <summary>The loop count and frame delays of an animated image, or null for a still image or when not known.</summary>
    public AnimationInfo? Animation { get; init; }

    /// <summary>The EXIF orientation, 1-8.</summary>
    public int Orientation { get; init; } = 1;

    /// <summary>
    /// The colour description the file states as ITU-T H.273 code points, or null when it states none; reported only,
    /// never applied to the pixels. A file may carry both this and <see cref="IccProfile"/>.
    /// </summary>
    public CicpColour? Cicp { get; init; }

    /// <summary>The ICC profile, or null.</summary>
    public byte[]? IccProfile { get; init; }

    /// <summary>The raw EXIF block, starting at its byte-order mark, or null.</summary>
    public byte[]? Exif { get; init; }

    /// <summary>The raw XMP packet, or null.</summary>
    public byte[]? Xmp { get; init; }

    /// <summary>The raw IPTC-IIM block, or null.</summary>
    public byte[]? Iptc { get; init; }

    /// <summary>The recoveries the decode made, in the order made; <see cref="IImageCodec.Identify"/> returns none.</summary>
    public IReadOnlyList<DecodeWarning> Warnings { get; init; } = [];
}
