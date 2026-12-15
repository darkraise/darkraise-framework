// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/vorg.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Sfnt;

internal sealed class VorgTable
{
    private const int HeaderBytes = 8;

    private readonly ReadOnlyMemory<byte> _data;
    private readonly int _defaultY;
    private readonly int _count;

    private VorgTable(ReadOnlyMemory<byte> data, int defaultY, int count)
    {
        _data = data;
        _defaultY = defaultY;
        _count = count;
    }

    public static VorgTable Parse(ReadOnlyMemory<byte> data)
    {
        var reader = new FontReader(data.Span, "VORG table");
        uint version = reader.ReadUInt32();
        if (version != 0x00010000)
        {
            throw new MalformedFileException($"The VORG table has the version 0x{version:X8}.");
        }

        int defaultY = reader.ReadInt16();
        int count = reader.ReadUInt16();
        if (reader.Remaining / 4 < count)
        {
            throw new MalformedFileException($"The VORG table declares {count} origins and holds {reader.Remaining / 4}.");
        }

        return new VorgTable(data, defaultY, count);
    }

    public int GetOriginY(int glyphId)
    {
        ReadOnlySpan<byte> origins = _data.Span[HeaderBytes..];
        int low = 0;
        int high = _count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            int glyph = BinaryPrimitives.ReadUInt16BigEndian(origins[(4 * middle)..]);
            if (glyph == glyphId)
            {
                return BinaryPrimitives.ReadInt16BigEndian(origins[((4 * middle) + 2)..]);
            }

            if (glyph < glyphId)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return _defaultY;
    }
}
