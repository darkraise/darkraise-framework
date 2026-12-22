// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/lib.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Fonts.Variations;

namespace Darkraise.Text.Fonts.Sfnt;

// The line metrics a face answers with: OS/2's typographic values when the font asks for them, else hhea's, else
// OS/2's where hhea leaves them at zero. MVAR changes OS/2's and post's values only: it has no tags for hhea's.
internal static class SfntMetrics
{
    private const uint TypographicAscender = 0x68617363; // hasc
    private const uint TypographicDescender = 0x68647363; // hdsc
    private const uint TypographicLineGap = 0x686C6770; // hlgp
    private const uint WindowsAscent = 0x68636C61; // hcla
    private const uint WindowsDescent = 0x68636C64; // hcld
    private const uint CapHeight = 0x63706874; // cpht
    private const uint XHeight = 0x78686774; // xhgt
    private const uint UnderlinePosition = 0x756E646F; // undo
    private const uint UnderlineThickness = 0x756E6473; // unds
    private const uint StrikeoutPosition = 0x7374726F; // stro
    private const uint StrikeoutThickness = 0x73747273; // strs

    public static FontMetrics Select(
        MetricsHeader header,
        Os2Table? os2,
        PostTable? post,
        MvarTable.MetricDeltas deltas = default
    ) =>
        new()
        {
            Ascender = Ascender(header, os2, deltas),
            Descender = Descender(header, os2, deltas),
            LineGap = LineGap(header, os2, deltas),
            CapHeight = os2?.CapHeight + deltas[CapHeight],
            XHeight = os2?.XHeight + deltas[XHeight],
            UnderlinePosition = post?.UnderlinePosition + deltas[UnderlinePosition],
            UnderlineThickness = post?.UnderlineThickness + deltas[UnderlineThickness],
            StrikeoutPosition = os2?.StrikeoutPosition + deltas[StrikeoutPosition],
            StrikeoutThickness = os2?.StrikeoutThickness + deltas[StrikeoutThickness],
        };

    private static float Ascender(MetricsHeader header, Os2Table? os2, MvarTable.MetricDeltas deltas)
    {
        if (os2 is null || (header.Ascender != 0 && !os2.UsesTypographicMetrics))
        {
            return header.Ascender;
        }

        return os2.UsesTypographicMetrics || os2.TypographicAscender != 0
            ? os2.TypographicAscender + deltas[TypographicAscender]
            : os2.WindowsAscent + deltas[WindowsAscent];
    }

    private static float Descender(MetricsHeader header, Os2Table? os2, MvarTable.MetricDeltas deltas)
    {
        if (os2 is null || (header.Descender != 0 && !os2.UsesTypographicMetrics))
        {
            return header.Descender;
        }

        return os2.UsesTypographicMetrics || os2.TypographicDescender != 0
            ? os2.TypographicDescender + deltas[TypographicDescender]
            : -(os2.WindowsDescent + deltas[WindowsDescent]);
    }

    private static float LineGap(MetricsHeader header, Os2Table? os2, MvarTable.MetricDeltas deltas)
    {
        if (os2 is null || (header.Ascender != 0 && header.Descender != 0 && !os2.UsesTypographicMetrics))
        {
            return header.LineGap;
        }

        bool typographic = os2.UsesTypographicMetrics || os2.TypographicAscender != 0 || os2.TypographicDescender != 0;
        return typographic ? os2.TypographicLineGap + deltas[TypographicLineGap] : 0;
    }
}
