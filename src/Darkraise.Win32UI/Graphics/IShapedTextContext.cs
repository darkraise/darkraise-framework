using Darkraise.Layout.Text;

namespace Darkraise.Win32UI.Graphics;

public interface IShapedTextContext
{
    ShapedText Shape(string text, string fontFamily, float emSize, int fontStyle, ReadOnlySpan<TextCluster> clusters);

    // Shapes a run of a web page's text as in its paragraph. The clusters stay in the order of the text; from right to left the
    // first one is the rightmost. A context without that mode shapes the run on its own.
    internal ShapedText Shape(
        string text,
        string fontFamily,
        float emSize,
        int fontStyle,
        ReadOnlySpan<TextCluster> clusters,
        TextRunContext? context
    ) => Shape(text, fontFamily, emSize, fontStyle, clusters);

    void Draw(ShapedText text, float x, float baseline, Color foreground);

    /// <summary>
    /// Draws <paramref name="text"/> as <see cref="Draw"/> does, but as outlines at exactly the positions given, with no
    /// grid fitting: a web page's text, which browsers place at fractional pixels. A context without that mode draws as
    /// <see cref="Draw"/>.
    /// </summary>
    void DrawOutlined(ShapedText text, float x, float baseline, Color foreground) => Draw(text, x, baseline, foreground);

    /// <summary>
    /// Draws the shadow <paramref name="text"/> casts: its shape in <paramref name="color"/> alone, also where a colour font
    /// draws glyphs in colours of their own, blurred by a Gaussian with a standard deviation of
    /// <paramref name="deviation"/> in the drawing's units (half a CSS blur radius; 0 for a sharp shadow). A context without a
    /// blur scatters faint copies of the text instead, with a colour font's glyphs in their own colours.
    /// </summary>
    void DrawShadow(ShapedText text, float x, float baseline, Color color, float deviation) =>
        ScatteredShadow.Draw(this, text, x, baseline, color, deviation);
}

/// <summary>A piece of a shaped text and how far the next piece starts from it.</summary>
public readonly record struct TextCluster(int Utf16Start, int Utf16Length, float Advance)
{
    /// <summary>
    /// Whether the glyphs keep their own width and a wider <see cref="Advance"/> leaves a gap after them, as a web page's
    /// letter spacing does. By default they are stretched to fill it, as a terminal's cells need.
    /// </summary>
    public bool KeepsShape { get; init; }
}
