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
// entry of, whether the read found them or not. RemovedKinds holds the EXIF, XMP and IPTC blocks an operation removes
// whole and RemovesPosition says that one removes the GPS position; both hold for every picture of the file, where the
// changes are those of the picture the read reports.
internal sealed record ResolvedEdit(
    BlockChange<ExifData> Exif,
    BlockChange<XmpPacket> Xmp,
    BlockChange<IptcData> Iptc,
    BlockChange<byte[]> Icc,
    BlockChange<byte[]> Thumbnail,
    MetadataKinds Replaced,
    IReadOnlyList<string> Unplaced,
    MetadataKinds Mapped = MetadataKinds.None,
    IReadOnlySet<ushort>? RemovedPointers = null,
    MetadataKinds RemovedKinds = MetadataKinds.None,
    bool RemovesPosition = false
)
{
    // Whether a block goes although its kind is kept: of several EXIF or XMP blocks a file's reader takes one, and a
    // position in another would stay unseen.
    public bool DropsUnread(MetadataKinds kind, long offset, IReadOnlySet<long> read) =>
        RemovesPosition && kind is (MetadataKinds.Exif or MetadataKinds.Xmp) && !read.Contains(offset);

    // The part of the edit that the file's other pictures take too, or null.
    public MetadataEdit? ForOtherPictures()
    {
        if (RemovedKinds == MetadataKinds.None && !RemovesPosition)
        {
            return null;
        }

        var edit = new MetadataEdit();
        if (RemovedKinds != MetadataKinds.None)
        {
            edit.Remove(RemovedKinds);
        }

        return RemovesPosition ? edit.RemoveGps() : edit;
    }
}
