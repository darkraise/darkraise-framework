// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cff/cff2.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;
using Darkraise.Text.Fonts.Variations;

namespace Darkraise.Text.Fonts.Cff;

// CFF version 2, which an sfnt font holds in its CFF2 table. It leaves out what the font's other tables say: names,
// widths and encodings. Its programs may vary along the font's axes.
internal sealed partial class CffFont
{
    private const int Version2HeaderBytes = 5;

    public bool IsVersion2 { get; private init; }

    // Null for a font whose outlines do not vary.
    public ItemVariationStore? Variations { get; private init; }

    public static CffFont ParseVersion2(ReadOnlyMemory<byte> table, LoadContext context)
    {
        var header = new FontReader(table.Span, Structure);
        int major = header.ReadByte();
        if (major != 2)
        {
            throw new UnsupportedFormatException($"The CFF2 table does not hold a font of version 2: it starts with {major}.");
        }

        header.Skip(1);
        int headerBytes = header.ReadByte();
        int topBytes = header.ReadUInt16();
        if (headerBytes < Version2HeaderBytes)
        {
            throw new MalformedFileException($"The CFF2 header has {headerBytes} bytes; it needs {Version2HeaderBytes}.");
        }

        int topEnd = headerBytes + topBytes;
        CheckOffset(table, topEnd, "Top DICT");
        CffFontDict top = ParseDict(table[headerBytes..topEnd], "Top DICT", context, isVersion2: true);
        var globalSubroutines = CffIndex.Parse(table, topEnd, GlobalSubroutinesStructure, isVersion2: true);
        CffIndex charStrings = ParseGlyphs(table, top, isVersion2: true);
        CffIndex dicts = ParseFontDicts(table, top, isVersion2: true);
        var parts = new CffFontPart[dicts.Count];
        for (int i = 0; i < parts.Length; i++)
        {
            CffFontDict dict = ParseDict(dicts[i], "Font DICT", context, isVersion2: true);
            parts[i] = ParsePart(table, dict, context, isVersion2: true);
        }

        // With one font dictionary there is nothing to choose.
        byte[] partOfGlyph =
            parts.Length == 1 && top.FontSelect == 0
                ? []
                : ParseSelection(table, top, charStrings.Count, parts.Length, context, isVersion2: true);
        return new CffFont(
            CffIndex.Empty("Name INDEX"),
            CffIndex.Empty("String INDEX"),
            top,
            globalSubroutines,
            charStrings,
            CffCharset.None,
            encoding: null,
            top.Matrix ?? DefaultMatrix,
            parts,
            partOfGlyph,
            context.Limits
        )
        {
            IsVersion2 = true,
            Variations = top.Variations == 0 ? null : ParseVariations(table, top.Variations, context),
        };
    }

    // The store comes after its length in two bytes, which says nothing the store does not.
    private static ItemVariationStore ParseVariations(ReadOnlyMemory<byte> table, int offset, LoadContext context)
    {
        CheckOffset(table, offset + 2L, "variation store");
        return ItemVariationStore.Parse(table[(offset + 2)..], context);
    }
}
