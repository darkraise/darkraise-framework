// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cmap/mod.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;

namespace Darkraise.Text.Fonts.Sfnt;

internal readonly record struct CodeRange(long First, long Last);

// One cmap subtable, read from the table's bytes at each lookup. Parsing checks only its header and its declared
// counts, so it costs the same however large the subtable is; a lookup that leads outside the bytes finds nothing.
internal abstract class CmapSubtable(int format, ReadOnlyMemory<byte> data)
{
    public int Format => format;

    protected ReadOnlySpan<byte> Data => data.Span;

    // Ranges of codes in ascending order that hold every mapped code. A damaged subtable may list them out of order or
    // overlapping; a code then belongs to the first range that ends at or after it, or to none.
    public abstract int RangeCount { get; }

    public abstract CodeRange GetRange(int index);

    // The glyph of a code from 0 to 0x10FFFF, 0 for none. It may be past the font's last glyph.
    public abstract int GetGlyph(int code);

    // Reads to the end of the table and not to the subtable's declared length, which shipped fonts get wrong. Null for
    // an unknown format and for a subtable cut short.
    public static CmapSubtable? Read(ReadOnlyMemory<byte> data)
    {
        if (data.Length < 2)
        {
            return null;
        }

        int format = BinaryPrimitives.ReadUInt16BigEndian(data.Span);
        return format switch
        {
            0 or 6 or 10 => ArraySubtable.Parse(format, data),
            2 => HighByteSubtable.Parse(data),
            4 => SegmentSubtable.Parse(data),
            8 or 12 or 13 => GroupSubtable.Parse(format, data),
            14 => VariationSubtable.Parse(data),
            _ => null,
        };
    }

    protected static int UInt16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);

    protected static uint UInt32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);

    protected static int UInt24(ReadOnlySpan<byte> data, int offset) =>
        (data[offset] << 16) | BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 1)..]);

    // The 16-bit value at an offset the font computes, or 0, which maps nothing, when it lies outside the table.
    protected static int GlyphAt(ReadOnlySpan<byte> data, long offset) =>
        offset <= data.Length - 2 ? UInt16(data, (int)offset) : 0;

    // The index of the first of `count` records whose big-endian key, `keyBytes` long at the record's start, is at
    // least `value`; `count` when none is.
    protected static int FirstAtLeast(ReadOnlySpan<byte> records, int recordBytes, int count, int keyBytes, int value)
    {
        int low = 0;
        int high = count;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            int offset = recordBytes * middle;
            uint key = keyBytes switch
            {
                2 => (uint)UInt16(records, offset),
                3 => (uint)UInt24(records, offset),
                _ => UInt32(records, offset),
            };
            if (key < (uint)value)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }
}
