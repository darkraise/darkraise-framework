using Darkraise.Text.Fonts;

namespace Darkraise.Layout.Text;

/// <summary>
/// A font that a page brought along (<c>@font-face</c>), at one size. Its file is never given to the system: a painter asks it
/// for the glyphs of a run (<see cref="Place"/>) and for the outline of each (<see cref="WriteGlyph"/>), which has what makes
/// the font bold or slanted where its family has no such face. Used on the page's thread.
/// </summary>
public abstract class PageTextFont
{
    private protected PageTextFont(float size) => Size = size;

    /// <summary>How large an em is drawn, in CSS pixels: the style's font size, times the face's <c>size-adjust</c>.</summary>
    public float Size { get; }

    /// <summary>The line metrics, with the face's overrides.</summary>
    public abstract FontLineMetrics Metrics { get; }

    /// <summary>
    /// What the outlines of the glyphs belong to, by reference: fonts of other sizes that share it have the same outline of a
    /// glyph, so a painter keeps outlines by it and the glyph's number.
    /// </summary>
    public abstract object Outlines { get; }

    /// <summary>Gives the glyphs of a run where they are painted, from left to right.</summary>
    /// <param name="text">The run's text.</param>
    /// <param name="advances">How far each UTF-16 unit of the text advances.</param>
    /// <returns>The glyphs, from the start of the run's baseline; empty when the font cannot set the text after all.</returns>
    public abstract IReadOnlyList<PageGlyph> Place(string text, IReadOnlyList<float> advances);

    /// <summary>Writes the outline of a glyph, of an em of 1 with y pointing down, to be filled by the nonzero rule.</summary>
    /// <param name="glyph">The glyph's number.</param>
    /// <param name="sink">Receives the outline, contour by contour; nothing for a glyph that shows nothing or is damaged.</param>
    public abstract void WriteGlyph(ushort glyph, IGlyphOutlineSink sink);

    /// <summary>Writes the outlines of a whole run, in CSS pixels from the start of its baseline, with y pointing down.</summary>
    /// <param name="text">The run's text.</param>
    /// <param name="advances">How far each UTF-16 unit of the text advances.</param>
    /// <param name="sink">Receives the outlines.</param>
    public void WriteOutline(string text, IReadOnlyList<float> advances, IGlyphOutlineSink sink) =>
        WriteOutline(text, advances, sink, 0);

    internal void WriteOutline(string text, IReadOnlyList<float> advances, IGlyphOutlineSink sink, float left)
    {
        foreach (PageGlyph glyph in Place(text, advances))
            WriteGlyph(glyph.Glyph, new PlacedGlyphSink(sink, Size, left + glyph.X, glyph.Y));
    }
}

/// <summary>A glyph of a <see cref="PageTextFont"/> in a run.</summary>
/// <param name="Glyph">The glyph's number in the font.</param>
/// <param name="X">How far right of the run's start its origin is, in CSS pixels.</param>
/// <param name="Y">How far below the baseline it is, in CSS pixels.</param>
public readonly record struct PageGlyph(ushort Glyph, float X, float Y);

/// <summary>Scales an outline and moves it to its place.</summary>
internal sealed class PlacedGlyphSink(IGlyphOutlineSink sink, float scale, float left, float top) : IGlyphOutlineSink
{
    public void MoveTo(float x, float y) => sink.MoveTo(left + x * scale, top + y * scale);

    public void LineTo(float x, float y) => sink.LineTo(left + x * scale, top + y * scale);

    public void QuadraticTo(float controlX, float controlY, float x, float y) =>
        sink.QuadraticTo(left + controlX * scale, top + controlY * scale, left + x * scale, top + y * scale);

    public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
        sink.CubicTo(
            left + control1X * scale,
            top + control1Y * scale,
            left + control2X * scale,
            top + control2Y * scale,
            left + x * scale,
            top + y * scale
        );

    public void Close() => sink.Close();
}

/// <summary>Characters of a run that one font shows.</summary>
/// <param name="Start">The first UTF-16 unit.</param>
/// <param name="End">The one after the last.</param>
/// <param name="Host">The host's font, which also stands in for one of the page.</param>
/// <param name="Font">The page's font; null where the host's is used.</param>
/// <param name="IsHidden">Whether the characters are not painted yet, because their font is awaited.</param>
internal readonly record struct TextPart(int Start, int End, FontHandle Host, PageTextFont? Font, bool IsHidden);

/// <summary>A measurer that sets text in the fonts of a page too, with the host's measurer for all else.</summary>
internal interface IPageTextMeasurer : ITextMeasurer
{
    /// <summary>Whether the page has a font of its own; without one every handle is the host's.</summary>
    bool HasPageFonts { get; }

    /// <summary>Whether a font came or went since <see cref="Settle"/>.</summary>
    bool HasMoved { get; }

    /// <summary>Whether text of a query may be set in a font that did.</summary>
    bool IsMoved(FontQuery query);

    /// <summary>A layout begins that measures with the fonts there are now.</summary>
    void Settle();

    /// <summary>The host's font for a handle of either kind.</summary>
    FontHandle HostFontOf(FontHandle font);

    /// <summary>The parts of a run by the fonts that show them, in order and without a gap.</summary>
    IReadOnlyList<TextPart> PartsOf(FontHandle font, string text);
}
