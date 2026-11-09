using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms.Commands;

namespace Darkraise.Imaging.Ops.Paint;

/// <summary>
/// <see cref="RasterFill"/>'s rules on a layer mask: the selection's coverage, an optional grown region
/// combined by <c>Math.Min</c>, and the fill's opacity, writing the source's luminance as the mask's grey. A mask
/// is one channel, so a colour has only its brightness to give.
/// </summary>
internal static class MaskFill
{
    private const int T = TileFormat.TileSize;
    private const int W = 65535;

    internal static FillResult? Apply(CommandContext ctx, LayerMask mask, MaskSurface? region, float opacity, IFillSource source)
    {
        using var coverage = SelectionCoverage.ForRevision(ctx.Revision);
        var offset = mask.Offset;
        var size = mask.Surface.Size;
        var bounds = RectI.Intersect(coverage.Bounds, new RectI(offset.X, offset.Y, size.Width, size.Height));
        if (bounds.IsEmpty)
            return null;
        // A mask imported from a file can be smaller than the canvas; writing only its part would leave the rest of
        // the selection unfilled with nothing said.
        if (bounds != coverage.Bounds)
            throw new InvalidLayerOperationException(
                LayerOperationError.MaskStateInvalid,
                "The layer's mask does not cover the whole area to fill."
            );

        var selection = new SelectionReader(coverage, ctx.Revision.CanvasSize);
        var regionReader = region is null ? null : new MaskTileReader(region);
        int x0 = bounds.X - offset.X,
            y0 = bounds.Y - offset.Y;
        int x1 = bounds.Right - offset.X,
            y1 = bounds.Bottom - offset.Y;

        using var writer = ctx.OpenWriter(mask.Surface.Surface);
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
                int cx = lx + offset.X,
                    cy = ly + offset.Y;
                int cov = selection.At(cx, cy);
                if (cov == 0)
                    continue;
                if (regionReader is not null)
                {
                    int grown = regionReader.At(cx, cy);
                    if (grown < cov)
                        cov = grown;
                    if (cov == 0)
                        continue;
                }
                source.Sample16(cx + 0.5, cy + 0.5, out int sr, out int sg, out int sb, out int sa);
                double t = opacity * (sa / (double)W) * (cov / 255.0);
                if (t <= 0)
                    continue;
                if (!opened)
                {
                    tile = writer.GetTileSpan(new TileIndex(tx, ty));
                    opened = true;
                }
                int p = ((ly % T) * T) + (lx % T);
                double grey = ((0.299 * sr) + (0.587 * sg) + (0.114 * sb)) / 257.0;
                double next = tile[p] + ((grey - tile[p]) * t);
                tile[p] = (byte)Math.Clamp((int)Math.Round(next, MidpointRounding.AwayFromZero), 0, 255);
            }
        }

        var surface = writer.Complete(out var delta);
        ctx.RecordDelta(delta);
        return new FillResult(surface, bounds);
    }

    /// <summary>The fill's target node and its mask, refusing as the brush's mask target does.</summary>
    internal static (LayerNode Node, LayerMask Mask) RequireMask(CommandContext ctx, LayerId id)
    {
        var node =
            ctx.Revision.FindLayer(id)
            ?? throw new InvalidLayerOperationException(LayerOperationError.UnknownLayer, $"No layer {id.Value}.");
        var mask =
            node.Mask
            ?? throw new InvalidLayerOperationException(
                LayerOperationError.MaskStateInvalid,
                $"Layer {node.Name} has no mask to fill."
            );
        // The pixel and transparency locks govern content; a mask is not content. A layer locked outright binds.
        if ((node.Locks & LayerLocks.All) == LayerLocks.All)
            throw new LayerLockedException(node.Locks, $"Layer {node.Name} is fully locked.");
        return (node, mask);
    }

    /// <summary>The revision with <paramref name="node"/>'s mask replaced by the filled surface.</summary>
    internal static DocumentRevision Commit(CommandContext ctx, LayerNode node, LayerMask mask, FillResult filled)
    {
        var next = node.WithCommon(
            node.Common with
            {
                Mask = mask.With(surface: MaskSurface.FromSurface(filled.Surface)),
                ContentVersion = ctx.NextContentVersion(),
            }
        );
        LayerFootprint.MarkVisible(ctx, LayerFootprint.Inflate(filled.Region, node));
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, next));
    }
}

/// <summary>A layer mask's greys as a wand source, so a bucket on a mask floods the mask's own tones.</summary>
internal sealed class MaskWandSource(LayerMask mask, bool is16) : IWandSource
{
    private readonly MaskTileReader _reader = new(mask.Surface);

    public WandColor Sample(int x, int y)
    {
        int lx = x - mask.Offset.X,
            ly = y - mask.Offset.Y;
        bool inside = lx >= 0 && ly >= 0 && lx < mask.Surface.Size.Width && ly < mask.Surface.Size.Height;
        int grey = inside ? _reader.At(lx, ly) : mask.DefaultValue;
        int value = is16 ? grey * 257 : grey;
        int alpha = is16 ? 65535 : 255;
        return new WandColor(value, value, value, alpha);
    }

    public void Dispose() { }
}
