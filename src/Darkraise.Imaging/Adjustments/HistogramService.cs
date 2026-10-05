using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Adjustments;

public enum HistogramScope
{
    LayerContent,
    AdjustmentInput,
    Composite,
}

public sealed record HistogramRequest(
    HistogramScope Scope,
    LayerId? Node,
    bool RespectSelection,
    bool ExactFullRes
);

public sealed class HistogramData
{
    public required ReadOnlyMemory<int> Red { get; init; }
    public required ReadOnlyMemory<int> Green { get; init; }
    public required ReadOnlyMemory<int> Blue { get; init; }
    public required ReadOnlyMemory<int> Luma { get; init; }
    public long PixelCount { get; init; }
    public bool IsPreviewQuality { get; init; }
}

public static class HistogramService
{
    private const int BinCount = 256;

    public static Task<HistogramData> ComputeHistogramAsync(
        this Document document,
        HistogramRequest request,
        CancellationToken ct = default
    )
    {
        // Pin the revision for the read's whole lifetime: this runs synchronously on the caller's
        // thread while a concurrent Publish Releases the previous revision, so without a pin its
        // tiles could be reclaimed mid-lease (use-after-free).
        // Pinned for the read's whole lifetime, and through PinForComposite so the stamp is read first.
        using var pin = document.PinForComposite();
        var rev = pin.Revision;
        var canvasRect = new RectI(0, 0, rev.CanvasSize.Width, rev.CanvasSize.Height);
        var bins = new HistogramBins();

        switch (request.Scope)
        {
            case HistogramScope.LayerContent:
                BinLayerContent(rev, RequireNode(request), canvasRect, bins, ct);
                break;
            case HistogramScope.AdjustmentInput:
                BinComposite(
                    document,
                    rev,
                    pin.Stamp,
                    canvasRect,
                    NodeId.FromLayer(RequireNode(request)),
                    bins,
                    ct
                );
                break;
            case HistogramScope.Composite:
                BinComposite(document, rev, pin.Stamp, canvasRect, null, bins, ct);
                break;
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(request),
                    request.Scope,
                    "Unknown histogram scope"
                );
        }

