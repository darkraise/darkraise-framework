namespace Darkraise.Imaging.Metadata;

/// <summary>How a metadata read treats limits and malformed blocks.</summary>
public sealed record MetadataReadOptions
{
    /// <summary>The options a read uses when given none: default limits, lenient.</summary>
    public static MetadataReadOptions Default { get; } = new();

    /// <summary>The limits the read honours before allocating.</summary>
    public MetadataLimits Limits { get; init; } = MetadataLimits.Default;

    /// <summary>
    /// When <see langword="true"/>, a block that fails to parse or passes a per-block cap throws instead of becoming a
    /// <see cref="MetadataWarning"/>.
    /// </summary>
    public bool Strict { get; init; }
}
