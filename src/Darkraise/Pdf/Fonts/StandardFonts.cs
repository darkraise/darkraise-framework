// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxge/cfx_fontmapper.cpp, cfx_standardfont.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Fonts;

/// <summary>The fonts that every reader of PDF files has, each family's in the order regular, bold, both, italic.</summary>
internal enum StandardFont
{
    Courier,
    CourierBold,
    CourierBoldItalic,
    CourierItalic,
    Sans,
    SansBold,
    SansBoldItalic,
    SansItalic,
    Serif,
    SerifBold,
    SerifBoldItalic,
    SerifItalic,
    Symbol,
    Dingbats,
}

/// <summary>The standard fonts, and which of them stands in for a font the file does not have.</summary>
/// <remarks>Fonts of the system are not looked for, so that a file reads the same on every machine.</remarks>
internal static class StandardFonts
{
    private const int BoldWeight = 600;

    private static readonly string[] CanonicalNames =
    [
        "Courier",
        "Courier-Bold",
        "Courier-BoldOblique",
        "Courier-Oblique",
        "Helvetica",
        "Helvetica-Bold",
        "Helvetica-BoldOblique",
        "Helvetica-Oblique",
        "Times-Roman",
        "Times-Bold",
        "Times-BoldItalic",
        "Times-Italic",
        "Symbol",
        "ZapfDingbats",
    ];

