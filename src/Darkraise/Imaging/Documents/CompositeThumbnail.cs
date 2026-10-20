using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Documents;

/// <summary>
/// The whole document's composite as a small straight-alpha bitmap (spec §6.2's Navigator). Read from the coarsest
/// pyramid level that still covers the thumbnail, one cached tile at a time, and box-averaged as it goes, so a large
/// document is neither composited nor averaged at full size.
/// </summary>
public static class CompositeThumbnail
{
    /// <summary>
    /// Renders on a pool thread, fitted inside <paramref name="maxSize"/> on its long edge and never enlarged.
    /// </summary>
    public static Task<ThumbnailBitmap> RenderCompositeThumbnailAsync(
        this Document document,
        int maxSize,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSize, 1);
        return Task.Run(() => Render(document, maxSize, ct), ct);
    }

    private static ThumbnailBitmap Render(Document document, int maxSize, CancellationToken ct)
    {
        // Pinned for the whole read, through PinForComposite so the cache stamp is read first: a concurrent edit
        // releases the previous revision, and its tiles must not be reclaimed mid-read.
        using var pin = document.PinForComposite();
        var revision = pin.Revision;
        int sourceWidth = revision.CanvasSize.Width;
        int sourceHeight = revision.CanvasSize.Height;
        double scale = Math.Min(1.0, (double)maxSize / Math.Max(sourceWidth, sourceHeight));
        int width = Math.Max(1, (int)Math.Round(sourceWidth * scale));
        int height = Math.Max(1, (int)Math.Round(sourceHeight * scale));
        bool wide = revision.Format.Depth == PixelDepth.Unorm16;
        int bytesPerPixel = revision.Format.BytesPerPixel;

        var sums = new long[width * height * 4];
        var counts = new int[width * height];
        int level = LevelFor(sourceWidth, sourceHeight, width, height);
        // Whole level pixels only: the level's last partial column or row would average in pixels beyond the canvas
        // and thin the thumbnail's edge.
        int levelWidth = sourceWidth >> level;
        int levelHeight = sourceHeight >> level;

        var columnTarget = new int[levelWidth];
        for (int x = 0; x < levelWidth; x++)
            columnTarget[x] = (int)((long)x * width / levelWidth);

        var extent = new RectI(0, 0, levelWidth, levelHeight);
        const int T = TileFormat.TileSize;
        int tileStride = T * bytesPerPixel;
        foreach (var tile in TileMath.TilesCovering(extent))
        {
            ct.ThrowIfCancellationRequested();
            var region = RectI.Intersect(new RectI(tile.X * T, tile.Y * T, T, T), extent);
            // The compositor's cache, not ReadCompositeRegion: that refuses every level above 0, and the cache keeps a
            // level the viewport has already built, so a refresh after an edit recomposites only the dirtied tiles.
            using var lease = document.Compositor.CompositeTile(revision, pin.Stamp, level, tile, ct);
            var pixels = lease.Pixels;
            for (int y = 0; y < region.Height; y++)
            {
                int rowBase = (int)((long)(region.Y + y) * height / levelHeight) * width;
                var row = pixels.Slice(y * tileStride, region.Width * bytesPerPixel);
                if (wide)
                {
                    var row16 = MemoryMarshal.Cast<byte, ushort>(row);
                    for (int x = 0; x < region.Width; x++)
                    {
                        int target = rowBase + columnTarget[region.X + x];
                        int o = x * 4;
                        Accumulate(sums, counts, target, row16[o] >> 8, row16[o + 1] >> 8, row16[o + 2] >> 8, row16[o + 3] >> 8);
                    }
                }
                else
                {
                    for (int x = 0; x < region.Width; x++)
                    {
                        int target = rowBase + columnTarget[region.X + x];
                        int o = x * 4;
                        Accumulate(sums, counts, target, row[o], row[o + 1], row[o + 2], row[o + 3]);
                    }
                }
            }
        }

        var bgra = new byte[width * height * 4];
        for (int i = 0; i < counts.Length; i++)
        {
            long alphaSum = sums[(i * 4) + 3];
            if (counts[i] == 0 || alphaSum == 0)
                continue;
            int o = i * 4;
            // Premultiplied sums over the summed alpha give the straight colour of the averaged area.
            bgra[o] = Straight(sums[o], alphaSum);
            bgra[o + 1] = Straight(sums[o + 1], alphaSum);
            bgra[o + 2] = Straight(sums[o + 2], alphaSum);
            bgra[o + 3] = (byte)((alphaSum + (counts[i] / 2)) / counts[i]);
        }

        return new ThumbnailBitmap
        {
            Width = width,
            Height = height,
            Bgra = bgra,
            HasContent = true,
        };
    }

    /// <summary>
    /// The coarsest pyramid level whose whole pixels still cover a <paramref name="width"/> x
    /// <paramref name="height"/> thumbnail on both axes, so every thumbnail pixel gets a sample and none is enlarged;
    /// level 0 for a thumbnail at the canvas's own size.
    /// </summary>
    private static int LevelFor(int sourceWidth, int sourceHeight, int width, int height)
    {
        int level = 0;
        while (
            level < PyramidLevels.MaxLevel
            && (sourceWidth >> (level + 1)) >= width
            && (sourceHeight >> (level + 1)) >= height
        )
            level++;
        return level;
    }

    private static void Accumulate(long[] sums, int[] counts, int target, int b, int g, int r, int a)
    {
        int o = target * 4;
        sums[o] += b;
        sums[o + 1] += g;
        sums[o + 2] += r;
        sums[o + 3] += a;
        counts[target]++;
    }

    private static byte Straight(long premultipliedSum, long alphaSum) =>
        (byte)Math.Min(255, ((premultipliedSum * 255) + (alphaSum / 2)) / alphaSum);
}
