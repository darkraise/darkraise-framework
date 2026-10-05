using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Ops.Paint;

public enum SampleScope : byte
{
    ActiveLayer,
    Composite,
}

public enum SampleAverage : byte
{
    Point,
    Average3x3,
    Average5x5,
}

public static class ColorSampler
{
    public static ColorRgba? Sample(
        DocumentRevision revision,
        int stamp,
        CompositeSampler composite,
        PointD documentPoint,
        SampleScope scope,
        SampleAverage average,
        LayerId? activeLayer = null
    )
    {
        if (scope == SampleScope.ActiveLayer && activeLayer is null)
            throw new ArgumentException(
                "activeLayer is required for SampleScope.ActiveLayer.",
                nameof(activeLayer)
            );

        int radius = average switch
        {
            SampleAverage.Average5x5 => 2,
            SampleAverage.Average3x3 => 1,
            _ => 0,
        };
        // Document coordinates are continuous; the window is centered on the containing pixel index
        // (doc 05 §pixel addressing), so 1.5 addresses pixel 1, not a boundary between 1 and 2.
        int cx = (int)Math.Floor(documentPoint.X);
        int cy = (int)Math.Floor(documentPoint.Y);
        var window = new RectI(cx - radius, cy - radius, 2 * radius + 1, 2 * radius + 1);
        var canvas = new RectI(0, 0, revision.CanvasSize.Width, revision.CanvasSize.Height);
        var region = RectI.Intersect(window, canvas);
        if (region.IsEmpty)
            return null;

        return scope == SampleScope.Composite
            ? SampleComposite(revision, stamp, composite, region)
            : SampleActiveLayer(revision, region, activeLayer!.Value);
    }

    private static ColorRgba? SampleComposite(
        DocumentRevision revision,
        int stamp,
        CompositeSampler composite,
        RectI region
    )
    {
        using var lease = composite.ReadCompositeRegion(revision, stamp, region, ct: default);
        int bpp = lease.Format.BytesPerPixel;
        bool is16 = lease.Format.Depth == PixelDepth.Unorm16;
        long sumB = 0,
            sumG = 0,
            sumR = 0,
            sumA = 0;
        for (int y = 0; y < region.Height; y++)
        {
            int rowOffset = y * lease.Stride;
            for (int x = 0; x < region.Width; x++)
                Accumulate(
                    lease.Pixels.Slice(rowOffset + x * bpp, bpp),
                    is16,
                    ref sumB,
                    ref sumG,
                    ref sumR,
                    ref sumA
                );
        }
        return ToColor(sumB, sumG, sumR, sumA, region.Width * region.Height);
    }

    private static ColorRgba? SampleActiveLayer(
        DocumentRevision revision,
        RectI canvasRegion,
        LayerId activeLayer
    )
    {
        if (revision.FindLayer(activeLayer) is not RasterLayer layer)
            return null;

        var surface = layer.Surface;
        var localRegion = RectI.Intersect(
            new RectI(
                canvasRegion.X - layer.Offset.X,
                canvasRegion.Y - layer.Offset.Y,
                canvasRegion.Width,
                canvasRegion.Height
            ),
            new RectI(0, 0, surface.Size.Width, surface.Size.Height)
        );
        if (localRegion.IsEmpty)
            return null;

        int bpp = surface.Format.BytesPerPixel;
        bool is16 = surface.Format.Depth == PixelDepth.Unorm16;
        const int tileSize = TileFormat.TileSize;
        long sumB = 0,
            sumG = 0,
            sumR = 0,
            sumA = 0;
        int count = 0;

        foreach (var tile in TileMath.TilesCovering(localRegion))
        {
            var tileRect = new RectI(tile.X * tileSize, tile.Y * tileSize, tileSize, tileSize);
            var overlap = RectI.Intersect(tileRect, localRegion);
            if (overlap.IsEmpty)
                continue;
            using var lease = surface.ReadTile(tile);
            for (int y = overlap.Y; y < overlap.Bottom; y++)
            for (int x = overlap.X; x < overlap.Right; x++)
            {
                int inner = ((y - tileRect.Y) * tileSize + (x - tileRect.X)) * bpp;
                Accumulate(
                    lease.Pixels.Slice(inner, bpp),
                    is16,
                    ref sumB,
                    ref sumG,
                    ref sumR,
                    ref sumA
                );
                count++;
            }
        }

        return count == 0 ? null : ToColor(sumB, sumG, sumR, sumA, count);
    }

    private static void Accumulate(
        ReadOnlySpan<byte> pixel,
        bool is16,
        ref long sumB,
        ref long sumG,
        ref long sumR,
        ref long sumA
    )
    {
        if (!is16)
        {
            sumB += pixel[0];
            sumG += pixel[1];
            sumR += pixel[2];
            sumA += pixel[3];
            return;
        }
        var channels = MemoryMarshal.Cast<byte, ushort>(pixel);
        sumB += DepthMath.Reduce16To8(channels[0]);
        sumG += DepthMath.Reduce16To8(channels[1]);
        sumR += DepthMath.Reduce16To8(channels[2]);
        sumA += DepthMath.Reduce16To8(channels[3]);
    }

    private static ColorRgba ToColor(long sumB, long sumG, long sumR, long sumA, int count) =>
        new(
            (byte)((sumR + count / 2) / count),
            (byte)((sumG + count / 2) / count),
            (byte)((sumB + count / 2) / count),
            (byte)((sumA + count / 2) / count)
        );
}
