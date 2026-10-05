using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Viewports;

// FR-SEL-08's overlay (doc 04 §Quick Mask): the configured colour over the premultiplied BGRA8 frame,
// weighted by (255 − mask)/255, so unselected pixels show it fully and selected ones not at all. Each output
// pixel samples the full-resolution mask directly rather than scaling a pyramid pixel up, which would put
// every block's corner value on a feathered edge.
internal static class QuickMaskOverlay
{
    public static void Blend(
        QuickMaskState quickMask,
        SizeI canvas,
        ViewportSpec spec,
        byte[] buffer,
        int stride,
        RectI region,
        CancellationToken ct
    )
    {
        const int outBpp = 4;
        if (stride < outBpp)
            return;
        int x0 = Math.Max(0, region.X);
        int x1 = Math.Min(Math.Min(region.Right, spec.OutputPixels.Width), stride / outBpp);
        int y0 = Math.Max(0, region.Y);
        int y1 = Math.Min(
            Math.Min(region.Bottom, spec.OutputPixels.Height),
            buffer.Length / stride
        );
        if (x1 <= x0 || y1 <= y0)
            return;

        float opacity = Math.Clamp(quickMask.OverlayOpacity, 0f, 1f);
        Span<int> weight = stackalloc int[256];
        for (int m = 0; m < 256; m++)
            weight[m] = (int)((opacity * (255 - m)) + 0.5f);
        int cb = quickMask.OverlayColor.B,
            cg = quickMask.OverlayColor.G,
            cr = quickMask.OverlayColor.R;

        var surface = quickMask.Mask.Surface;
        double invScale = 1.0 / spec.Scale;
        var leases = new Dictionary<TileIndex, TileReadLease>();
        try
        {
            for (int oy = y0; oy < y1; oy++)
            {
                ct.ThrowIfCancellationRequested();
                int dy = (int)Math.Floor(spec.DocumentRect.Y + (oy * invScale));
                if ((uint)dy >= (uint)canvas.Height)
                    continue;
                var current = new TileIndex(int.MinValue, int.MinValue);
                int uniform = -1;
                TileReadLease? lease = null;
                int row = oy * stride;
                for (int ox = x0; ox < x1; ox++)
                {
                    int dx = (int)Math.Floor(spec.DocumentRect.X + (ox * invScale));
                    if ((uint)dx >= (uint)canvas.Width)
                        continue;
                    var tile = new TileIndex(dx >> 8, dy >> 8);
                    if (tile != current)
                    {
                        current = tile;
                        // A uniform tile may belong to a store-less MaskSurface.CreateUniform, whose ReadTile
                        // would dereference a null store.
                        if (surface.TryGetUniform(tile, out var value))
                        {
                            uniform = (byte)value;
                            lease = null;
                        }
                        else
                        {
                            uniform = -1;
                            if (!leases.TryGetValue(tile, out lease))
                            {
                                lease = surface.ReadTile(tile);
                                leases[tile] = lease;
                            }
                        }
                    }
                    int mask =
                        uniform >= 0 ? uniform : lease!.Pixels[((dy & 255) << 8) | (dx & 255)];
                    int a = weight[mask];
                    if (a == 0)
                        continue;
                    int keep = 255 - a;
                    int p = row + (ox * outBpp);
                    buffer[p] = (byte)(((buffer[p] * keep) + (cb * a) + 127) / 255);
                    buffer[p + 1] = (byte)(((buffer[p + 1] * keep) + (cg * a) + 127) / 255);
                    buffer[p + 2] = (byte)(((buffer[p + 2] * keep) + (cr * a) + 127) / 255);
                    buffer[p + 3] = (byte)(((buffer[p + 3] * keep) + (255 * a) + 127) / 255);
                }
            }
        }
        finally
        {
            foreach (var held in leases.Values)
                held.Dispose();
        }
    }
}
