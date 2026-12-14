using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Color;

/// <summary>Conversions between 8-bit and 16-bit samples and between colour depths and tile formats.</summary>
public static class DepthMath
{
    /// <summary>Widens an 8-bit sample to 16 bits exactly (the value times 257).</summary>
    /// <param name="v">The 8-bit sample.</param>
    public static ushort Expand8To16(byte v) => SampleDepth.Expand8To16(v); // exact, doc 03

    /// <summary>Narrows a 16-bit sample to the nearest 8-bit value.</summary>
    /// <param name="v">The 16-bit sample.</param>
    public static byte Reduce16To8(ushort v) => SampleDepth.Reduce16To8(v); // round-nearest

    /// <summary>The tile format of a depth and a channel layout.</summary>
    /// <param name="depth">The colour depth.</param>
    /// <param name="ch">The tile channels.</param>
    public static TileFormat ToTileFormat(ColorDepth depth, TileChannels ch) =>
        new(depth == ColorDepth.Bpc8 ? PixelDepth.Unorm8 : PixelDepth.Unorm16, ch);

    /// <summary>The colour depth of a tile format: 8 bits for <c>Unorm8</c>, 16 bits otherwise.</summary>
    /// <param name="f">The tile format.</param>
    public static ColorDepth FromTileFormat(TileFormat f) => f.Depth == PixelDepth.Unorm8 ? ColorDepth.Bpc8 : ColorDepth.Bpc16;
}
