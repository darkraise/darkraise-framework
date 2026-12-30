// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/head.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Sfnt;

internal sealed record HeadTable(int Flags, int UnitsPerEm, FontBounds Bounds, int MacStyle, int GlyphOffsetFormat)
{
    public const int Bytes = 54;

    public static HeadTable Parse(ReadOnlySpan<byte> data)
    {
        // Only the least length is checked: some fonts count a table's padding in its length.
        if (data.Length < Bytes)
        {
            throw new MalformedFileException($"The head table has {data.Length} bytes; it needs {Bytes}.");
        }

        var reader = new FontReader(data, "head table");
        reader.Skip(16);
        int flags = reader.ReadUInt16();
        int unitsPerEm = reader.ReadUInt16();
        if (unitsPerEm is < 16 or > 16_384)
        {
            throw new MalformedFileException($"The head table declares {unitsPerEm} units per em; 16 to 16384 are valid.");
        }

        reader.Skip(16);
        var bounds = new FontBounds(reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16());
        int macStyle = reader.ReadUInt16();
        reader.Skip(4);
        return new HeadTable(flags, unitsPerEm, bounds, macStyle, reader.ReadInt16());
    }
}
