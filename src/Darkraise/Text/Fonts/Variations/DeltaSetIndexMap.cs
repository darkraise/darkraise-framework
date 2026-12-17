// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/delta_set.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Variations;

// Which row of an item variation store belongs to each glyph. The last entry stands for every glyph after it.
internal sealed class DeltaSetIndexMap
{
    private const string Structure = "delta set index map";

    private readonly ReadOnlyMemory<byte> _entries;
    private readonly int _count;
    private readonly int _entryBytes;
    private readonly int _rowBits;

    private DeltaSetIndexMap(ReadOnlyMemory<byte> entries, int count, int entryBytes, int rowBits)
    {
        _entries = entries;
        _count = count;
        _entryBytes = entryBytes;
        _rowBits = rowBits;
    }

    public static DeltaSetIndexMap Parse(ReadOnlyMemory<byte> data)
    {
        var reader = new FontReader(data.Span, Structure);
        int format = reader.ReadByte();
        if (format is not (0 or 1))
        {
            throw new MalformedFileException($"The delta set index map has the format {format}.");
        }

        int entryFormat = reader.ReadByte();
        uint count = format == 0 ? reader.ReadUInt16() : reader.ReadUInt32();
        int entryBytes = ((entryFormat >> 4) & 0x03) + 1;
        if (count * (long)entryBytes > reader.Remaining)
        {
            throw new MalformedFileException($"The delta set index map declares {count} entries and ends before them.");
        }

        return new DeltaSetIndexMap(data[reader.Position..], (int)count, entryBytes, (entryFormat & 0x0F) + 1);
    }

    // A map without entries leaves each glyph its own row of the first list, as no map does.
    public (int List, int Row) Find(int glyphId)
    {
        if (_count == 0)
        {
            return (0, glyphId);
        }

        uint entry = 0;
        foreach (byte part in _entries.Span.Slice(Math.Min(glyphId, _count - 1) * _entryBytes, _entryBytes))
        {
            entry = (entry << 8) | part;
        }

        return ((int)(entry >> _rowBits), (int)(entry & ((1u << _rowBits) - 1)));
    }
}
