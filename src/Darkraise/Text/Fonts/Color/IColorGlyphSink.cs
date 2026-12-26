namespace Darkraise.Text.Fonts.Color;

// Receives the drawing of a colour glyph. Every push has its pop.
internal interface IColorGlyphSink
{
    void PushTransform(in FontMatrix matrix);

    void PopTransform();

    // Draws inside a glyph's outline alone.
    void PushClip(ushort glyphId);

    void PushClip(FontBounds box);

    void PopClip();

    // Starts a picture of its own, which PopLayer puts on the one before it.
    void PushLayer(ColorCompositeMode mode);

    void PopLayer(ColorCompositeMode mode);

    // Fills all that the clips leave.
    void Fill(ColorFill fill);

    // Fills a glyph's outline; the matrix places the fill in it.
    void Fill(ushort glyphId, in FontMatrix matrix, ColorFill fill);
}
