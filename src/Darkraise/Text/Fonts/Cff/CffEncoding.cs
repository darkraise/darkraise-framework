// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cff/encoding.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Cff;

// The glyph of each of 256 character codes. Only a font that stands alone uses it; an sfnt font has its cmap.
internal sealed class CffEncoding
{
    private const int Codes = 256;
    private const int HasSupplement = 0x80;

    // The predefined encodings, as runs of codes that stand for a run of string ids.
    private static readonly ushort[] Standard = Expand([
        (32, 1, 95),
        (161, 96, 15),
        (177, 111, 4),
        (182, 115, 8),
        (191, 123, 1),
        (193, 124, 8),
        (202, 132, 2),
        (205, 134, 4),
        (225, 138, 1),
        (227, 139, 1),
        (232, 140, 4),
        (241, 144, 1),
        (245, 145, 1),
        (248, 146, 4),
    ]);

    private static readonly ushort[] Expert = Expand([
        (32, 1, 1),
        (33, 229, 2),
        (36, 231, 8),
        (44, 13, 3),
        (47, 99, 1),
        (48, 239, 10),
        (58, 27, 2),
        (60, 249, 4),
        (65, 253, 5),
        (73, 258, 1),
        (76, 259, 4),
        (82, 263, 3),
        (86, 266, 1),
        (87, 109, 2),
        (89, 267, 3),
        (93, 270, 34),
        (161, 304, 3),
        (166, 307, 5),
        (172, 312, 1),
        (175, 313, 1),
        (178, 314, 2),
        (182, 316, 3),
        (188, 158, 1),
        (189, 155, 1),
        (190, 163, 1),
        (191, 319, 7),
        (200, 326, 1),
        (201, 150, 1),
        (202, 164, 1),
        (203, 169, 1),
        (204, 327, 52),
    ]);

    private readonly ushort[] _glyphs = new ushort[Codes];

    private CffEncoding() { }

    // The string id of a code of the Standard Encoding, or 0, the id of .notdef.
    public static int GetStandardId(int code) => Standard[code];

    // `data` starts at the encoding the dictionary names, when that is not a predefined one.
    public static CffEncoding Parse(ReadOnlySpan<byte> data, CffFontDict top, CffCharset charset, int glyphCount)
    {
        var encoding = new CffEncoding();
        if (top.Encoding > 1)
        {
            encoding.Read(data, charset, glyphCount);
            return encoding;
        }

        ushort[] ids = top.Encoding == 0 ? Standard : Expert;
        for (int code = 0; code < Codes; code++)
        {
            encoding.Set(code, charset.FindGlyph(ids[code]));
        }

        return encoding;
    }

    // The glyph, or 0 when the code has none.
    public int GetGlyph(byte code) => _glyphs[code];

    private void Read(ReadOnlySpan<byte> data, CffCharset charset, int glyphCount)
    {
        var reader = new FontReader(data, "CFF encoding");
        int format = reader.ReadByte();
        bool hasRanges = (format & ~HasSupplement) == 1;
        if ((format & ~HasSupplement) > 1)
        {
            throw new MalformedFileException($"The CFF encoding has the format {format}.");
        }

        int count = reader.ReadByte();
        int glyph = 1;
        for (int i = 0; i < count; i++)
        {
            int first = reader.ReadByte();
            int more = hasRanges ? reader.ReadByte() : 0;
            for (int code = first; code <= first + more; code++, glyph++)
            {
                if (code < Codes && glyph < glyphCount)
                {
                    Set(code, glyph);
                }
            }
        }

        if ((format & HasSupplement) != 0)
        {
            // Further codes of glyphs that already have one.
            for (int left = reader.ReadByte(); left > 0; left--)
            {
                int code = reader.ReadByte();
                Set(code, charset.FindGlyph(reader.ReadUInt16()));
            }
        }
    }

    private void Set(int code, int glyph) => _glyphs[code] = (ushort)Math.Max(glyph, 0);

    private static ushort[] Expand((int Code, int Id, int Count)[] runs)
    {
        var ids = new ushort[Codes];
        foreach ((int code, int id, int count) in runs)
        {
            for (int i = 0; i < count; i++)
            {
                ids[code + i] = (ushort)(id + i);
            }
        }

        return ids;
    }
}
