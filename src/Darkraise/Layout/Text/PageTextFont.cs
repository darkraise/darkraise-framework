using Darkraise.Layout.Painting;
using Darkraise.Text.Fonts;

namespace Darkraise.Layout.Text;

/// <summary>
/// A font that a page brought along (<c>@font-face</c>), at one size. Its file is never given to the system: a painter asks it
/// for the glyphs of a run (<see cref="Place(string, TextRunContext?, IReadOnlyList{float})"/>) and for the outline of each (<see cref="WriteGlyph"/>), which has what makes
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
    public IReadOnlyList<PageGlyph> Place(string text, IReadOnlyList<float> advances) => Place(text, null, advances);

    /// <summary>Gives the glyphs of a run as in its paragraph where they are painted, from left to right.</summary>
    /// <param name="text">The run's text, in the order it is read.</param>
    /// <param name="context">The run's <see cref="TextRunItem.Context"/>; null for a run from left to right on its own.</param>
    /// <param name="advances">How far each UTF-16 unit of the text advances.</param>
    /// <returns>The glyphs, from the left end of the run's baseline; empty when the font cannot set the text after all.</returns>
    public abstract IReadOnlyList<PageGlyph> Place(string text, TextRunContext? context, IReadOnlyList<float> advances);

    /// <summary>Writes the outline of a glyph, of an em of 1 with y pointing down, to be filled by the nonzero rule.</summary>
    /// <param name="glyph">The glyph's number.</param>
    /// <param name="sink">Receives the outline, contour by contour; nothing for a glyph that shows nothing or is damaged.</param>
    public abstract void WriteGlyph(ushort glyph, IGlyphOutlineSink sink);

    /// <summary>
    /// Whether a glyph has colours of its own or is a picture, which its outline does not say: it is drawn from
    /// <see cref="DrawGlyph"/>.
    /// </summary>
    /// <param name="glyph">The glyph's number.</param>
    public abstract bool IsPicture(ushort glyph);

    /// <summary>Draws a glyph with its own colours.</summary>
    /// <param name="glyph">The glyph's number.</param>
    /// <param name="scale">How many pixels a CSS pixel has.</param>
    /// <param name="color">The text's colour, for the parts that take it. The caller applies its alpha to the whole.</param>
    /// <returns>The picture, its place from the glyph's origin; null for a glyph that shows nothing or is damaged.</returns>
    public abstract PageTextPicture? DrawGlyph(ushort glyph, float scale, DisplayColor color);

    /// <summary>Draws the shadow of glyphs: their shape in one colour, colour glyphs too, under a Gaussian blur.</summary>
    /// <param name="glyphs">The glyphs.</param>
    /// <param name="scale">How many pixels a CSS pixel has; a large shadow has fewer.</param>
    /// <param name="color">The shadow's colour.</param>
    /// <param name="deviation">The blur's standard deviation in CSS pixels, half of CSS's radius; 0 for a sharp shadow.</param>
    /// <returns>The picture, its place from the start of the run's baseline; null where there is nothing to show.</returns>
    public abstract PageTextPicture? DrawShadow(
        IReadOnlyList<PageGlyph> glyphs,
        float scale,
        DisplayColor color,
        float deviation
    );

    /// <summary>Writes the outlines of a whole run, in CSS pixels from the start of its baseline, with y pointing down.</summary>
    /// <param name="text">The run's text.</param>
    /// <param name="advances">How far each UTF-16 unit of the text advances.</param>
    /// <param name="sink">Receives the outlines; those past two million points, which no line of a real font has, are left out.</param>
    public void WriteOutline(string text, IReadOnlyList<float> advances, IGlyphOutlineSink sink) =>
        WriteOutline(text, null, advances, sink);

    /// <summary>
    /// Writes the outlines of a whole run as in its paragraph, in CSS pixels from the left end of its baseline, with y pointing
    /// down.
    /// </summary>
    /// <param name="text">The run's text, in the order it is read.</param>
    /// <param name="context">The run's <see cref="TextRunItem.Context"/>; null for a run from left to right on its own.</param>
    /// <param name="advances">How far each UTF-16 unit of the text advances.</param>
    /// <param name="sink">Receives the outlines; those past two million points, which no line of a real font has, are left out.</param>
    public void WriteOutline(string text, TextRunContext? context, IReadOnlyList<float> advances, IGlyphOutlineSink sink) =>
        WriteOutline(text, context, advances, sink, 0, 0, MostPoints);

    // A font may give each of its glyphs as many points as one may have.
    internal const int MostPoints = 1 << 21;

    /// <summary>Writes the outlines until they have a number of points, and gives how many they have.</summary>
    internal int WriteOutline(
        string text,
        TextRunContext? context,
        IReadOnlyList<float> advances,
        IGlyphOutlineSink sink,
        float left,
        float top,
        int most
    )
    {
        int points = 0;
        foreach (PageGlyph glyph in Place(text, context, advances))
        {
            if (points >= most)
                break;
            var placed = new PlacedGlyphSink(sink, Size, left + glyph.X, top + glyph.Y, glyph.IsUpright);
            WriteGlyph(glyph.Glyph, placed);
            points += placed.Points;
        }
        return points;
    }
}

