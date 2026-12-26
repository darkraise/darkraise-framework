// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/font/cpdf_truetypefont.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Fonts;

/// <summary>A TrueType font whose codes are bytes.</summary>
internal sealed class TrueTypeFont : OutlineFont
{
    internal TrueTypeFont(PdfDictionary dictionary, PdfFile file, PdfWork work, CancellationToken cancellationToken)
        : base(dictionary, file, work, cancellationToken) => Load(work, cancellationToken);

    private bool IsNonsymbolic => Flags.HasFlag(FontFlags.Nonsymbolic);

    protected override void MapGlyphs(FontProgram program)
    {
        FontEncodingKind encoding = GetEncoding(program);
        if ((IsWinOrMac(encoding) && !HasDifferences) || IsNonsymbolic)
        {
            if (program.HasGlyphNames && program.Maps.Count == 0)
                CountGlyphs();
            else
                MapNames(program, encoding);
            return;
        }

        if (program.FindMap(3, 0) is { } symbols && MapAll(code => FindSymbol(symbols, code)))
        {
            for (int code = 0; code < 256; code++)
            {
                if (encoding != FontEncodingKind.BuiltIn)
                    Texts[code] = GetName(encoding, code) is { } name ? FontEncodings.GetText(name) : "";
                else if (program.FindMap(1, 0) is not null)
                    Texts[code] = GetMacText(code);
            }

            return;
        }

        if (program.FindMap(1, 0) is { } mac)
        {
            bool isAny = MapAll(mac.Find);
            for (int code = 0; code < 256; code++)
                Texts[code] = GetMacText(code);
            if (IsEmbedded || isAny)
                return;
        }

        if (program.Unicode is { } unicode)
        {
            ReadOnlySpan<char> characters = FontEncodings.GetCharacters(encoding);
            for (int code = 0; code < 256; code++)
            {
                if (IsEmbedded)
                    Texts[code] = ((char)code).ToString();
                else if (GetName(FontEncodingKind.BuiltIn, code) is { } name)
                    Texts[code] = FontEncodings.GetText(name);
                else if (!characters.IsEmpty)
                    Texts[code] = ToText(characters[code]);
            }

            if (MapAll(code => unicode.Find(Texts[code])))
                return;
        }

        MapAll(code => code);
    }

    private static bool IsWinOrMac(FontEncodingKind encoding) =>
        encoding is FontEncodingKind.WinAnsi or FontEncodingKind.MacRoman;

    private static string ToText(char character) => character == '\0' ? "" : character.ToString();

    private static string GetMacText(int code) => ToText(FontEncodings.GetCharacters(FontEncodingKind.MacRoman)[code]);

    // The codes of a symbol font lie in one of the private blocks, or are the characters themselves.
    private static int FindSymbol(GlyphMap map, int code)
    {
        foreach (int block in (ReadOnlySpan<int>)[0, 0xF000, 0xF100, 0xF200])
        {
            if (map.Find(block + code) is var glyph and > 0)
                return glyph;
        }

        return 0;
    }

    private bool MapAll(Func<int, int> find)
    {
        bool isAny = false;
        for (int code = 0; code < 256; code++)
        {
            Glyphs[code] = find(code);
            isAny |= Glyphs[code] != 0;
        }

        return isAny;
    }

    // An encoding for which the font has no map gives way to the other.
    private FontEncodingKind GetEncoding(FontProgram program)
    {
        if (!IsEmbedded || !Flags.HasFlag(FontFlags.Symbolic) || !IsWinOrMac(Encoding) || program.Maps.Count == 0)
            return Encoding;
        bool hasWin = program.Maps.Any(map => map.Platform is 0 or 3),
            hasMac = program.Maps.Any(map => map.Platform == 1);
        return Encoding switch
        {
            FontEncodingKind.WinAnsi when !hasWin => hasMac ? FontEncodingKind.MacRoman : FontEncodingKind.BuiltIn,
            FontEncodingKind.MacRoman when !hasMac => hasWin ? FontEncodingKind.WinAnsi : FontEncodingKind.BuiltIn,
            _ => Encoding,
        };
    }

    // The first three glyphs of a font are none of a text's.
    private void CountGlyphs()
    {
        int first = Dictionary.GetInt32("FirstChar");
        if (first is < 0 or > 255)
            return;
        for (int code = 0; code < 256; code++)
            Glyphs[code] = code < first ? 0 : 3 + code - first;
    }

    private void MapNames(FontProgram program, FontEncodingKind encoding)
    {
        GlyphMap? map = FindUnicodeMap(program),
            symbols = null,
            mac = null;
        if (map is null)
        {
            symbols = program.FindMap(3, 0);
            mac = program.FindMap(1, 0);
            if (IsNonsymbolic && mac is not null)
                symbols = null;
        }

        GlyphMap? any = map ?? symbols ?? mac ?? program.Unicode;
        for (int code = 0; code < 256; code++)
        {
            if (GetName(encoding, code) is not { } name)
            {
                Glyphs[code] = IsEmbedded ? any?.Find(code) ?? 0 : NoGlyph;
                continue;
            }

            string text = Texts[code] = FontEncodings.GetText(name);
            if (symbols is not null)
                Glyphs[code] = FindSymbol(symbols, code);
            else if (text.Length > 0 && map is not null)
                Glyphs[code] = map.Find(text);
            else if (text.Length > 0 && mac is not null)
                Glyphs[code] = FontEncodings.FindCode(FontEncodingKind.MacRoman, text) is var place and > 0
                    ? mac.Find(place)
                    : program.FindGlyph(name);
            if (Glyphs[code] is not (0 or NoGlyph))
                continue;
            if (name == ".notdef")
            {
                Glyphs[code] = any?.Find(' ') ?? 0;
                continue;
            }

            Glyphs[code] = program.FindGlyph(name);
            if (Glyphs[code] == 0 && HasTexts && GetText((uint)code) is { Length: > 0 } said)
            {
                Glyphs[code] = any?.Find(said) ?? 0;
                Texts[code] = said;
            }
        }
    }

    // A map for symbols goes before one of Unicode that is not Windows' own.
    internal static GlyphMap? FindUnicodeMap(FontProgram program) =>
        program.FindMap(3, 1)
        ?? (program.FindMap(3, 0) is null ? program.Maps.FirstOrDefault(map => map.Kind == GlyphMapKind.Unicode) : null);
}
