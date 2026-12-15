// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/lib.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Fonts.Sfnt;

// The line metrics a face answers with: OS/2's typographic values when the font asks for them, else hhea's, else
// OS/2's where hhea leaves them at zero.
internal static class SfntMetrics
{
    public static FontMetrics Select(MetricsHeader header, Os2Table? os2, PostTable? post) =>
        new()
        {
            Ascender = Ascender(header, os2),
            Descender = Descender(header, os2),
            LineGap = LineGap(header, os2),
            CapHeight = os2?.CapHeight,
            XHeight = os2?.XHeight,
            UnderlinePosition = post?.UnderlinePosition,
            UnderlineThickness = post?.UnderlineThickness,
            StrikeoutPosition = os2?.StrikeoutPosition,
            StrikeoutThickness = os2?.StrikeoutThickness,
        };

    private static int Ascender(MetricsHeader header, Os2Table? os2)
    {
        if (os2 is null || (header.Ascender != 0 && !os2.UsesTypographicMetrics))
        {
            return header.Ascender;
        }

        return os2.UsesTypographicMetrics || os2.TypographicAscender != 0 ? os2.TypographicAscender : os2.WindowsAscent;
    }

    private static int Descender(MetricsHeader header, Os2Table? os2)
    {
        if (os2 is null || (header.Descender != 0 && !os2.UsesTypographicMetrics))
        {
            return header.Descender;
        }

        return os2.UsesTypographicMetrics || os2.TypographicDescender != 0 ? os2.TypographicDescender : -os2.WindowsDescent;
    }

    private static int LineGap(MetricsHeader header, Os2Table? os2)
    {
        if (os2 is null || (header.Ascender != 0 && header.Descender != 0 && !os2.UsesTypographicMetrics))
        {
            return header.LineGap;
        }

        bool typographic = os2.UsesTypographicMetrics || os2.TypographicAscender != 0 || os2.TypographicDescender != 0;
        return typographic ? os2.TypographicLineGap : 0;
    }
}
