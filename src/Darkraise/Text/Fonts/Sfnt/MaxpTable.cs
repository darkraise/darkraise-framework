// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/maxp.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Sfnt;

internal static class MaxpTable
{
    public static int ParseGlyphCount(ReadOnlySpan<byte> data)
    {
        var reader = new FontReader(data, "maxp table");
        uint version = reader.ReadUInt32();
        if (version is not (0x00005000 or 0x00010000))
        {
            throw new MalformedFileException($"The maxp table has the version 0x{version:X8}.");
        }

        int glyphs = reader.ReadUInt16();
        return glyphs > 0 ? glyphs : throw new MalformedFileException("The maxp table declares no glyph.");
    }
}
