namespace Darkraise.Imaging.Documents;

/// <summary>
/// Non-pixel document facts carried forward across revisions (doc 10).
/// </summary>
public sealed class DocumentMetadata
{
    public static readonly DocumentMetadata Empty = new();

    /// <summary>
    /// The source's EXIF/GPS/XMP blocks, held as a tiny 1×1 image in the source's own container
    /// (owner decision, 2026-08-09: the document carries the BLOCKS, not the source path and not the
    /// whole source file — so an export is unaffected by the original being moved, edited or deleted,
    /// without pinning tens of megabytes per open document). Measured size: ~670 bytes for a JPEG
    /// source, ~250 for a TIFF. Empty when the source carried none, or when its container has no
    /// block grammar (PNG, WebP, BMP, GIF).
    /// </summary>
    public ReadOnlyMemory<byte> MetadataBlocks { get; init; } = ReadOnlyMemory<byte>.Empty;

    /// <summary>
    /// The source's EXIF block, starting at its TIFF byte-order mark. This is what doc 10's
    /// <c>metadata/exif.bin</c> container entry holds, so another tool can read it — unlike
    /// <see cref="MetadataBlocks"/>, which is our own carrier and means nothing outside this engine.
    /// </summary>
    public ReadOnlyMemory<byte> ExifBlock { get; init; } = ReadOnlyMemory<byte>.Empty;

    /// <summary>The source's XMP packet, for doc 10's <c>metadata/xmp.xml</c> entry.</summary>
    public ReadOnlyMemory<byte> XmpBlock { get; init; } = ReadOnlyMemory<byte>.Empty;

    /// <summary>The source's IPTC-IIM datasets, as the codec read them; empty when it carried none.</summary>
    public ReadOnlyMemory<byte> IptcBlock { get; init; } = ReadOnlyMemory<byte>.Empty;

    /// <summary>
    /// The EXIF orientation the decoder baked into the pixels at ingest (doc 10 bake-and-report).
    /// The surface is always upright, so this records what was applied rather than what to apply —
    /// re-applying it would rotate the image a second time. 1 means the source was already upright,
    /// which is also what formats carrying no orientation tag report.
    /// </summary>
    public int ExifOrientation { get; init; } = 1;
}
