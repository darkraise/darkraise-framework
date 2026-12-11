namespace Darkraise.Imaging.Metadata;

/// <summary>How a metadata rewrite treats limits and blocks it could not read.</summary>
public sealed record MetadataWriteOptions
{
    /// <summary>The options a rewrite uses when given none: default limits, unreadable blocks refused.</summary>
    public static MetadataWriteOptions Default { get; } = new();

    /// <summary>The limits the rewrite honours before allocating.</summary>
    public MetadataLimits Limits { get; init; } = MetadataLimits.Default;

    /// <summary>
    /// When <see langword="true"/>, an edit that touches a block that did not parse replaces that block instead of throwing;
    /// the replaced kinds are reported in the write result.
    /// </summary>
    public bool ReplaceUnreadableBlocks { get; init; }
}
