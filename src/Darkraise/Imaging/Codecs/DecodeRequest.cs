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

    /// <summary>The limits the decode enforces.</summary>
    public DecodeLimits Limits { get; init; } = DecodeLimits.Default;
}
