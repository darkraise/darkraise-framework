using System.Runtime.InteropServices;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Documents;

/// <summary>
/// The whole document's composite as a small straight-alpha bitmap (spec §6.2's Navigator). Read one tile at a time
/// and box-averaged as it goes, so a large document never needs a full-size composite in memory.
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
        var columnTarget = new int[sourceWidth];
        for (int x = 0; x < sourceWidth; x++)
            columnTarget[x] = (int)((long)x * width / sourceWidth);

        var canvas = new RectI(0, 0, sourceWidth, sourceHeight);
        const int T = TileFormat.TileSize;
        foreach (var tile in TileMath.TilesCovering(canvas))
        {
            ct.ThrowIfCancellationRequested();
            var region = RectI.Intersect(new RectI(tile.X * T, tile.Y * T, T, T), canvas);
            using var lease = document.Composite.ReadCompositeRegion(revision, pin.Stamp, region, belowNode: null, level: 0, ct);
            var pixels = lease.Pixels;
            for (int y = 0; y < region.Height; y++)
            {
                int rowBase = (int)((long)(region.Y + y) * height / sourceHeight) * width;
                var row = pixels.Slice(y * lease.Stride, region.Width * bytesPerPixel);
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