/// <summary>A glyph of a <see cref="PageTextFont"/> in a run.</summary>
/// <param name="Glyph">The glyph's number in the font.</param>
/// <param name="X">How far right of the run's start its origin is, in CSS pixels.</param>
/// <param name="Y">How far below the baseline it is, in CSS pixels.</param>
public readonly record struct PageGlyph(ushort Glyph, float X, float Y)
{
    // Whether it stands upright on a line that is turned to the right, and so is turned back about its origin. Only a run in
    // TextRunContext.Upright has such glyphs.
    internal bool IsUpright { get; init; }
}

/// <summary>Text drawn as pixels, which are stretched over a place: rows top down, BGRA, premultiplied.</summary>
/// <param name="Bounds">Where it is drawn, in CSS pixels.</param>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="Pixels">Four bytes per pixel: blue, green, red and alpha, the colours multiplied by alpha.</param>
public readonly record struct PageTextPicture(DisplayRect Bounds, int Width, int Height, byte[] Pixels);

/// <summary>Scales an outline and moves it to its place, turned to the left where it is that of an upright letter.</summary>
internal sealed class PlacedGlyphSink(IGlyphOutlineSink sink, float scale, float left, float top, bool isTurned = false)
    : IGlyphOutlineSink
{
    internal int Points { get; private set; }

    public void MoveTo(float x, float y)
    {
        Points++;
        sink.MoveTo(X(x, y), Y(x, y));
    }

    public void LineTo(float x, float y)
    {
        Points++;
        sink.LineTo(X(x, y), Y(x, y));
    }

    public void QuadraticTo(float controlX, float controlY, float x, float y)
    {
        Points += 2;
        sink.QuadraticTo(X(controlX, controlY), Y(controlX, controlY), X(x, y), Y(x, y));
    }

    public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y)
    {
        Points += 3;
        sink.CubicTo(
            X(control1X, control1Y),
            Y(control1X, control1Y),
            X(control2X, control2Y),
            Y(control2X, control2Y),
            X(x, y),
            Y(x, y)
        );
    }

    private float X(float x, float y) => left + (isTurned ? y : x) * scale;

    private float Y(float x, float y) => top + (isTurned ? -x : y) * scale;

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

    /// <summary>Another number once text may look other than before in a font that a handle stands for.</summary>
    int Version { get; }

    /// <summary>A layout begins that measures with the fonts there are now.</summary>
    void Settle();

    /// <summary>The host's font for a handle of either kind.</summary>
    FontHandle HostFontOf(FontHandle font);

    /// <summary>The parts of a run by the fonts that show them, in the order of the text and without a gap.</summary>
    IReadOnlyList<TextPart> PartsOf(FontHandle font, string text);
}
