using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;

namespace Darkraise.Web.Fonts;

/// <summary>A face of a page at a size, with the settings of a style.</summary>
internal sealed partial class ShapedPageFont : PageTextFont
{
    // Longer text is shaped in parts, between which the page's time is looked at.
    private const int PartLength = 4096;

    // What a unit costs in steps: looking up a font's rules takes longer than visiting a node.
    private const int StepsPerUnit = 8;

    // A bold made from a complicated outline.
    private static readonly TimeSpan OutlineTime = TimeSpan.FromMilliseconds(250);

    private readonly ShapedFont _font;
    private readonly PageFontFace _face;
    private readonly PageFonts _owner;
    private readonly FontFeature[] _features;
    private readonly FontLineMetrics _metrics;
    private readonly float _measured;

    internal ShapedPageFont(PageFonts owner, PageFontFace face, ShapedFont font, float size, string features)
        : base(size)
    {
        (_owner, _face, _font) = (owner, face, font);
        _features =
        [
            .. FontTraits
                .Read(features)
                .Select(setting => new FontFeature(setting.Tag, (uint)Math.Clamp(setting.Value, 0, ushort.MaxValue))),
        ];
        FontLineMetrics metrics = font.GetMetrics(size);
        _measured = owner.Measured(size);
        _metrics = owner.Lines(Overridden(metrics, face, size));
    }

    public override FontLineMetrics Metrics => _metrics;

    public override object Outlines => _font;

    internal static FontLineMetrics Overridden(FontLineMetrics metrics, PageFontFace face, float size) =>
        metrics with
        {
            Ascent = face.Ascent * size ?? metrics.Ascent,
            Descent = face.Descent * size ?? metrics.Descent,
            LineGap = face.LineGap * size ?? metrics.LineGap,
        };

    /// <summary>
    /// Whether the font sets a character: by a glyph of its own, or as shaping does without one, which makes a space of any
    /// width from U+0020 and a hyphen that does not break from U+2010.
    /// </summary>
    internal bool HasGlyph(int codePoint) =>
        _font.Shaping.HasGlyph(codePoint)
        || UnicodeFunctions.SpaceFallbackType(codePoint) != SpaceType.NotSpace && _font.Shaping.HasGlyph(' ')
        || codePoint == 0x2011 && _font.Shaping.HasGlyph(0x2010);

    /// <summary>Gives the offsets of a text's units and its width; false when the font cannot set it.</summary>
    internal bool TryMeasure(ReadOnlySpan<char> text, Span<float> carets)
    {
        carets.Clear();
        float left = 0;
        try
        {
            for (int start = 0; start < text.Length; )
            {
                int end = PartEnd(text, start);
                ReadOnlySpan<char> part = text[start..end];
                Span<float> offsets = carets[start..(end + 1)];
                ShapedText.Measure(Shape(part.ToString()), _measured, part, offsets);
                foreach (ref float offset in offsets)
                    offset += left;
                left = offsets[^1];
                start = end;
            }
            return true;
        }
        catch (FileFormatException e)
        {
            _owner.Break(_face, e.Message);
            return false;
        }
    }

    public override IReadOnlyList<PageGlyph> Place(string text, IReadOnlyList<float> advances)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(advances);
        if (Size <= 0 || PageFonts.IsBroken(_face))
            return [];
        var glyphs = new List<PageGlyph>(text.Length);
        float[] all = [.. advances];
        float left = 0;
        try
        {
            for (int start = 0; start < text.Length; )
            {
                int end = PartEnd(text, start);
                var part = new ArraySegment<float>(all, start, end - start);
                foreach (PlacedRun run in ShapedText.Place(Shape(text[start..end]), Size, part))
                {
                    double scale = run.Size / run.Font.UnitsPerEm,
                        x = left + run.X;
                    foreach (ShapedGlyph glyph in run.Run.Glyphs.Span)
                    {
                        glyphs.Add(
                            new PageGlyph(glyph.GlyphId, (float)(x + glyph.XOffset * scale), (float)(-glyph.YOffset * scale))
                        );
                        x += glyph.XAdvance * scale;
                    }
                }
                foreach (float advance in part)
                    left += advance;
                start = end;
            }
        }
        catch (FileFormatException e)
        {
            _owner.Break(_face, e.Message);
            return [];
        }
        return glyphs;
    }

    public override void WriteGlyph(ushort glyph, IGlyphOutlineSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        if (OutlineOf(glyph) is { } outline)
            ShapedText.WriteOutline(outline, Imaging.Primitives.Matrix3x2D.Identity, sink);
    }

    private GraphicsPath? OutlineOf(ushort glyph)
    {
        if (_font.Damaged.Contains(glyph))
            return null;
        try
        {
            using var late = new CancellationTokenSource(OutlineTime);
            return _font.Painter.GetOutline(glyph, late.Token);
        }
        catch (Exception e) when (e is FileFormatException or OperationCanceledException)
        {
            _font.Damaged.Add(glyph);
            return null;
        }
    }

    private IEnumerable<(GlyphRun Run, ShapedFont Font)> Shape(string text)
    {
        _owner.Step(StepsPerUnit * text.Length);
        string shown = ShapedText.WithoutControls(text);
        return TextBlock
            .Create(shown, [new TextStyleRun(0, shown.Length, _font.Fallback, Size, _features, null)], BidiDirection.LeftToRight)
            .BreakLines(float.MaxValue, LineOverflow.Overflow)
            .SelectMany(line => line.Runs)
            .Select(run => (run.Run, _font));
    }

    // The end of a word where there is one.
    private static int PartEnd(ReadOnlySpan<char> text, int start)
    {
        if (text.Length - start <= PartLength)
            return text.Length;
        int space = text.Slice(start, PartLength).LastIndexOf(' ');
        int end = start + (space >= 0 ? space + 1 : PartLength);
        return char.IsLowSurrogate(text[end]) && end - start > 1 ? end - 1 : end;
    }
}
