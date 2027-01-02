using System.Buffers.Binary;
using Darkraise.Graphics.Text;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;

namespace Darkraise.Web.Fonts;

/// <summary>A font ready to measure and draw with.</summary>
internal sealed class ShapedFont
{
    private readonly float _average;
    private readonly float _xHeight;
    private readonly float _zero;

    internal ShapedFont(FontInstance instance, GlyphStyle style, CancellationToken cancellationToken = default)
        : this(ShapingFont.Create(instance, cancellationToken: cancellationToken), style) { }

    internal ShapedFont(ShapingFont shaping, GlyphStyle style, OutlineStock? outlines = null)
    {
        FontInstance instance = shaping.Instance;
        Shaping = shaping;
        Fallback = new FontFallback([Shaping]);
        Style = style;
        Painter = new GlyphPainter(instance, style, null, outlines);
        Plain = style == GlyphStyle.Regular ? Painter : new GlyphPainter(instance, null, null, outlines);
        UnitsPerEm = instance.Face.UnitsPerEm;
        FontMetrics metrics = instance.Metrics;
        _xHeight = metrics.XHeight is { } height and > 0 ? height : metrics.Ascender / 2f;
        _zero = AdvanceOf('0');
        short average =
            instance.Face.TryGetTable("OS/2", out ReadOnlyMemory<byte> table) && table.Length >= 4
                ? BinaryPrimitives.ReadInt16BigEndian(table.Span[2..])
                : (short)0;
        _average = average != 0 ? average : AdvanceOf('x');
    }

    internal ShapingFont Shaping { get; }

    internal FontFallback Fallback { get; }

    internal GlyphStyle Style { get; }

    internal GlyphPainter Painter { get; }

    /// <summary>The glyphs as the font has them, without the style.</summary>
    internal GlyphPainter Plain { get; }

    internal double UnitsPerEm { get; }

    /// <summary>The glyphs that cannot be drawn.</summary>
    internal HashSet<ushort> Damaged { get; } = [];

    internal FontLineMetrics GetMetrics(float size)
    {
        float scale = (float)(size / UnitsPerEm);
        FontMetrics metrics = Shaping.Instance.Metrics;
        float em = (float)UnitsPerEm;
        return new FontLineMetrics
        {
            Ascent = metrics.Ascender * scale,
            Descent = -metrics.Descender * scale,
            LineGap = metrics.LineGap * scale,
            XHeight = _xHeight * scale,
            CapHeight = (metrics.CapHeight is { } cap and > 0 ? cap : metrics.Ascender) * scale,
            ZeroAdvance = _zero * scale,
            AverageAdvance = _average * scale,
            MaxAdvance = (Shaping.Face.Bounds.XMax - Shaping.Face.Bounds.XMin) * scale,
            UnderlineOffset = -(metrics.UnderlinePosition ?? -em / 10) * scale,
            UnderlineThickness = (metrics.UnderlineThickness ?? em / 20) * scale,
            StrikeoutOffset = (metrics.StrikeoutPosition ?? _xHeight / 2) * scale,
            StrikeoutThickness = (metrics.StrikeoutThickness ?? em / 20) * scale,
        };
    }

    /// <summary>How far letters reach over and, below zero, under the baseline: whole pixels at a size, in font units.</summary>
    internal (float Ascender, float Descender) GetLine(float size)
    {
        (float ascent, float descent) = GetMetrics(size).Whole;
        float units = (float)UnitsPerEm / size;
        return (ascent * units, -descent * units);
    }

    private float AdvanceOf(int codePoint) =>
        Shaping.Face.CharacterMap is { } map && map.TryGetGlyph(codePoint, out ushort glyph)
            ? Shaping.Instance.GetAdvanceWidth(glyph)
            : (float)UnitsPerEm / 2;
}

/// <summary>
/// Glyphs on one baseline, from <paramref name="X"/> on. Those of a run from top to bottom stand upright on a line of their
/// own, <paramref name="Across"/> below the baseline where the line of text is laid out from left to right.
/// </summary>
internal readonly record struct PlacedRun(GlyphRun Run, ShapedFont Font, double X, float Size, double Across = 0);
