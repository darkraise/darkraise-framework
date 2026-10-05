using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections;

// Boolean selection algebra with per-byte saturating coverage math (doc 04 §Mask combine math).
public static class MaskCombine
{
    // Serial per-tile loop by design: selections are small, and a nested TileJobs fan-out here would
    // run on a pool worker inside a command's Apply, starving the pool (the nested-fan-out guard is a
    // deferred item). Revisit parallelization once that guard exists.
    internal static MaskSurface Combine(
        MaskSurface a,
        MaskSurface? b,
        SelectionCombineMode mode,
        RectI canvasDomain,
        TileStore store,
        out TileDeltaSet delta
    )
    {
        if (mode == SelectionCombineMode.Replace)
        {
            delta = new TileDeltaSet([], store.Pool);
            return b ?? MaskSurface.CreateUniform(a.Size, 0);
        }

        using var writer = new SurfaceWriter(a.Surface, store);
        foreach (var tile in TileMath.TilesCovering(canvasDomain))
        {
            if (TryUniformCombine(a, b, mode, tile, out ulong u))
            {
                writer.SetUniform(tile, u);
                continue;
            }
            CombineInto(writer.GetTileSpan(tile), b, tile, mode);
        }
        return MaskSurface.FromSurface(writer.Complete(out delta));
    }

    public static RectI TightBounds(MaskSurface mask)
    {
        var surface = mask.Surface;
        int width = mask.Size.Width,
            height = mask.Size.Height;
        int minX = int.MaxValue,
            minY = int.MaxValue,
            maxX = int.MinValue,
            maxY = int.MinValue;

        for (int ty = 0; ty < surface.TilesY; ty++)
        for (int tx = 0; tx < surface.TilesX; tx++)
        {
            var tile = new TileIndex(tx, ty);
            int tileX0 = tx * TileFormat.TileSize;
            int tileY0 = ty * TileFormat.TileSize;
            int scanW = Math.Min(TileFormat.TileSize, width - tileX0);
            int scanH = Math.Min(TileFormat.TileSize, height - tileY0);

            if (surface.TryGetUniform(tile, out ulong uniform))
            {
                if (uniform == 0)
                    continue;
                minX = Math.Min(minX, tileX0);
                minY = Math.Min(minY, tileY0);
                maxX = Math.Max(maxX, tileX0 + scanW - 1);
                maxY = Math.Max(maxY, tileY0 + scanH - 1);
                continue;
            }

            using var lease = surface.ReadTile(tile);
            var px = lease.Pixels;
            for (int y = 0; y < scanH; y++)
            for (int x = 0; x < scanW; x++)
                if (px[(y * TileFormat.TileSize) + x] != 0)
                {
                    int gx = tileX0 + x,
                        gy = tileY0 + y;
                    if (gx < minX)
                        minX = gx;
                    if (gx > maxX)
                        maxX = gx;
                    if (gy < minY)
                        minY = gy;
                    if (gy > maxY)
                        maxY = gy;
                }
        }

        if (maxX < minX)
            return default;
        return new RectI(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    // Uniform-tile fast path: uniform op uniform stays uniform; combining against uniform-0/255
    // short-circuits without a per-pixel pass (doc 04 §Boolean combination & Mask combine math).
    private static bool TryUniformCombine(
        MaskSurface a,
        MaskSurface? b,
        SelectionCombineMode mode,
        TileIndex tile,
        out ulong result
    )
    {
        result = 0;
        bool bUniform = b is null || b.Surface.TryGetUniform(tile, out _);
        ulong bv = b is not null && b.Surface.TryGetUniform(tile, out ulong tv) ? tv : 0ul;
        if (bUniform && mode == SelectionCombineMode.Intersect && bv == 0)
            return true; // ∩ empty ⇒ empty
        if (bUniform && mode == SelectionCombineMode.Add && bv == 255)
        {
            result = 255;
            return true; // ∪ full ⇒ full
        }
        if (!bUniform || !a.Surface.TryGetUniform(tile, out ulong av))
            return false; // needs a per-pixel pass
        result = mode switch
        {
            SelectionCombineMode.Add => Math.Min(av + bv, 255ul),
            SelectionCombineMode.Subtract => av > bv ? av - bv : 0ul,
            SelectionCombineMode.Intersect => Math.Min(av, bv),
            _ => bv,
        };
        return true;
    }

    // dst enters holding a's bytes (SurfaceWriter seeds it from a's tile); combine b's coverage in
    // place. b absent (null) or outside its stored domain contributes 0.
    private static void CombineInto(
        Span<byte> dst,
        MaskSurface? b,
        TileIndex tile,
        SelectionCombineMode mode
    )
    {
        if (b is not null && !b.Surface.TryGetUniform(tile, out _))
        {
            using var lease = b.Surface.ReadTile(tile);
            var bs = lease.Pixels;
            for (int p = 0; p < dst.Length; p++)
                dst[p] = CombineByte(dst[p], bs[p], mode);
            return;
        }
        byte bv = b is not null && b.Surface.TryGetUniform(tile, out ulong u) ? (byte)u : (byte)0;
        for (int p = 0; p < dst.Length; p++)
            dst[p] = CombineByte(dst[p], bv, mode);
    }

    private static byte CombineByte(byte av, byte bv, SelectionCombineMode mode) =>
        mode switch
        {
            SelectionCombineMode.Add => (byte)Math.Min(av + bv, 255),
            SelectionCombineMode.Subtract => (byte)Math.Max(av - bv, 0),
            SelectionCombineMode.Intersect => Math.Min(av, bv),
            _ => bv,
        };
}
