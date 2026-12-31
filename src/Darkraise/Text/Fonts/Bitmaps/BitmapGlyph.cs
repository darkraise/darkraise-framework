namespace Darkraise.Text.Fonts.Bitmaps;

// A picture of a glyph drawn for one size. Left and Top are where its top left corner lies from the glyph's origin, in
// pixels, with y pointing up.
internal sealed record BitmapGlyph(
    BitmapGlyphKind Kind,
    ReadOnlyMemory<byte> Data,
    int Width,
    int Height,
    int Left,
    int Top,
    int PpemX,
    int PpemY
);

internal enum BitmapGlyphKind
{
    Png,

    // Four bytes a pixel, blue first, multiplied by the alpha.
    Bgra,

    // One byte a pixel, how much of it the text's colour covers.
    Coverage,
}
