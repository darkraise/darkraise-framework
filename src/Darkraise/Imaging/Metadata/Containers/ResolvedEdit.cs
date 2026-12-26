namespace Darkraise.Imaging.Metadata.Containers;

internal enum BlockAction
{
    Keep,
    Remove,
    Replace,
}

// What a write does to one block kind; Value is the new block for Replace.
internal readonly record struct BlockChange<T>(BlockAction Action, T? Value)
    where T : class;

// A MetadataEdit resolved against a scan: one change per block kind, the kinds replaced although unreadable, the
// typed properties no block of the target could hold, and the kinds whose typed values went to another kind instead.
// RemovedPointers holds the tags, of the Exif and the GPS pointer, whose directories an operation removes or removes an
// entry of, whether the read found them or not.
internal sealed record ResolvedEdit(
    BlockChange<ExifData> Exif,
    BlockChange<XmpPacket> Xmp,
    BlockChange<IptcData> Iptc,
    BlockChange<byte[]> Icc,
    BlockChange<byte[]> Thumbnail,
    MetadataKinds Replaced,
    IReadOnlyList<string> Unplaced,
    MetadataKinds Mapped = MetadataKinds.None,
    IReadOnlySet<ushort>? RemovedPointers = null
);
