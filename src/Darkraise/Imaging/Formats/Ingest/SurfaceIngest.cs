using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats.Ingest;

internal static class SurfaceIngest
{
    // Copy a decoded horizontal band (rows [bandY, bandY+rows)) into the surface's tile grid through the
    // one image-wide SurfaceWriter. Band height equals the tile size and bands start on tile-row
    // boundaries, so every tile is touched within exactly one band. Partial right/bottom tiles leave the
    // uncovered columns/rows at the writer's uniform-transparent fill.
    public static void WriteBands(SurfaceWriter writer, ReadOnlySpan<byte> band, int bandY, int rows, int stride, TileFormat fmt)
    {
        int bpp = fmt.BytesPerPixel;
        int tile = TileFormat.TileSize;
        int width = stride / bpp;
        for (int row = 0; row < rows; row++)
        {
            int y = bandY + row;
            int ty = y / tile;
            int iy = y % tile;
            var srcRow = band.Slice(row * stride, stride);
            for (int x0 = 0; x0 < width; x0 += tile)
            {
                int tx = x0 / tile;
                int cols = Math.Min(tile, width - x0);
                var dst = writer.GetTileSpan(new TileIndex(tx, ty));
                srcRow.Slice(x0 * bpp, cols * bpp).CopyTo(dst.Slice(iy * tile * bpp, cols * bpp));
            }
        }
    }

    // Classic EXIF orientation (1-8) decomposed into an exact integer permutation of destination pixels.
    // Gather semantics (destination -> source), verified against the canonical EXIF Row-0/Column-0 table:
    //   dx' = FlipX ? destW-1-dx : dx;  dy' = FlipY ? destH-1-dy : dy;
    //   (sx, sy) = Transpose ? (dy', dx') : (dx', dy')
    // where destination dimensions swap for the transposed values (5-8). Values outside 1-8 fall back to
    // the identity so an out-of-range tag never rotates a valid image.
    //   2 flip-H, 3 rotate-180, 4 flip-V, 5 transpose, 6 rotate-90-CW, 7 transverse, 8 rotate-90-CCW.
    internal static (bool Transpose, bool FlipX, bool FlipY) OrientationTransform(int exif) =>
        exif switch
        {
            1 => (false, false, false),
            2 => (false, true, false),
            3 => (false, true, true),
            4 => (false, false, true),
            5 => (true, false, false),
            6 => (true, true, false),
            7 => (true, true, true),
            8 => (true, false, true),
            _ => (false, false, false),
        };

    // Bakes an EXIF orientation (values 2-8) into the tile grid while copying a source band: each source
    // pixel is scattered to its destination coordinate under the exact integer permutation
    // OrientationTransform selects (transpose/flip-X/flip-Y). The scatter is the forward inverse
    // of that gather:
    //   transpose: dx = flipX ? destW-1-sy : sy;  dy = flipY ? destH-1-sx : sx;
    //   otherwise: dx = flipX ? destW-1-sx : sx;  dy = flipY ? destH-1-sy : sy;
    // The source->destination map is a bijection, so every destination pixel is written exactly once and
    // uncovered partial-tile regions keep the writer's uniform-transparent fill. The destination tile span
    // is cached across the monotonic runs each source row produces (a row for the non-transposed values, a
    // column for the transposed ones), so the scatter costs one tile fetch per 256 pixels, not per pixel.
    public static void WriteBandOriented(
        SurfaceWriter writer,
        ReadOnlySpan<byte> band,
        int bandY,
        int rows,
        int stride,
        TileFormat fmt,
        SizeI destSize,
        bool transpose,
        bool flipX,
        bool flipY
    )
    {
        int bpp = fmt.BytesPerPixel;
        int tile = TileFormat.TileSize;
        int srcWidth = stride / bpp;
        int destW = destSize.Width;
        int destH = destSize.Height;
        int lastTx = -1;
        int lastTy = -1;
        Span<byte> dst = default;
        for (int row = 0; row < rows; row++)
        {
            int sy = bandY + row;
            var srcRow = band.Slice(row * stride, stride);
            for (int sx = 0; sx < srcWidth; sx++)
            {
                int dx,
                    dy;
                if (transpose)
                {
                    dx = flipX ? destW - 1 - sy : sy;
                    dy = flipY ? destH - 1 - sx : sx;
                }
                else
                {
                    dx = flipX ? destW - 1 - sx : sx;
                    dy = flipY ? destH - 1 - sy : sy;
                }
                int tx = dx / tile;
                int ty = dy / tile;
                if (tx != lastTx || ty != lastTy)
                {
                    dst = writer.GetTileSpan(new TileIndex(tx, ty));
                    lastTx = tx;
                    lastTy = ty;
                }
                int di = ((dy % tile) * tile + (dx % tile)) * bpp;
                srcRow.Slice(sx * bpp, bpp).CopyTo(dst.Slice(di, bpp));
            }
        }
    }
}
