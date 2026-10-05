namespace Darkraise.Imaging.Primitives;

public enum PixelDepth : byte
{
    Unorm8,
    Unorm16,
}

public enum TileChannels : byte
{
    Bgra,
    Alpha,
}

public readonly record struct TileFormat(PixelDepth Depth, TileChannels Channels)
{
    public const int TileSize = 256;

    public int BytesPerPixel =>
        (Channels == TileChannels.Alpha ? 1 : 4) * (Depth == PixelDepth.Unorm16 ? 2 : 1);

    public int BytesPerTile => BytesPerPixel * TileSize * TileSize;

    public static readonly TileFormat Bgra8 = new(PixelDepth.Unorm8, TileChannels.Bgra);
    public static readonly TileFormat Bgra16 = new(PixelDepth.Unorm16, TileChannels.Bgra);
    public static readonly TileFormat Alpha8 = new(PixelDepth.Unorm8, TileChannels.Alpha);
}

public readonly record struct TileIndex(int X, int Y);

public static class TileMath
{
    public static (int X, int Y) TileCount(SizeI size) =>
        (
            (size.Width + TileFormat.TileSize - 1) / TileFormat.TileSize,
            (size.Height + TileFormat.TileSize - 1) / TileFormat.TileSize
        );

    public static TileIndex[] TilesCovering(RectI region)
    {
        if (region.IsEmpty)
            return [];
        int x0 = region.X / TileFormat.TileSize,
            y0 = region.Y / TileFormat.TileSize;
        int x1 = (region.Right - 1) / TileFormat.TileSize,
            y1 = (region.Bottom - 1) / TileFormat.TileSize;
        var result = new TileIndex[(x1 - x0 + 1) * (y1 - y0 + 1)];
        int i = 0;
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
            result[i++] = new TileIndex(x, y);
        return result;
    }
}
