using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections.Commands;

// Clear the selection's contents from one raster layer (doc 08 §Edit menu): the layer keeps
// content×(1−coverage), which is exactly the source cut FloatingPixels splits off for a floating move,
// with no float landing anywhere. This is the second half of Cut — the clipboard encode is the first.
//
// Coverage comes from SelectionCoverage, the reader every fill/adjustment/filter/paint already shares,
// so a document with no active selection clears the layer across the canvas (full coverage everywhere,
// doc 04 §Coverage contract) instead of needing a second notion of "selected". The selection itself is
// untouched: the hole stays selected.
public sealed class ClearSelectionCommand(LayerId targetLayer, string displayName = "Clear")
    : DocumentCommand
{
    private const int T = TileFormat.TileSize;

    /// <summary>"Clear", or what the caller names it: Cut is a copy and this, and reads as Cut (v0.32, D85).</summary>
    public override string DisplayName => displayName;

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        // Mirrors FloatingPixels.Lift's guard so Cut refuses identically on both halves: a layer that
        // is missing, or that holds no pixels of its own, has nothing to cut.
        if (ctx.Revision.FindLayer(targetLayer) is not RasterLayer layer)
            throw new InvalidLayerOperationException(
                LayerOperationError.RasterizeUnsupported,
                "Clearing a selection requires a raster target layer."
            );
        ctx.EnsureUnlocked(layer, LayerMutationKind.Pixels);

        using var coverage = SelectionCoverage.ForRevision(ctx.Revision);
        var offset = layer.Offset;
        var size = layer.Surface.Size;
        var region = RectI.Intersect(
            coverage.Bounds,
            new RectI(offset.X, offset.Y, size.Width, size.Height)
        );
        if (region.IsEmpty)
            return ctx.Revision; // nothing of this layer is selected

        bool is16 = layer.Surface.Format.Depth == PixelDepth.Unorm16;
        var selection = new SelectionReader(coverage, ctx.Revision.CanvasSize);
        int x0 = region.X - offset.X,
            y0 = region.Y - offset.Y;
        int x1 = region.Right - offset.X,
            y1 = region.Bottom - offset.Y;

        using var writer = ctx.OpenWriter(layer.Surface);
        for (int ty = y0 / T; ty <= (y1 - 1) / T; ty++)
        for (int tx = x0 / T; tx <= (x1 - 1) / T; tx++)
        {
            Span<byte> tile = default;
            bool opened = false;
            int rowEnd = Math.Min(y1, (ty + 1) * T);
            int colEnd = Math.Min(x1, (tx + 1) * T);
            for (int ly = Math.Max(y0, ty * T); ly < rowEnd; ly++)
            for (int lx = Math.Max(x0, tx * T); lx < colEnd; lx++)
            {
                byte cov = selection.At(lx + offset.X, ly + offset.Y);
                if (cov == 0)
                    continue;
                if (!opened)
                {
                    // Opened on the first covered pixel only: GetTileSpan copy-on-writes the baseline
                    // tile, so a tile the selection's shape misses entirely is never cloned.
                    tile = writer.GetTileSpan(new TileIndex(tx, ty));
                    opened = true;
                }
                FloatingPixels.CutAlpha(tile, (ly % T) * T + (lx % T), is16, 255 - cov);
            }
        }

        var newSurface = writer.Complete(out var pixelDelta);
        ctx.RecordDelta(pixelDelta);
        var root = TreeOps.Replace(
            ctx.Revision.Root,
            layer.Id,
            layer.WithSurface(newSurface, offset)
        );
        LayerFootprint.MarkVisible(ctx, LayerFootprint.Inflate(region, layer));
        return ctx.With(root: root);
    }
}
