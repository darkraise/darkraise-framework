// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cff/charset.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Cff;

// The id of every glyph: a string id that names it, or in a CID-keyed font its character id (CID).
internal sealed class CffCharset
{
    private const int GlyphsPerTokenCheck = 1_024;
    private const string Structure = "CFF charset";

    // The predefined charsets, as runs of string ids.
    private static readonly (int First, int Last)[][] Predefined =
    [
        [(0, 228)],
        [
            (0, 1),
            (229, 238),
            (13, 15),
            (99, 99),
            (239, 248),
            (27, 28),
            (249, 266),
            (109, 110),
            (267, 318),
            (158, 158),
            (155, 155),
            (163, 163),
            (319, 326),
            (150, 150),
            (164, 164),
            (169, 169),
            (327, 378),
        ],
        [
            (0, 1),
            (231, 232),
            (235, 238),
            (13, 15),
            (99, 99),
            (239, 248),
            (27, 28),
            (249, 251),
            (253, 266),
            (109, 110),
            (267, 270),
            (272, 272),
            (300, 302),
            (305, 305),
            (314, 315),
            (158, 158),
            (155, 155),
            (163, 163),
            (320, 326),
            (150, 150),
            (164, 164),
            (169, 169),
            (327, 346),
        ],
    ];

    private readonly ushort[] _ids;

    private CffCharset(ushort[] ids) => _ids = ids;

    // For a font that gives its glyphs no ids.
    public static CffCharset None { get; } = new([]);

    // `data` starts at the charset the dictionary names, when that is not a predefined one.
    public static CffCharset Parse(ReadOnlySpan<byte> data, CffFontDict top, int glyphCount, LoadContext context)
    {
        // No charset is predefined for a CID-keyed font, but some embedded ones leave theirs out: each glyph's id is then
        // its CID.
        if (top is { IsCidKeyed: true, Charset: 0 })
        {
            ushort[] same = Allocate(glyphCount, context);
            for (int i = 0; i < same.Length; i++)
            {
                same[i] = (ushort)i;
            }

            return new CffCharset(same);
        }

        if (top.Charset < Predefined.Length)
        {
            if (top.IsCidKeyed)
            {
                throw new MalformedFileException($"The CID-keyed font names the predefined charset {top.Charset}.");
            }

            // Glyphs past the end of a predefined charset have no name.
            ushort[] known =
            [
                .. Predefined[top.Charset]
                    .SelectMany(run => Enumerable.Range(run.First, run.Last - run.First + 1))
                    .Take(glyphCount)
                    .Select(id => (ushort)id),
            ];
            return new CffCharset(known);
        }

        return new CffCharset(ReadIds(data, glyphCount, context));
    }

    public int? GetId(int glyphId) => glyphId < _ids.Length ? _ids[glyphId] : null;

    // The first glyph with an id, or -1.
    public int FindGlyph(int id) => id is >= 0 and <= ushort.MaxValue ? Array.IndexOf(_ids, (ushort)id) : -1;

    // Glyph 0, .notdef, is left out of the data.
    private static ushort[] ReadIds(ReadOnlySpan<byte> data, int glyphCount, LoadContext context)
    {
        var reader = new FontReader(data, Structure);
        int format = reader.ReadByte();
        if (format > 2)
        {
            throw new MalformedFileException($"The CFF charset has the format {format}.");
        }

        ushort[] ids = Allocate(glyphCount, context);
        for (int glyph = 1; glyph < ids.Length; )
        {
            int first = reader.ReadUInt16();
            int more = format switch
            {
                0 => 0,
                1 => reader.ReadByte(),
                _ => reader.ReadUInt16(),
            };
            // Shipped fonts let the last range run on past their glyphs.
            int end = Math.Min(glyph + more + 1, ids.Length);
            if (first + (end - glyph - 1) > ushort.MaxValue)
            {
                throw new MalformedFileException($"A CFF charset range of {more + 1} glyphs starts at the id {first}.");
            }

            for (int id = first; glyph < end; glyph++)
            {
                if (glyph % GlyphsPerTokenCheck == 0)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                }

                ids[glyph] = (ushort)id++;
            }
        }

        return ids;
    }

    private static ushort[] Allocate(int glyphCount, LoadContext context)
    {
        context.Charge((long)sizeof(ushort) * glyphCount, Structure);
        return AllocationHook.Allocate<ushort>(glyphCount);
    }
}
