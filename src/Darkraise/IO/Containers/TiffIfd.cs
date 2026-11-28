namespace Darkraise.IO.Containers;

// One IFD entry as stored: the value field is read as an unsigned integer in the file's byte order, so an inline
// value's bytes are recovered by writing it back in that order.
internal readonly record struct TiffEntry(ushort Tag, ushort Type, ulong Count, ulong ValueOrOffset, long EntryOffset)
{
    public bool IsBigTiff { get; init; }

    public bool HasKnownType => TypeSize(Type) > 0;

    public bool IsInline => HasKnownType && Count <= (ulong)((IsBigTiff ? 8 : 4) / TypeSize(Type));

    // TIFF 6.0 and BigTIFF type sizes in bytes; 0 for a type TIFF 6.0 tells readers to skip.
    internal static int TypeSize(ushort type) =>
        type switch
        {
            1 or 2 or 6 or 7 => 1,
            3 or 8 => 2,
            4 or 9 or 11 or 13 => 4,
            5 or 10 or 12 or 16 or 17 or 18 => 8,
            _ => 0,
        };
}

internal sealed class TiffIfd(long offset, IReadOnlyList<TiffEntry> entries, long nextOffset, bool nextOffsetMissing)
{
    public long Offset { get; } = offset;

    public IReadOnlyList<TiffEntry> Entries { get; } = entries;

    public long NextOffset { get; } = nextOffset;

    public bool NextOffsetMissing { get; } = nextOffsetMissing;

    public TiffEntry? Find(ushort tag)
    {
        foreach (TiffEntry entry in Entries)
        {
            if (entry.Tag == tag)
            {
                return entry;
            }
        }

        return null;
    }
}