    private static readonly Dictionary<string, StandardFont> Fonts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Arial"] = StandardFont.Sans,
        ["Arial,Bold"] = StandardFont.SansBold,
        ["Arial,BoldItalic"] = StandardFont.SansBoldItalic,
        ["Arial,Italic"] = StandardFont.SansItalic,
        ["Arial-Bold"] = StandardFont.SansBold,
        ["Arial-BoldItalic"] = StandardFont.SansBoldItalic,
        ["Arial-BoldItalicMT"] = StandardFont.SansBoldItalic,
        ["Arial-BoldMT"] = StandardFont.SansBold,
        ["Arial-Italic"] = StandardFont.SansItalic,
        ["Arial-ItalicMT"] = StandardFont.SansItalic,
        ["ArialBold"] = StandardFont.SansBold,
        ["ArialBoldItalic"] = StandardFont.SansBoldItalic,
        ["ArialItalic"] = StandardFont.SansItalic,
        ["ArialMT"] = StandardFont.Sans,
        ["ArialMT,Bold"] = StandardFont.SansBold,
        ["ArialMT,BoldItalic"] = StandardFont.SansBoldItalic,
        ["ArialMT,Italic"] = StandardFont.SansItalic,
        ["ArialRoundedMTBold"] = StandardFont.SansBold,
        ["Courier"] = StandardFont.Courier,
        ["Courier,Bold"] = StandardFont.CourierBold,
        ["Courier,BoldItalic"] = StandardFont.CourierBoldItalic,
        ["Courier,Italic"] = StandardFont.CourierItalic,
        ["Courier-Bold"] = StandardFont.CourierBold,
        ["Courier-BoldOblique"] = StandardFont.CourierBoldItalic,
        ["Courier-Oblique"] = StandardFont.CourierItalic,
        ["CourierBold"] = StandardFont.CourierBold,
        ["CourierBoldItalic"] = StandardFont.CourierBoldItalic,
        ["CourierItalic"] = StandardFont.CourierItalic,
        ["CourierNew"] = StandardFont.Courier,
        ["CourierNew,Bold"] = StandardFont.CourierBold,
        ["CourierNew,BoldItalic"] = StandardFont.CourierBoldItalic,
        ["CourierNew,Italic"] = StandardFont.CourierItalic,
        ["CourierNew-Bold"] = StandardFont.CourierBold,
        ["CourierNew-BoldItalic"] = StandardFont.CourierBoldItalic,
        ["CourierNew-Italic"] = StandardFont.CourierItalic,
        ["CourierNewBold"] = StandardFont.CourierBold,
        ["CourierNewBoldItalic"] = StandardFont.CourierBoldItalic,
        ["CourierNewItalic"] = StandardFont.CourierItalic,
        ["CourierNewPS-BoldItalicMT"] = StandardFont.CourierBoldItalic,
        ["CourierNewPS-BoldMT"] = StandardFont.CourierBold,
        ["CourierNewPS-ItalicMT"] = StandardFont.CourierItalic,
        ["CourierNewPSMT"] = StandardFont.Courier,
        ["CourierStd"] = StandardFont.Courier,
        ["CourierStd-Bold"] = StandardFont.CourierBold,
        ["CourierStd-BoldOblique"] = StandardFont.CourierBoldItalic,
        ["CourierStd-Oblique"] = StandardFont.CourierItalic,
        ["Helvetica"] = StandardFont.Sans,
        ["Helvetica,Bold"] = StandardFont.SansBold,
        ["Helvetica,BoldItalic"] = StandardFont.SansBoldItalic,
        ["Helvetica,Italic"] = StandardFont.SansItalic,
        ["Helvetica-Bold"] = StandardFont.SansBold,
        ["Helvetica-BoldItalic"] = StandardFont.SansBoldItalic,
        ["Helvetica-BoldOblique"] = StandardFont.SansBoldItalic,
        ["Helvetica-Italic"] = StandardFont.SansItalic,
        ["Helvetica-Oblique"] = StandardFont.SansItalic,
        ["HelveticaBold"] = StandardFont.SansBold,
        ["HelveticaBoldItalic"] = StandardFont.SansBoldItalic,
        ["HelveticaItalic"] = StandardFont.SansItalic,
        ["Symbol"] = StandardFont.Symbol,
        ["SymbolMT"] = StandardFont.Symbol,
        ["Times-Bold"] = StandardFont.SerifBold,
        ["Times-BoldItalic"] = StandardFont.SerifBoldItalic,
        ["Times-Italic"] = StandardFont.SerifItalic,
        ["Times-Roman"] = StandardFont.Serif,
        ["TimesBold"] = StandardFont.SerifBold,
        ["TimesBoldItalic"] = StandardFont.SerifBoldItalic,
        ["TimesItalic"] = StandardFont.SerifItalic,
        ["TimesNewRoman"] = StandardFont.Serif,
        ["TimesNewRoman,Bold"] = StandardFont.SerifBold,
        ["TimesNewRoman,BoldItalic"] = StandardFont.SerifBoldItalic,
        ["TimesNewRoman,Italic"] = StandardFont.SerifItalic,
        ["TimesNewRoman-Bold"] = StandardFont.SerifBold,
        ["TimesNewRoman-BoldItalic"] = StandardFont.SerifBoldItalic,
        ["TimesNewRoman-Italic"] = StandardFont.SerifItalic,
        ["TimesNewRomanBold"] = StandardFont.SerifBold,
        ["TimesNewRomanBoldItalic"] = StandardFont.SerifBoldItalic,
        ["TimesNewRomanItalic"] = StandardFont.SerifItalic,
        ["TimesNewRomanPS"] = StandardFont.Serif,
        ["TimesNewRomanPS-Bold"] = StandardFont.SerifBold,
        ["TimesNewRomanPS-BoldItalic"] = StandardFont.SerifBoldItalic,
        ["TimesNewRomanPS-BoldItalicMT"] = StandardFont.SerifBoldItalic,
        ["TimesNewRomanPS-BoldMT"] = StandardFont.SerifBold,
        ["TimesNewRomanPS-Italic"] = StandardFont.SerifItalic,
        ["TimesNewRomanPS-ItalicMT"] = StandardFont.SerifItalic,
        ["TimesNewRomanPSMT"] = StandardFont.Serif,
        ["TimesNewRomanPSMT,Bold"] = StandardFont.SerifBold,
        ["TimesNewRomanPSMT,BoldItalic"] = StandardFont.SerifBoldItalic,
        ["TimesNewRomanPSMT,Italic"] = StandardFont.SerifItalic,
        ["ZapfDingbats"] = StandardFont.Dingbats,
    };

    private static readonly (string Name, bool IsBold, bool IsItalic)[] Styles =
    [
        ("Regular", false, false),
        ("Reg", false, false),
        ("BoldItalic", true, true),
        ("Italic", false, true),
        ("Bold", true, false),
    ];

    private static readonly Lazy<FontProgram>[] Programs =
    [
        .. Enum.GetValues<StandardFont>().Select(font => new Lazy<FontProgram>(() => Load(font))),
    ];

    /// <summary>The standard font that has a name or goes by it.</summary>
    internal static StandardFont? Find(string name) => Fonts.TryGetValue(name, out StandardFont font) ? font : null;

    internal static string GetName(StandardFont font) => CanonicalNames[(int)font];

    internal static bool IsSymbolic(StandardFont? font) => font is StandardFont.Symbol or StandardFont.Dingbats;

    internal static bool IsFixed(StandardFont? font) => font <= StandardFont.CourierItalic;

    internal static FontProgram Get(StandardFont font) => Programs[(int)font].Value;

    /// <summary>The name of a font without the six letters that mark a part of it.</summary>
    internal static string RemoveSubsetPrefix(string name) => name.Length > 7 && name[6] == '+' ? name[7..] : name;

    /// <summary>The font to use for one the file does not have.</summary>
    internal static FontProgram Substitute(string name, bool isTrueType, FontFlags flags, int weight, int italicAngle)
    {
        string full =
            isTrueType && name.StartsWith('@') ? name[1..] : RemoveSubsetPrefix(name.Replace(" ", "", StringComparison.Ordinal));
        if (Find(full) is { } known)
            full = GetName(known);
        if (full == "Symbol" && (!isTrueType || flags.HasFlag(FontFlags.Symbolic)))
            return Get(StandardFont.Symbol);
        if (full == "ZapfDingbats")
            return Get(StandardFont.Dingbats);

        bool isBold = false,
            isItalic = false;
        int comma = full.IndexOf(',');
        string family = comma < 0 ? full : full[..comma],
            style = comma < 0 ? "" : full[(comma + 1)..];
        StandardFont? font = Find(family) is { } standard && !IsSymbolic(standard) ? standard : null;
        if (font is { } found)
        {
            int place = (int)found % 4;
            isBold = place is 1 or 2;
            isItalic = place is 2 or 3;
        }
        else if (comma < 0 && family.LastIndexOf('-') is var hyphen and >= 0)
        {
            style = family[(hyphen + 1)..];
        }
        else if (comma < 0)
        {
            (_, isBold, isItalic) = Array.Find(Styles, entry => family.EndsWith(entry.Name, StringComparison.Ordinal));
        }

        if (!AddStyles(style, ref isBold, ref isItalic))
            font = null;
        if (font is StandardFont.Courier or StandardFont.Sans or StandardFont.Serif)
            return Get(WithStyle(font.Value, isBold, isItalic));
        if (font is { } styled)
            return Get(styled);

        if (flags.HasFlag(FontFlags.HasOwnStyle))
        {
            isBold |= weight >= BoldWeight;
            isItalic |= italicAngle != 0;
        }

        return Get(
            WithStyle(
                flags.HasFlag(FontFlags.Serif) ? StandardFont.Serif : StandardFont.Sans,
                isBold || flags.HasFlag(FontFlags.ForceBold),
                isItalic || flags.HasFlag(FontFlags.Italic)
            )
        );
    }

    private static StandardFont WithStyle(StandardFont regular, bool isBold, bool isItalic) =>
        regular
        + (
            isBold && isItalic ? 2
            : isBold ? 1
            : isItalic ? 3
            : 0
        );

    // Whether the words after the family's name are styles. After the first one others may be anything.
    private static bool AddStyles(string text, ref bool isBold, ref bool isItalic)
    {
        if (text.Length == 0)
            return true;
        bool isFirst = true;
        foreach (string word in text.Split(','))
        {
            var (name, bold, italic) = Array.Find(Styles, entry => word.StartsWith(entry.Name, StringComparison.Ordinal));
            if (isFirst && name is null)
                return false;
            isBold |= bold;
            if (italic && !bold)
            {
                isItalic |= isFirst;
                return isFirst;
            }

            isItalic |= italic;
            isFirst &= !bold;
        }

        return true;
    }

    // Written by tools/pdf/fonts_generate.py: a count, the lengths, and the fonts.
    private static FontProgram Load(StandardFont font)
    {
        using Stream resource = typeof(StandardFonts).Assembly.GetManifestResourceStream(
            "Darkraise.Pdf.Fonts.standard-fonts.bin"
        )!;
        byte[] lengths = new byte[1 + (4 * CanonicalNames.Length)];
        resource.ReadExactly(lengths);
        for (int i = 0; i < (int)font; i++)
            resource.Seek(GetLength(i), SeekOrigin.Current);
        byte[] data = new byte[GetLength((int)font)];
        resource.ReadExactly(data);
        return FontProgram.Load(data, new PdfWork(long.MaxValue, "fonts"), CancellationToken.None)!;

        int GetLength(int index) => BinaryPrimitives.ReadInt32LittleEndian(lengths.AsSpan(1 + (4 * index)));
    }
}
