using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Kernels;

/// <summary>
/// Rewrites a surface's pixels through a <see cref="ColorTransform"/> (FR-COLR-02, doc 03 §Assign and
/// Convert). Mirrors <see cref="DepthConvert"/> tile for tile, including its deferred ownership
/// handoff: the converted surface is adopted by a revision created later in the same command, so the
/// delta goes to <paramref name="recordDelta"/> rather than being settled here.
/// </summary>
internal static class ColorConvert
{
    public static TileSurface Convert(
        TileSurface src,
        ColorTransform transform,
        TileStore store,
        Action<TileDeltaSet> recordDelta,
        CancellationToken ct
    )
    {
        var dst = TileSurface.CreateUniform(src.Size, src.Format, 0ul, store);
        using var writer = new SurfaceWriter(dst, store);
        int pixelsPerTile = TileFormat.TileSize * TileFormat.TileSize;
        for (int ty = 0; ty < src.TilesY; ty++)
        for (int tx = 0; tx < src.TilesX; tx++)
        {
            ct.ThrowIfCancellationRequested();
            var index = new TileIndex(tx, ty);
            using var lease = src.ReadTile(index);
            transform.Transform(lease.Pixels, writer.GetTileSpan(index), pixelsPerTile);
        }

        var result = writer.Complete(out var delta);
        recordDelta(delta);
        return result;
    }
}
