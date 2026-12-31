// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/font/cpdf_fontencoding.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Fonts;

namespace Darkraise.Pdf.Fonts;

internal enum FontEncodingKind
{
    /// <summary>The font's own.</summary>
    BuiltIn,
    WinAnsi,
    MacRoman,
    MacExpert,
    Standard,
    AdobeSymbol,
    ZapfDingbats,
    PdfDoc,
    MsSymbol,
}

/// <summary>The character and the glyph name of each byte, in the encodings a font dictionary can name.</summary>
internal static partial class FontEncodings
{
    private static readonly string?[][] Names =
    [
        new string?[256],
        Split(WinAnsiNames),
        Split(MacRomanNames),
        Split(MacExpertNames),
        Split(StandardNames),
        Split(AdobeSymbolNames),
        Split(ZapfDingbatsNames),
        Split(PdfDocNames),
        new string?[256],
    ];

    private static readonly string[] BracketNames =
    [
        "a89",
        "a90",
        "a93",
        "a94",
        "a91",
        "a92",
        "a205",
        "a85",
        "a206",
        "a86",
        "a87",
        "a88",
        "a95",
        "a96",
    ];

    /// <summary>The characters of the 256 bytes, U+0000 for a byte without one; empty for a font's own encoding.</summary>
    internal static ReadOnlySpan<char> GetCharacters(FontEncodingKind encoding) =>
        encoding switch
        {
            FontEncodingKind.WinAnsi => WinAnsiCharacters,
            FontEncodingKind.MacRoman => MacRomanCharacters,
            FontEncodingKind.MacExpert => MacExpertCharacters,
            FontEncodingKind.Standard => StandardCharacters,
            FontEncodingKind.AdobeSymbol => AdobeSymbolCharacters,
            FontEncodingKind.ZapfDingbats => ZapfDingbatsCharacters,
            FontEncodingKind.PdfDoc => PdfDocCharacters,
            FontEncodingKind.MsSymbol => MsSymbolCharacters,
            _ => [],
        };

    internal static string? GetName(FontEncodingKind encoding, int code) => Names[(int)encoding][code];

    /// <summary>The byte of a character, or 0.</summary>
    internal static int FindCode(FontEncodingKind encoding, string text) =>
        text.Length == 1 ? Math.Max(GetCharacters(encoding).IndexOf(text[0]), 0) : 0;

    /// <summary>The text a glyph name stands for; empty when it says nothing.</summary>
    internal static string GetText(string glyphName) => GlyphList.ToUnicode(glyphName);

    /// <summary>The ornament a name such as "a10" stands for in a font of them; empty when it is none.</summary>
    internal static string GetOrnament(string glyphName)
    {
        const char FirstBracket = '\u2768';
        // The brackets got their own characters later than the others, and have private ones in the encoding.
        if (Array.IndexOf(BracketNames, glyphName) is var bracket and >= 0)
            return ((char)(FirstBracket + bracket)).ToString();
        return Array.IndexOf(Names[(int)FontEncodingKind.ZapfDingbats], glyphName) is var code and >= 0
            ? ZapfDingbatsCharacters[code].ToString()
            : "";
    }

    private static string?[] Split(string names) => [.. names.Split(' ').Select(name => name.Length == 0 ? null : name)];
}
