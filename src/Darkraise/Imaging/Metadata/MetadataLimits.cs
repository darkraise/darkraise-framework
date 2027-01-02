using Darkraise.IO;

namespace Darkraise.Imaging.Metadata;

/// <summary>
/// The sizes a metadata read or rewrite refuses with <see cref="LimitExceededException"/> before allocating for
/// them. A per-block cap passed in a lenient read drops that block with a warning; a structural cap always throws.
/// </summary>
public sealed record MetadataLimits
{
    /// <summary>Creates limits with every default value.</summary>
    public MetadataLimits() { }

    /// <summary>The limits a read or rewrite uses when given none.</summary>
    public static MetadataLimits Default { get; } = new();

    /// <summary>
    /// The largest single metadata block (one EXIF, XMP, IPTC or ICC block), in bytes. A JPEG XL ICC profile is
    /// entropy-coded: its encoded size and its code's tables must each fit under this limit too, and the tables of a
    /// profile of a few kilobytes take up to about five times its size, so a limit of a few kilobytes can refuse a profile
    /// smaller than the limit.
    /// </summary>
    public long MaxBlockBytes { get; init; } = 16_777_216;

    /// <summary>The most metadata bytes read from one file, every block together.</summary>
    public long MaxTotalBytes { get; init; } = 67_108_864;

    /// <summary>The most image file directories in one EXIF or TIFF structure.</summary>
    public int MaxIfds { get; init; } = 256;

    /// <summary>The most entries in one image file directory.</summary>
    public int MaxEntriesPerIfd { get; init; } = 4_096;

    /// <summary>The deepest nesting of directories, boxes or embedded structures.</summary>
    public int MaxNestingDepth { get; init; } = 8;

    /// <summary>The most elements in one XMP packet, and separately the most attributes.</summary>
    public int MaxXmpElements { get; init; } = 100_000;

    /// <summary>The deepest element nesting in one XMP packet.</summary>
    public int MaxXmpDepth { get; init; } = 64;

    /// <summary>The most IPTC-IIM data sets in one block.</summary>
    public int MaxIptcDataSets { get; init; } = 10_000;

    /// <summary>The most ISO-BMFF or JPEG XL boxes walked in one file.</summary>
    public int MaxBoxes { get; init; } = 100_000;

    /// <summary>The most items in one HEIF <c>meta</c> box, and the most pictures an edit searches behind the first of a JPEG.</summary>
    public int MaxItems { get; init; } = 10_000;

    /// <summary>The largest EXIF value loaded with its directory; a larger one is read from the source on demand.</summary>
    public int MaxLoadedValueBytes { get; init; } = 1_048_576;
}
