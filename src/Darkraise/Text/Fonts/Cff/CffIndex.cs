// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cff/index.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Cff;

// A list of byte strings: their count, the offset of each and of the end, then the bytes. Parsing checks the header and
// the end only, so it costs the same however long the list is; a damaged entry fails when it is read.
internal sealed class CffIndex
{
    private readonly ReadOnlyMemory<byte> _table;
    private readonly string _structure;
    private readonly int _offsets;
    private readonly int _offsetBytes;
    private readonly int _base;

    private CffIndex(ReadOnlyMemory<byte> table, string structure, int count, int offsets, int offsetBytes, int origin, int end)
    {
        _table = table;
        _structure = structure;
        Count = count;
        _offsets = offsets;
        _offsetBytes = offsetBytes;
        _base = origin;
        End = end;
    }

    public int Count { get; }

    // Where the table goes on after the list.
    public int End { get; }

    public static CffIndex Empty(string structure) => new(default, structure, 0, 0, 0, 0, 0);

    // The lists of version 2 count their entries in four bytes.
    public static CffIndex Parse(ReadOnlyMemory<byte> table, int start, string structure, bool isVersion2 = false)
    {
        var reader = new FontReader(table.Span[start..], structure);
        long count = isVersion2 ? reader.ReadUInt32() : reader.ReadUInt16();
        if (count == 0)
        {
            return new CffIndex(table, structure, 0, 0, 0, 0, start + reader.Position);
        }

        int offsetBytes = reader.ReadByte();
        if (offsetBytes is < 1 or > 4)
        {
            throw new MalformedFileException($"The {structure} has offsets of {offsetBytes} bytes.");
        }

        int offsets = start + reader.Position;
        long offsetsLength = (count + 1) * offsetBytes;
        if (offsetsLength > reader.Remaining)
        {
            throw new MalformedFileException($"The {structure} ends before the offsets of its {count} entries.");
        }

        reader.Skip((int)offsetsLength);
        // Offsets count from the byte before the first entry.
        int origin = start + reader.Position - 1;
        long end = origin + ReadOffset(table.Span, offsets, offsetBytes, (int)count);
        if (end <= origin || end > table.Length)
        {
            throw new MalformedFileException($"The {structure} ends at {end}, outside the {table.Length}-byte CFF data.");
        }

        return new CffIndex(table, structure, (int)count, offsets, offsetBytes, origin, (int)end);
    }

    public ReadOnlyMemory<byte> this[int index] =>
        TryGet(index, out ReadOnlyMemory<byte> entry)
            ? entry
            : throw new MalformedFileException($"The {_structure} has no sound entry {index} among its {Count}.");

    public bool TryGet(int index, out ReadOnlyMemory<byte> entry)
    {
        entry = default;
        if (index < 0 || index >= Count)
        {
            return false;
        }

        long start = _base + ReadOffset(_table.Span, _offsets, _offsetBytes, index);
        long end = _base + ReadOffset(_table.Span, _offsets, _offsetBytes, index + 1);
        if (start <= _base || end < start || end > End)
        {
            return false;
        }

        entry = _table[(int)start..(int)end];
        return true;
    }

    private static long ReadOffset(ReadOnlySpan<byte> table, int offsets, int offsetBytes, int index)
    {
        ReadOnlySpan<byte> offset = table.Slice(offsets + (index * offsetBytes), offsetBytes);
        return offsetBytes switch
        {
            1 => offset[0],
            2 => BinaryPrimitives.ReadUInt16BigEndian(offset),
            3 => (offset[0] << 16) | BinaryPrimitives.ReadUInt16BigEndian(offset[1..]),
            _ => BinaryPrimitives.ReadUInt32BigEndian(offset),
        };
    }
}
