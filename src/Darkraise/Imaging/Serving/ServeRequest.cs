using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Serving;

/// <summary>One source served as up to 16 outputs by <see cref="ImageServer.Serve"/>.</summary>
public sealed record ServeRequest
{
    /// <summary>The outputs, 1 to 16, encoded and written in this order.</summary>
    public required IReadOnlyList<ServeOutput> Outputs { get; init; }

    /// <summary>The bytes the whole serve may hold at once, at least 1 MiB; 256 MiB by default.</summary>
    public long MemoryBudget { get; init; } = 268_435_456;

    /// <summary>The header caps applied before any pixel buffer exists.</summary>
    public DecodeLimits Limits { get; init; } = DecodeLimits.Default;

    /// <summary>The frames an animated output keeps, frames 0 to n-1; the frames left are reported as dropped.</summary>
    public int MaxOutputFrames { get; init; } = 300;

    /// <summary>The source's file extension, for formats with no signature, or null.</summary>
    public string? ExtensionHint { get; init; }
}
