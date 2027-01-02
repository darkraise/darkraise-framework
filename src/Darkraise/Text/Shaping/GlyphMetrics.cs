// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-font.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;
using Darkraise.Text.Fonts;

namespace Darkraise.Text.Shaping;

// The font's metrics as one shaping call reads them (shaping plan D11): advances, vertical advances and origins and
// glyph extents through the font module's budgeted reads, all charged to one MetricWork of MaxMetricWork, and each
// glyph's values kept for the call. The vertical metrics follow HarfBuzz's OpenType font functions: values at its
// integer scale, here font units, rounded as roundf rounds.
internal sealed class GlyphMetrics(ShapingFont font, MetricWork work)
{
    public GlyphMetrics(ShapingFont font, CancellationToken cancellationToken)
        : this(font, new MetricWork(font.Limits.MaxMetricWork, cancellationToken)) { }

    private readonly MetricWork _work = work;
    private readonly Dictionary<int, float> _advances = [];
    private readonly Dictionary<int, float> _verticalAdvances = [];
    private readonly Dictionary<int, (float X, float Y)> _verticalOrigins = [];
    private readonly Dictionary<int, GlyphExtents?> _extents = [];
    private (int Ascender, int Descender)? _lineExtents;

    // What a letter of a font without vertical metrics takes of a column, in font units: its origin is the ascender over its
    // baseline, as in Chrome. Null for HarfBuzz's own way, which centres each glyph in the font's line.
    public (float Ascender, float Descender)? UprightLine { get; set; }

    private FontInstance Instance => font.Instance;

    public int UnitsPerEm => Instance.Face.UnitsPerEm;

    // hb_ot_get_glyph_h_advances.
    public float GetHorizontalAdvance(int glyph)
    {
        if (!_advances.TryGetValue(glyph, out float advance))
        {
            // hmtx's accelerator gives a face with no horizontal metrics a default advance of half an em.
            advance = Instance.Face.HasHorizontalMetrics ? Instance.GetAdvanceWidth((ushort)glyph, _work) : UnitsPerEm / 2;
            _advances.Add(glyph, advance);
        }

        return advance;
    }

    // hb_ot_get_glyph_v_advances: vmtx's advance, or without vmtx the line height; y grows up here, so the advance is
    // the negation of HarfBuzz's.
    public float GetVerticalAdvance(int glyph)
    {
        if (!_verticalAdvances.TryGetValue(glyph, out float advance))
        {
            (float ascender, float descender) = UprightLine ?? GetLineExtents();
            advance = Instance.GetAdvanceHeight((ushort)glyph, _work) ?? (ascender - descender);
            _verticalAdvances.Add(glyph, advance);
        }

        return advance;
    }

    // hb_ot_get_glyph_v_origins: x is half the horizontal advance; y is VORG's origin, else with vmtx and TrueType
    // outlines the top phantom point, else the glyph centred in the line height by its extents, else the ascender.
    public (float X, float Y) GetVerticalOrigin(int glyph)
    {
        if (_verticalOrigins.TryGetValue(glyph, out (float X, float Y) origin))
        {
            return origin;
        }

        int x = Round(GetHorizontalAdvance(glyph)) / 2;
        float y;
        if (Instance.GetDeclaredVerticalOrigin((ushort)glyph, _work) is { } declared)
        {
            y = Round(declared);
        }
        else if (Instance.GetPhantomTop((ushort)glyph, _work) is { } top)
        {
            y = Round(top);
        }
        else if (UprightLine is { } line)
        {
            y = line.Ascender;
        }
        else
        {
            (int ascender, int descender) = GetLineExtents();
            y = TryGetExtents(glyph, out GlyphExtents extents)
                ? extents.YBearing + ((ascender - descender + extents.Height) >> 1)
                : ascender;
        }

        origin = (x, y);
        _verticalOrigins.Add(glyph, origin);
        return origin;
    }

    // hb_ot_get_glyph_extents for outline fonts: false for a glyph the font does not hold, has no outline source for
    // (bitmap and COLR extents are not read) or whose outline is damaged, as HarfBuzz's reads fail there.
    public bool TryGetExtents(int glyph, out GlyphExtents extents)
    {
        if (!_extents.TryGetValue(glyph, out GlyphExtents? found))
        {
            found = ReadExtents(glyph);
            _extents.Add(glyph, found);
        }

        extents = found.GetValueOrDefault();
        return found.HasValue;
    }

    // roundf.
    private static int Round(float value) => (int)MathF.Round(value, MidpointRounding.AwayFromZero);

    private GlyphExtents? ReadExtents(int glyph)
    {
        FontBounds box;
        try
        {
            if (!Instance.TryGetExtentBox((ushort)glyph, _work, out box))
            {
                return null;
            }
        }
        catch (MalformedFileException)
        {
            return null;
        }

        int xBearing = Round(box.XMin);
        int yBearing = Round(box.YMax);
        return new GlyphExtents(xBearing, yBearing, Round(box.XMax - xBearing), Round(box.YMin - yBearing));
    }

    // hb_font_t::get_h_extents_with_fallback: the ascender and descender, or without them 0.8 em up and the rest down.
    private (int Ascender, int Descender) GetLineExtents()
    {
        if (_lineExtents is { } known)
        {
            return known;
        }

        FontMetrics metrics = Instance.Metrics;
        int ascender = Round(metrics.Ascender);
        int descender = Round(metrics.Descender);
        if (ascender == 0 && descender == 0)
        {
            int upem = Instance.Face.UnitsPerEm;
            ascender = (int)(upem * .8);
            descender = ascender - upem;
        }

        _lineExtents = (ascender, descender);
        return _lineExtents.Value;
    }
}

// hb_glyph_extents_t: the top left corner from the origin, and the size, height going down (negative).
internal readonly record struct GlyphExtents(int XBearing, int YBearing, int Width, int Height);
