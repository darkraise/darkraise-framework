using Darkraise.Imaging;

namespace Darkraise.IO.Containers;

// One IFD entry as stored: the value field is read as an unsigned integer in the file's byte order, so an inline
// value's bytes are recovered by writing it back in that order.
internal readonly record struct TiffEntry(ushort Tag, ushort Type, ulong Count, ulong ValueOrOffset, long EntryOffset)
{
    public bool IsBigTiff { get; init; }

    // The sub-IFD nesting depth of the IFD the entry was read from: 0 for one read directly or through ReadChain.
    internal int Depth { get; init; }

    public bool HasKnownType => TypeSize(Type) > 0;

    public bool IsInline => HasKnownType && Count <= (ulong)((IsBigTiff ? 8 : 4) / TypeSize(Type));

    internal UInt128 StoredSize => (UInt128)Count * (uint)TypeSize(Type);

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

// inputLength is the bytes the source holds from the TIFF header on.
internal sealed class TiffIfd(
    long offset,
    IReadOnlyList<TiffEntry> entries,
    long nextOffset,
    bool nextOffsetMissing,
    long inputLength
)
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

    // Unknown types have no readable value and inline values lie inside the entry table, so neither is checked.
    // checkType limits the check to the types a consumer reads; the rest it skips, so their offsets do not matter.
    public void ValidateValueRanges(Func<ushort, bool>? checkType = null)
    {
        foreach (TiffEntry entry in Entries)
        {
            if (!entry.HasKnownType || entry.IsInline || (checkType is not null && !checkType(entry.Type)))
            {
                continue;
            }

            UInt128 size = entry.StoredSize;
            if (entry.ValueOrOffset + size > (ulong)inputLength)
            {
                throw new MalformedFileException(
                    $"tag 0x{entry.Tag:X4} points at {entry.ValueOrOffset}+{size}, past its {inputLength}-byte input"
                );
            }
        }
    }
}
