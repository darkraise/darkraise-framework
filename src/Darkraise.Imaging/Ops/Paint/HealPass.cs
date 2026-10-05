using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint.Inpainting;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Ops.Paint;

// The two images a heal's ring reads, both from the pinned begin revision. The reference is what the
// picture around the stroke looks like: the composite when the stroke samples all layers (SourceLayer
// null), otherwise the target layer itself, even when an engine caller names a different source layer. The
// source is what the clone copied, chosen exactly as CloneApplier chooses it.
internal sealed class HealReads(
    DocumentRevision begin,
    CompositeSampler sampler,
    int stamp,
    RasterLayer target,
    RasterLayer? sourceLayer,
    PointD offset
)
{
    public PointD Offset => offset;

    public CloneSourceReader Reference(RectI canvasRect) =>
        sourceLayer is null
            ? CloneSourceReader.FromComposite(sampler, stamp, begin, canvasRect)
            : CloneSourceReader.FromLayer(target, canvasRect);

    public CloneSourceReader Source(RectI canvasRect) =>
        sourceLayer is null
            ? CloneSourceReader.FromComposite(sampler, stamp, begin, canvasRect)
            : CloneSourceReader.FromLayer(sourceLayer, canvasRect);
}

// FR-TOOL-09's light matching, run once at commit over a stroke whose dabs already filled the content plane
// with the plain clone. The error between the reference and the source is measured on a ring just outside
// the healed region, smoothed along the ring, pull-pushed inward and added to the clone. Nothing inside the
// region is read as a reference, so a blemish under the stroke cannot leak into the result.
internal static class HealPass
{
    // Content-aware fill's seam ring width, for the same reason: wide enough to average texture out of the
    // error, narrow enough to stay local.
    internal const int RingPx = 4;

    private const int T = TileFormat.TileSize;

    public static void Apply(
        StrokeBuffers buffers,
        TileFormat contentFormat,
        PointI targetOffset,
        SelectionReader selection,
        HealReads reads
    )
    {
        var dirty = buffers.DirtyRect;
        if (dirty.IsEmpty)
            return;
        // Layer-local and deliberately not clipped to the canvas: the composite paints off-canvas coverage
        // on a layer larger than the canvas, and the heal must cover whatever it paints.
        var work = new RectI(
            dirty.X - RingPx,
            dirty.Y - RingPx,
            dirty.Width + 2 * RingPx,
            dirty.Height + 2 * RingPx
        );
        int w = work.Width,
            h = work.Height;

        var region = new byte[w * h];
        foreach (var tile in buffers.TouchedTiles)
        {
            var cov = buffers.Tile(tile);
            for (int ly = 0; ly < T; ly++)
            for (int lx = 0; lx < T; lx++)
            {
                if (cov[(ly << 8) | lx] == 0)
                    continue;
                int x = tile.X * T + lx,
                    y = tile.Y * T + ly;
                if (selection.At(x + targetOffset.X, y + targetOffset.Y) == 0)
                    continue;
                region[(y - work.Y) * w + (x - work.X)] = 1;
            }
        }

        var ring = Dilate(region, w, h, RingPx);
        for (int i = 0; i < ring.Length; i++)
            if (region[i] == 1)
                ring[i] = 0;

        var error = new float[w * h * 3];
        var weights = new float[w * h];
        if (!MeasureRing(ring, work, targetOffset, contentFormat, reads, error, weights))
            return;
        RingSmoothing.LowPass(error, weights, w, h, 3, RingPx);
        PullPush.Fill(error, weights, w, h, 3);
        Correct(buffers, region, work, contentFormat, error);
    }

