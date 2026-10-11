using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Compositing;

public static class PyramidLevels
{
    public const int MaxLevel = 7;

    public static int SelectLevel(double scale) =>
        scale >= 1.0 ? 0 : Math.Clamp((int)Math.Floor(Math.Log2(1.0 / scale)), 0, MaxLevel);

    public static int LevelCount(SizeI size)
    {
        int levels = 0,
            max = Math.Max(size.Width, size.Height);
        while (max > TileFormat.TileSize && levels < MaxLevel)
        {
            max = (max + 1) / 2;
            levels++;
        }
        return levels;
    }
}