        return Task.FromResult(bins.ToHistogramData(!request.ExactFullRes));
    }

    private static LayerId RequireNode(HistogramRequest request) =>
        request.Node
        ?? throw new ArgumentException($"{request.Scope} requires Node", nameof(request));

    private static void BinComposite(
        Document document,
        DocumentRevision rev,
        int stamp,
        RectI canvasRect,
        NodeId? belowNode,
        HistogramBins bins,
        CancellationToken ct
    )
    {
        using var lease = document.Composite.ReadCompositeRegion(
            rev,
            stamp,
            canvasRect,
            belowNode,
            0,
            ct
        );
        bins.Add(
            lease.Pixels,
            lease.Stride,
            canvasRect.Width,
            canvasRect.Height,
            rev.Format.Depth == PixelDepth.Unorm16
        );
    }

    // The below-node tap (AdjustmentInput/Composite) reads a synthesized composite region that is
    // already canvas-sized, so it never needs the surface-vs-canvas clipping below. LayerContent
    // reads the layer's own surface directly, which the fence's Note admits is a shortcut it skips —
    // a raster layer's surface can be offset and/or larger than the canvas (FR-DOC-02), so pixels
    // outside the canvas rect must not be binned.
    private static void BinLayerContent(
        DocumentRevision rev,
        LayerId nodeId,
        RectI canvasRect,
        HistogramBins bins,
        CancellationToken ct
    )
    {
        if (rev.FindLayer(nodeId) is not RasterLayer layer)
            throw new ArgumentException("LayerContent requires a raster layer", nameof(nodeId));

        var surface = layer.Surface;
        var layerRect = new RectI(
            layer.Offset.X,
            layer.Offset.Y,
            surface.Size.Width,
            surface.Size.Height
        );
        var overlap = RectI.Intersect(canvasRect, layerRect);
        if (overlap.IsEmpty)
            return;

        bool is16 = surface.Format.Depth == PixelDepth.Unorm16;
        int bpp = surface.Format.BytesPerPixel;
        const int T = TileFormat.TileSize;
        int tileStride = T * bpp;
        var local = new RectI(
            overlap.X - layer.Offset.X,
            overlap.Y - layer.Offset.Y,
            overlap.Width,
            overlap.Height
        );

        foreach (var tile in TileMath.TilesCovering(local))
        {
            ct.ThrowIfCancellationRequested();
            var tileRect = new RectI(tile.X * T, tile.Y * T, T, T);
            var tileOverlap = RectI.Intersect(tileRect, local);
            if (tileOverlap.IsEmpty)
                continue;

            if (surface.TryGetUniform(tile, out var uniform))
            {
                bins.AddUniform(uniform, is16, tileOverlap.Width * tileOverlap.Height);
                continue;
            }

            using var lease = surface.ReadTile(tile);
            int innerX = tileOverlap.X - tileRect.X;
            int innerY = tileOverlap.Y - tileRect.Y;
            var rowStart = lease.Pixels[(innerY * tileStride + innerX * bpp)..];
            bins.Add(rowStart, tileStride, tileOverlap.Width, tileOverlap.Height, is16);
        }
    }

    // Accumulates per-channel bins (top 8 bits of 16-bit sources) plus a Rec.601 fixed-point luma
    // (77/151/28 over 256 — the integer analogue of 0.299/0.587/0.114) without floating point,
    // matching the byte-level tap the composite/tile reads hand back.
    private sealed class HistogramBins
    {
        private readonly int[] _red = new int[BinCount];
        private readonly int[] _green = new int[BinCount];
        private readonly int[] _blue = new int[BinCount];
        private readonly int[] _luma = new int[BinCount];
        private long _count;

        public void Add(ReadOnlySpan<byte> pixels, int stride, int width, int height, bool is16)
        {
            for (int y = 0; y < height; y++)
            {
                var row = pixels.Slice(y * stride);
                if (!is16)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int o = x * 4;
                        AddPixel(row[o], row[o + 1], row[o + 2]);
                    }
                }
                else
                {
                    var row16 = MemoryMarshal.Cast<byte, ushort>(row);
                    for (int x = 0; x < width; x++)
                    {
                        int o = x * 4;
                        AddPixel(
                            (byte)(row16[o] >> 8),
                            (byte)(row16[o + 1] >> 8),
                            (byte)(row16[o + 2] >> 8)
                        );
                    }
                }
            }
        }

        public void AddUniform(ulong value, bool is16, int pixelCount)
        {
            byte b,
                g,
                r;
            if (!is16)
            {
                b = (byte)(value & 0xFF);
                g = (byte)((value >> 8) & 0xFF);
                r = (byte)((value >> 16) & 0xFF);
            }
            else
            {
                b = (byte)((value & 0xFFFF) >> 8);
                g = (byte)(((value >> 16) & 0xFFFF) >> 8);
                r = (byte)(((value >> 32) & 0xFFFF) >> 8);
            }
            int lum = (r * 77 + g * 151 + b * 28) >> 8;
            _blue[b] += pixelCount;
            _green[g] += pixelCount;
            _red[r] += pixelCount;
            _luma[lum] += pixelCount;
            _count += pixelCount;
        }

        private void AddPixel(byte b, byte g, byte r)
        {
            int lum = (r * 77 + g * 151 + b * 28) >> 8;
            _blue[b]++;
            _green[g]++;
            _red[r]++;
            _luma[lum]++;
            _count++;
        }

        public HistogramData ToHistogramData(bool isPreviewQuality) =>
            new()
            {
                Red = _red,
                Green = _green,
                Blue = _blue,
                Luma = _luma,
                PixelCount = _count,
                IsPreviewQuality = isPreviewQuality,
            };
    }
}
