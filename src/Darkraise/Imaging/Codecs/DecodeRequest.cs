using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs;

/// <summary>What <see cref="IImageCodec.Decode"/> decodes.</summary>
public sealed record DecodeRequest
{
    /// <summary>Creates a request for the whole of frame 0 under <see cref="DecodeLimits.Default"/>.</summary>
    public DecodeRequest() { }

    /// <summary>The frame index.</summary>
    public int Frame { get; init; }

    /// <summary>The region, in stored pixel coordinates, the caller needs, or null for the whole image.</summary>
    public RectI? Region { get; init; }

    /// <summary>
    /// The size the caller needs at least, in stored pixel coordinates (before orientation), or null for the stored size.
    /// </summary>
    /// <remarks>
    /// A codec that decodes at reduced scales picks the largest denominator <c>d</c> it supports for which
    /// <c>ceil(W / d)</c> is at least the width and <c>ceil(H / d)</c> at least the height, and decodes at that scale:
    /// <see cref="ImageHeader.Size"/> and <see cref="ImageHeader.Extent"/> then describe the scaled image, while the
    /// returned <see cref="ImageInfo"/> still reports the stored size. A codec that cannot scale ignores it, and so does a
    /// lossless JPEG file. A caller working in display space swaps the axes for EXIF orientations 5-8. A request cannot
    /// carry both this and <see cref="Region"/>: every codec here, and <see cref="CodecRegistry"/> for any codec, refuses one
    /// that does with an <see cref="ArgumentException"/>, also a codec that cannot scale.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The width or the height is below 1.</exception>
    public SizeI? TargetSize
    {
        get => _targetSize;
        init
        {
            if (value is { } size && (size.Width < 1 || size.Height < 1))
                throw new ArgumentOutOfRangeException(nameof(value), size, "The target width and height must be at least 1.");
            _targetSize = value;
        }
    }

    private readonly SizeI? _targetSize;

    /// <summary>
    /// Whether the codec adds the film grain or noise its format signals for synthesis after decoding (AV1 film grain);
    /// false gives the image without it. A format with no such synthesis ignores it.
    /// </summary>
    public bool ApplyFilmGrain { get; init; } = true;

    /// <summary>The limits the decode enforces.</summary>
    public DecodeLimits Limits { get; init; } = DecodeLimits.Default;

    internal void RefuseRegionWithTargetSize()
    {
        if (Region is not null && TargetSize is not null)
            throw new ArgumentException($"A request cannot carry both {nameof(Region)} and {nameof(TargetSize)}.", "request");
    }
}
