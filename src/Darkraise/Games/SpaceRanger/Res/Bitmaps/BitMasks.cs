namespace Darkraise.Games.SpaceRanger.Res.Bitmaps;

public readonly record struct BitMasks(uint Red, uint Green, uint Blue, uint Alpha)
{
    public static readonly BitMasks Rgb565 = new(0xF800u, 0x07E0u, 0x001Fu, 0x0000u);
    public static readonly BitMasks Bgra32 = new(0x00FF0000u, 0x0000FF00u, 0x000000FFu, 0xFF000000u);

    public PixelFormat ToPixelFormat()
    {
        if (this == Rgb565)
        {
            return PixelFormat.Rgb565;
        }
        if (this == Bgra32)
        {
            return PixelFormat.Bgra32;
        }
        return PixelFormat.Unknown;
    }
}
