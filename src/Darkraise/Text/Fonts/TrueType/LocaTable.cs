// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/loca.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.TrueType;

// Where each glyph lies in the glyf table. Every range was checked at load: none ends before it starts or past glyf.
internal sealed class LocaTable
{
    private const int EntriesPerTokenCheck = 1_024;

    private readonly ReadOnlyMemory<byte> _data;
    private readonly bool _isLong;

    private LocaTable(ReadOnlyMemory<byte> data, bool isLong)
    {
        _data = data;
        _isLong = isLong;
    }

    public static LocaTable Parse(
        ReadOnlyMemory<byte> data,
        int format,
        int glyphCount,
        int glyfLength,
        CancellationToken cancellationToken
    )
    {
        if (format is not (0 or 1))
        {
            throw new MalformedFileException($"The head table declares the glyph offset format {format}.");
        }

        int held = data.Length / (format == 1 ? 4 : 2);
        if (held <= glyphCount)
        {
            throw new MalformedFileException($"The loca table holds {held} offsets; {glyphCount} glyphs need {glyphCount + 1}.");
        }

        var table = new LocaTable(data, format == 1);
        long previous = 0;
        for (int i = 0; i <= glyphCount; i++)
        {
            if (i % EntriesPerTokenCheck == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            long offset = table.Offset(i);
            if (offset < previous || offset > glyfLength)
            {
                throw new MalformedFileException(
                    $"The loca table's offset {i} is {offset}, outside {previous} to the glyf table's {glyfLength} bytes."
                );
            }

            previous = offset;
        }

        return table;
    }

    public Range GetRange(int glyphId) => (int)Offset(glyphId)..(int)Offset(glyphId + 1);

    private long Offset(int index) =>
        _isLong
            ? BinaryPrimitives.ReadUInt32BigEndian(_data.Span[(4 * index)..])
            : 2L * BinaryPrimitives.ReadUInt16BigEndian(_data.Span[(2 * index)..]);
}
