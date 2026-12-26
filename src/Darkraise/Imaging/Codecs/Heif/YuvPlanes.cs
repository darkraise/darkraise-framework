namespace Darkraise.Imaging.Codecs.Heif;

internal enum YuvLayout
{
    Mono,
    Y420,
    Y422,
    Y444,
}

// One decoded coded image: Y at Width x Height, U and V (absent for Mono) at the layout's chroma size, each row after
// row without padding. Luma and chroma may differ in depth; BitstreamColour is the coded stream's own description,
// null when it states none.
internal sealed record YuvPlanes(
    int Width,
    int Height,
    YuvLayout Layout,
    int LumaDepth,
    int ChromaDepth,
    ushort[] Y,
    ushort[]? U,
    ushort[]? V,
    CicpColour? BitstreamColour,
    bool FullRange
)
{
    public int ChromaWidth =>
        Layout switch
        {
            YuvLayout.Mono => 0,
            YuvLayout.Y444 => Width,
            _ => (Width + 1) / 2,
        };

    public int ChromaHeight =>
        Layout switch
        {
            YuvLayout.Mono => 0,
            YuvLayout.Y420 => (Height + 1) / 2,
            _ => Height,
        };
}
