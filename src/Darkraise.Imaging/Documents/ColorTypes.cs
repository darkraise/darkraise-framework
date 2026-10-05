using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Documents;

public enum BackgroundFillKind
{
    White,
    Transparent,
    Color,
}

public readonly record struct BackgroundFill(BackgroundFillKind Kind, uint ColorBgra = 0)
{
    public static BackgroundFill White => new(BackgroundFillKind.White);
    public static BackgroundFill Transparent => new(BackgroundFillKind.Transparent);

    public static BackgroundFill Color(uint bgra) => new(BackgroundFillKind.Color, bgra);
}

internal static class ColorMapping
{
    public static TileFormat ToTileFormat(ColorDepth depth) =>
        depth == ColorDepth.Bpc16 ? TileFormat.Bgra16 : TileFormat.Bgra8;

    public static ulong ResolveFill(BackgroundFill bg, TileFormat fmt)
    {
        bool wide = fmt.Depth == PixelDepth.Unorm16;
        return bg.Kind switch
        {
            BackgroundFillKind.Transparent => 0ul,
            BackgroundFillKind.White => wide ? 0xFFFF_FFFF_FFFF_FFFFul : 0xFFFF_FFFFul,
            _ => wide ? Widen8To16(bg.ColorBgra) : bg.ColorBgra, // doc 03 owns exact ×257 conversion
        };
    }

    private static ulong Widen8To16(uint bgra)
    {
        ulong r = 0;
        for (int i = 0; i < 4; i++)
        {
            ulong ch = (bgra >> (i * 8)) & 0xFF;
            r |= (ch * 257) << (i * 16);
        }
        return r;
    }
}
