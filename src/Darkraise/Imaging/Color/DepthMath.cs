using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Color;

public static class DepthMath
{
    public static ushort Expand8To16(byte v) => SampleDepth.Expand8To16(v); // exact, doc 03

    public static byte Reduce16To8(ushort v) => SampleDepth.Reduce16To8(v); // round-nearest

    public static TileFormat ToTileFormat(ColorDepth depth, TileChannels ch) =>
        new(depth == ColorDepth.Bpc8 ? PixelDepth.Unorm8 : PixelDepth.Unorm16, ch);

    public static ColorDepth FromTileFormat(TileFormat f) => f.Depth == PixelDepth.Unorm8 ? ColorDepth.Bpc8 : ColorDepth.Bpc16;
}
