using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Adjustments;

public enum HistogramScope
{
    LayerContent,
    AdjustmentInput,
    Composite,
}

/// <summary>What to count. Transparent pixels, which show no colour, are never counted.</summary>
/// <param name="Scope">The picture that is counted.</param>
/// <param name="Node">The layer of <see cref="HistogramScope.LayerContent"/> or <see cref="HistogramScope.AdjustmentInput"/>.</param>
/// <param name="RespectSelection">Counts only the pixels the active selection covers, wholly or in part; everything where nothing is selected.</param>
/// <param name="ExactFullRes">False marks the result as a preview, <see cref="HistogramData.IsPreviewQuality"/>; every pixel is counted either way.</param>
public sealed record HistogramRequest(HistogramScope Scope, LayerId? Node, bool RespectSelection, bool ExactFullRes);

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
        var selection = request.RespectSelection && rev.Selection.Active is { IsActive: true } active ? active : null;
        var bins = new HistogramBins(selection?.Mask);
        if (selection is not null)
            canvasRect = RectI.Intersect(canvasRect, selection.Bounds);

        switch (request.Scope)
        {
            case HistogramScope.LayerContent:
                BinLayerContent(rev, RequireNode(request), canvasRect, bins, ct);
                break;
            case HistogramScope.AdjustmentInput:
                BinComposite(document, rev, pin.Stamp, canvasRect, NodeId.FromLayer(RequireNode(request)), bins, ct);
                break;
            case HistogramScope.Composite:
                BinComposite(document, rev, pin.Stamp, canvasRect, null, bins, ct);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(request), request.Scope, "Unknown histogram scope");
        }

        return Task.FromResult(bins.ToHistogramData(!request.ExactFullRes));
    }

    private static LayerId RequireNode(HistogramRequest request) =>
        request.Node ?? throw new ArgumentException($"{request.Scope} requires Node", nameof(request));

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
        // One row of tiles at a time: the whole composite in one piece would be as large as the picture.
        const int T = TileFormat.TileSize;
        for (int y = canvasRect.Y; y < canvasRect.Bottom; )
        {
            ct.ThrowIfCancellationRequested();
            int bottom = Math.Min(canvasRect.Bottom, ((y / T) + 1) * T);
            var band = new RectI(canvasRect.X, y, canvasRect.Width, bottom - y);
            using var lease = document.Composite.ReadCompositeRegion(rev, stamp, band, belowNode, 0, ct);
            bins.Add(lease.Pixels, lease.Stride, band, rev.Format.Depth == PixelDepth.Unorm16);
            y = bottom;
        }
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
        var layerRect = new RectI(layer.Offset.X, layer.Offset.Y, surface.Size.Width, surface.Size.Height);
        var overlap = RectI.Intersect(canvasRect, layerRect);
        if (overlap.IsEmpty)
            return;

        bool is16 = surface.Format.Depth == PixelDepth.Unorm16;
        int bpp = surface.Format.BytesPerPixel;
        const int T = TileFormat.TileSize;
        int tileStride = T * bpp;
        var local = new RectI(overlap.X - layer.Offset.X, overlap.Y - layer.Offset.Y, overlap.Width, overlap.Height);

        foreach (var tile in TileMath.TilesCovering(local))
        {
            ct.ThrowIfCancellationRequested();
            var tileRect = new RectI(tile.X * T, tile.Y * T, T, T);
            var tileOverlap = RectI.Intersect(tileRect, local);
            if (tileOverlap.IsEmpty)
                continue;

            var onCanvas = new RectI(
                tileOverlap.X + layer.Offset.X,
                tileOverlap.Y + layer.Offset.Y,
                tileOverlap.Width,
                tileOverlap.Height
            );
            if (surface.TryGetUniform(tile, out var uniform))
            {
                bins.AddUniform(uniform, is16, onCanvas);
                continue;
            }

            using var lease = surface.ReadTile(tile);
            int innerX = tileOverlap.X - tileRect.X;
            int innerY = tileOverlap.Y - tileRect.Y;
            var rowStart = lease.Pixels[(innerY * tileStride + innerX * bpp)..];
            bins.Add(rowStart, tileStride, onCanvas, is16);
        }
    }

    // Accumulates per-channel bins (top 8 bits of 16-bit sources) plus a Rec.601 fixed-point luma
    // (77/151/28 over 256 — the integer analogue of 0.299/0.587/0.114) without floating point,
    // matching the byte-level tap the composite/tile reads hand back.
    // Pixels the selection leaves out, where there is one, and transparent ones are not counted.
    private sealed class HistogramBins(MaskSurface? selection)
    {
        private readonly byte[] _coverage = new byte[selection?.Size.Width ?? 0];
        private readonly int[] _red = new int[BinCount];
        private readonly int[] _green = new int[BinCount];
        private readonly int[] _blue = new int[BinCount];
        private readonly int[] _luma = new int[BinCount];
        private long _count;

        // Empty without a selection, where everything counts.
        private ReadOnlySpan<byte> CoverageOf(RectI area, int row)
        {
            if (selection is null)
                return default;
            var coverage = _coverage.AsSpan(0, area.Width);
            MaskReads.CopyRow(selection, area.X, area.Y + row, coverage);
            return coverage;
        }

        // area is where the pixels lie on the canvas.
        public void Add(ReadOnlySpan<byte> pixels, int stride, RectI area, bool is16)
        {
            for (int y = 0; y < area.Height; y++)
            {
                var row = pixels.Slice(y * stride);
                var row16 = MemoryMarshal.Cast<byte, ushort>(row);
                var coverage = CoverageOf(area, y);
                for (int x = 0; x < area.Width; x++)
                {
                    int o = x * 4;
                    if (!coverage.IsEmpty && coverage[x] == 0)
                        continue;
                    if (is16)
                    {
                        if (row16[o + 3] != 0)
                            AddPixels((byte)(row16[o] >> 8), (byte)(row16[o + 1] >> 8), (byte)(row16[o + 2] >> 8), 1);
                    }
                    else if (row[o + 3] != 0)
                    {
                        AddPixels(row[o], row[o + 1], row[o + 2], 1);
                    }
                }
            }
        }

        public void AddUniform(ulong value, bool is16, RectI area)
        {
            int bits = is16 ? 16 : 8;
            if (value >> (3 * bits) == 0)
                return;
            int count = area.Width * area.Height;
            for (int y = 0; y < area.Height && selection is not null; y++)
                count -= CoverageOf(area, y).Count((byte)0);
            AddPixels((byte)(value >> (bits - 8)), (byte)(value >> ((2 * bits) - 8)), (byte)(value >> ((3 * bits) - 8)), count);
        }

        private void AddPixels(byte b, byte g, byte r, int count)
        {
            int lum = (r * 77 + g * 151 + b * 28) >> 8;
            _blue[b] += count;
            _green[g] += count;
            _red[r] += count;
            _luma[lum] += count;
            _count += count;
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
