using System.Buffers.Binary;
using Darkraise.Text.Fonts;

namespace Darkraise.Graphics.Svg.Text;

/// <summary>The documents of a font's <c>SVG </c> table.</summary>
internal sealed class SvgGlyphTable
{
    private const int EntrySize = 12;

    private readonly ReadOnlyMemory<byte> _documents;
    private readonly int _count;

    private SvgGlyphTable(ReadOnlyMemory<byte> documents, int count) => (_documents, _count) = (documents, count);

    /// <summary>The table, or null for a font without one or with a damaged one.</summary>
    internal static SvgGlyphTable? Read(FontFace face)
    {
        const int HeaderSize = 10;
        if (!face.TryGetTable("SVG ", out ReadOnlyMemory<byte> table) || table.Length < HeaderSize)
            return null;
        uint offset = BinaryPrimitives.ReadUInt32BigEndian(table.Span[2..]);
        if (offset > table.Length - 2)
            return null;
        ReadOnlyMemory<byte> documents = table[(int)offset..];
        int count = BinaryPrimitives.ReadUInt16BigEndian(documents.Span);
        return documents.Length < 2 + (count * EntrySize) ? null : new SvgGlyphTable(documents, count);
    }

    /// <summary>The document a glyph is in, where it starts, and whether it holds no other glyph.</summary>
    internal (ReadOnlyMemory<byte> Data, int Start, bool IsForOne)? Find(ushort glyph)
    {
        int low = 0,
            high = _count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            ReadOnlySpan<byte> entry = _documents.Span.Slice(2 + (middle * EntrySize), EntrySize);
            int first = BinaryPrimitives.ReadUInt16BigEndian(entry),
                last = BinaryPrimitives.ReadUInt16BigEndian(entry[2..]);
            if (glyph < first)
            {
                high = middle - 1;
            }
            else if (glyph > last)
            {
                low = middle + 1;
            }
            else
            {
                uint start = BinaryPrimitives.ReadUInt32BigEndian(entry[4..]),
                    length = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
                return (long)start + length <= _documents.Length
                    ? (_documents.Slice((int)start, (int)length), (int)start, first == last)
                    : null;
            }
        }

        return null;
    }
}