    private static bool MeasureRing(
        byte[] ring,
        RectI work,
        PointI targetOffset,
        TileFormat format,
        HealReads reads,
        float[] error,
        float[] weights
    )
    {
        int w = work.Width;
        var canvasWork = new RectI(
            work.X + targetOffset.X,
            work.Y + targetOffset.Y,
            work.Width,
            work.Height
        );
        // One read per canvas tile the ring passes through, never one over the whole rectangle: under the
        // write gate, a whole-rectangle composite read would render the picture.
        var tiles = new HashSet<(int X, int Y)>();
        for (int i = 0; i < ring.Length; i++)
            if (ring[i] == 1)
                tiles.Add(((canvasWork.X + i % w) >> 8, (canvasWork.Y + i / w) >> 8));

        bool is16 = format.Depth == PixelDepth.Unorm16;
        float scale = is16 ? 65535f : 255f;
        int half = is16 ? 32768 : 128;
        Span<byte> t = stackalloc byte[format.BytesPerPixel];
        Span<byte> s = stackalloc byte[format.BytesPerPixel];
        var offset = reads.Offset;
        bool any = false;
        foreach (var (tx, ty) in tiles)
        {
            var rect = RectI.Intersect(new RectI(tx * T, ty * T, T, T), canvasWork);
            int sx0 = (int)Math.Floor(rect.X + offset.X),
                sy0 = (int)Math.Floor(rect.Y + offset.Y);
            int sx1 = (int)Math.Floor(rect.Right - 1 + offset.X) + 1,
                sy1 = (int)Math.Floor(rect.Bottom - 1 + offset.Y) + 1;
            var reference = reads.Reference(rect);
            var source = reads.Source(new RectI(sx0, sy0, sx1 - sx0, sy1 - sy0));
            for (int cy = rect.Y; cy < rect.Bottom; cy++)
            for (int cx = rect.X; cx < rect.Right; cx++)
            {
                int i = (cy - canvasWork.Y) * w + (cx - canvasWork.X);
                if (ring[i] == 0)
                    continue;
                reference.Read(cx, cy, t);
                source.Read((int)Math.Floor(cx + offset.X), (int)Math.Floor(cy + offset.Y), s);
                // Straight-alpha colour near zero alpha is noise; reads outside content are transparent and
                // drop out here too.
                if (Channel(t, 3, is16) < half || Channel(s, 3, is16) < half)
                    continue;
                for (int c = 0; c < 3; c++)
                    error[i * 3 + c] = (Channel(t, c, is16) - Channel(s, c, is16)) / scale;
                weights[i] = 1f;
                any = true;
            }
        }
        return any;
    }

    private static void Correct(
        StrokeBuffers buffers,
        byte[] region,
        RectI work,
        TileFormat format,
        float[] error
    )
    {
        bool is16 = format.Depth == PixelDepth.Unorm16;
        float scale = is16 ? 65535f : 255f;
        int w = work.Width;
        foreach (var tile in buffers.TouchedTiles)
        {
            var content = buffers.ContentTile(tile);
            if (content is null)
                continue;
            var content16 = MemoryMarshal.Cast<byte, ushort>(content.AsSpan());
            for (int ly = 0; ly < T; ly++)
            for (int lx = 0; lx < T; lx++)
            {
                int x = tile.X * T + lx,
                    y = tile.Y * T + ly;
                if (x < work.X || y < work.Y || x >= work.Right || y >= work.Bottom)
                    continue;
                int i = (y - work.Y) * w + (x - work.X);
                if (region[i] == 0)
                    continue;
                int p = ((ly << 8) | lx) * 4;
                for (int c = 0; c < 3; c++)
                {
                    float v = (is16 ? content16[p + c] : content[p + c]) / scale + error[i * 3 + c];
                    float q = MathF.Round(
                        Math.Clamp(v, 0f, 1f) * scale,
                        MidpointRounding.AwayFromZero
                    );
                    if (is16)
                        content16[p + c] = (ushort)q;
                    else
                        content[p + c] = (byte)q;
                }
            }
        }
    }

    private static int Channel(ReadOnlySpan<byte> px, int c, bool is16) =>
        is16 ? BitConverter.ToUInt16(px.Slice(c * 2, 2)) : px[c];

    // Chebyshev dilation by r: a running count over a (2r + 1) window along each row, then each column.
    private static byte[] Dilate(byte[] mask, int w, int h, int r)
    {
        var rows = new byte[mask.Length];
        for (int y = 0; y < h; y++)
        {
            int row = y * w,
                count = 0;
            for (int x = 0; x <= Math.Min(r, w - 1); x++)
                count += mask[row + x];
            for (int x = 0; x < w; x++)
            {
                if (count > 0)
                    rows[row + x] = 1;
                if (x + r + 1 < w)
                    count += mask[row + x + r + 1];
                if (x - r >= 0)
                    count -= mask[row + x - r];
            }
        }
        var both = new byte[mask.Length];
        for (int x = 0; x < w; x++)
        {
            int count = 0;
            for (int y = 0; y <= Math.Min(r, h - 1); y++)
                count += rows[y * w + x];
            for (int y = 0; y < h; y++)
            {
                if (count > 0)
                    both[y * w + x] = 1;
                if (y + r + 1 < h)
                    count += rows[(y + r + 1) * w + x];
                if (y - r >= 0)
                    count -= rows[(y - r) * w + x];
            }
        }
        return both;
    }
}
