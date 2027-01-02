using Darkraise.Text.Fonts;

namespace Darkraise.Layout.Text;

/// <summary>
/// Measures text for layout: resolves a font query to a font, gives its line metrics, and gives the caret offsets of a
/// run of text set in it. Layout calls it once per run of text in one style, then breaks lines on the offsets.
/// </summary>
public interface ITextMeasurer
{
    /// <summary>Resolves a font query to the font the measurer sets text in.</summary>
    /// <param name="query">The families, size, weight and slant asked for.</param>
    /// <returns>A handle that stays valid as long as the measurer, with a value from 0: the others are those of pages' fonts.</returns>
    FontHandle ResolveFont(FontQuery query);

    /// <summary>Gets a font's line metrics, in CSS pixels.</summary>
    /// <param name="font">A handle this measurer returned.</param>
    /// <returns>The metrics.</returns>
    FontLineMetrics GetMetrics(FontHandle font);

    /// <summary>Measures a run of text set in one font, left to right, with no letter or word spacing.</summary>
    /// <param name="font">A handle this measurer returned.</param>
    /// <param name="text">The text, after white-space processing.</param>
    /// <param name="caretOffsets">
    /// Receives <c>text.Length + 1</c> offsets in CSS pixels: the caret position before each UTF-16 unit and, last, the
    /// run's advance. A unit inside a cluster gets the offset of the cluster's start.
    /// </param>
    /// <param name="metrics">The line metrics of the fonts the run used.</param>
    /// <exception cref="ArgumentException"><paramref name="caretOffsets"/> is shorter than <c>text.Length + 1</c>.</exception>
    void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics);

    /// <summary>
    /// Measures a run as in its paragraph: from right to left where the context says so, and with the letter forms that join what
    /// is beside the run. By default the run is measured on its own, as without a context.
    /// </summary>
    /// <param name="font">A handle this measurer returned.</param>
    /// <param name="text">The run alone, in the order it is read, after white-space processing.</param>
    /// <param name="context">The run's direction and surroundings; null for a run from left to right on its own.</param>
    /// <param name="caretOffsets">
    /// Receives <c>text.Length + 1</c> offsets in CSS pixels from where the run begins, its right edge if it is set from right to
    /// left: they grow in the order the text is read, whatever the direction.
    /// </param>
    /// <param name="metrics">The line metrics of the fonts the run used.</param>
    /// <exception cref="ArgumentException"><paramref name="caretOffsets"/> is shorter than <c>text.Length + 1</c>.</exception>
    void MeasureRun(
        FontHandle font,
        ReadOnlySpan<char> text,
        TextRunContext? context,
        Span<float> caretOffsets,
        out FontLineMetrics metrics
    ) => MeasureRun(font, text, caretOffsets, out metrics);

    // Whether the measurer sets runs whose letters stand upright one below the other.
    internal bool ShapesVertically => false;

    /// <summary>
    /// Writes the outlines of a run of text set in one font, for text drawn as shapes, as an inline svg's is: in CSS pixels
    /// from the start of its baseline, with y pointing down.
    /// </summary>
    /// <param name="font">A handle this measurer returned.</param>
    /// <param name="text">The text.</param>
    /// <param name="advances">How far each UTF-16 unit of the text advances, letter and word spacing included.</param>
    /// <param name="sink">Receives the outlines, contour by contour.</param>
    /// <returns>False when the measurer gives no outlines, the default: such text is not drawn.</returns>
    bool TryWriteOutline(FontHandle font, string text, IReadOnlyList<float> advances, IGlyphOutlineSink sink) => false;

    /// <summary>
    /// Writes the outlines of a run as in its paragraph, from the left end of its baseline. By default they are those of the run
    /// on its own, as without a context.
    /// </summary>
    /// <param name="font">A handle this measurer returned.</param>
    /// <param name="text">The run alone, in the order it is read.</param>
    /// <param name="context">The context the run was measured with; null for a run from left to right on its own.</param>
    /// <param name="advances">How far each UTF-16 unit of the text advances, letter and word spacing included.</param>
    /// <param name="sink">Receives the outlines, contour by contour.</param>
    /// <returns>False when the measurer gives no outlines, the default: such text is not drawn.</returns>
    bool TryWriteOutline(
        FontHandle font,
        string text,
        TextRunContext? context,
        IReadOnlyList<float> advances,
        IGlyphOutlineSink sink
    ) => TryWriteOutline(font, text, advances, sink);

    /// <summary>
    /// Whether a family is installed and shows a character. A page that names a font of its own after the family sets the
    /// characters in that one which the family does not show.
    /// </summary>
    /// <param name="family">The family as the page names it, a generic one never.</param>
    /// <param name="codePoint">The character.</param>
    /// <returns>False also when the measurer cannot tell, the default.</returns>
    bool HasCharacter(string family, int codePoint) => false;

    /// <summary>Resolves one installed font by its own name, as <c>local()</c> of a page's font names it.</summary>
    /// <param name="name">The full name or the PostScript name, such as <c>Open Sans Bold</c>.</param>
    /// <param name="size">The size in CSS pixels.</param>
    /// <returns>The font, or null when it is not installed or the measurer cannot tell, the default.</returns>
    FontHandle? ResolveInstalled(string name, float size) => null;
}
