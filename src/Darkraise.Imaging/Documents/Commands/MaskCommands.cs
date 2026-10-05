using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Documents.Commands;

public sealed class AddLayerMaskCommand(LayerId Id, MaskInitialContent Content) : DocumentCommand
{
    public override string DisplayName => "Add Layer Mask";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = ctx.RequireLayer(Id);
        if (node.Mask is not null)
            throw new InvalidLayerOperationException(
                LayerOperationError.MaskStateInvalid,
                "mask already present"
            );
        var (surface, def) = Content switch
        {
            MaskInitialContent.RevealAll => (
                MaskSurface.CreateUniform(ctx.Revision.CanvasSize, 255),
                (byte)255
            ),
            MaskInitialContent.HideAll => (
                MaskSurface.CreateUniform(ctx.Revision.CanvasSize, 0),
                (byte)0
            ),
            MaskInitialContent.FromSurface s => (s.Surface, (byte)0),
            // doc 02 §Layer operations: convert-selection-to-mask. The active selection already IS an
            // Alpha8 coverage surface on the revision, which is exactly what MaskSurface.FromSurface
            // wraps, so this is a rewrap rather than a rasterization. DefaultValue 0: anything outside
            // the selection's own bounds is hidden, matching what "mask from selection" means.
            MaskInitialContent.FromSelection => (
                ctx.Revision.Selection.Active.IsActive
                    ? MaskSurface.FromSurface(ctx.Revision.Selection.Active.Mask.Surface)
                    : throw new InvalidLayerOperationException(
                        LayerOperationError.MaskStateInvalid,
                        "There is no active selection to make a mask from."
                    ),
                (byte)0
            ),
            _ => throw new InvalidLayerOperationException(
                LayerOperationError.MaskStateInvalid,
                "unknown mask initial content"
            ),
        };
        var mask = new LayerMask(
            surface,
            def,
            new PointI(0, 0),
            enabled: true,
            linkedToLayer: true
        );
        var next = node.WithCommon(
            node.Common with
            {
                Mask = mask,
                ContentVersion = ctx.NextContentVersion(),
            }
        );
        ctx.MarkWholeCanvas();
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, Id, next));
    }
}

public sealed class ApplyLayerMaskCommand(LayerId Id) : DocumentCommand
{
    public override string DisplayName => "Apply Layer Mask";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        if (ctx.RequireLayer(Id) is not RasterLayer r || r.Mask is null)
            throw new InvalidLayerOperationException(
                LayerOperationError.MaskStateInvalid,
                "apply requires a raster layer with a mask"
            );
        ctx.EnsureUnlocked(r, LayerMutationKind.Transparency);
        using var writer = ctx.OpenWriter(r.Surface);
        MaskBake.MultiplyAlpha(r.Surface, r.Mask, writer, r.Offset);
        var baked = writer.Complete(out var delta);
        ctx.RecordDelta(delta);
        var next = r.WithSurface(baked, r.Offset)
            .WithCommon(r.Common with { Mask = null, ContentVersion = ctx.NextContentVersion() });
        ctx.MarkWholeCanvas();
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, Id, next));
    }
}

public sealed class DeleteLayerMaskCommand(LayerId Id) : DocumentCommand
{
    public override string DisplayName => "Delete Layer Mask";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = ctx.RequireLayer(Id);
        if (node.Mask is null)
            throw new InvalidLayerOperationException(
                LayerOperationError.MaskStateInvalid,
                "no mask"
            );
        var next = node.WithCommon(
            node.Common with
            {
                Mask = null,
                ContentVersion = ctx.NextContentVersion(),
            }
        );
        ctx.MarkWholeCanvas();
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, Id, next));
    }
}

public sealed class SetLayerMaskStateCommand(LayerId Id, bool? Enabled, bool? Linked)
    : DocumentCommand
{
    public override string DisplayName => "Layer Mask State";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = ctx.RequireLayer(Id);
        if (node.Mask is null)
            throw new InvalidLayerOperationException(
                LayerOperationError.MaskStateInvalid,
                "no mask"
            );
        var next = node.WithCommon(
            node.Common with
            {
                Mask = node.Mask.With(enabled: Enabled, linked: Linked),
                ContentVersion = ctx.NextContentVersion(),
            }
        );
        ctx.MarkWholeCanvas();
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, Id, next));
    }
}

internal static class MaskBake
{
    // The mask is canvas-anchored (doc 02 §Masks): the compositor samples it at a pixel's CANVAS
    // coordinate (MaskSampling subtracts the mask's own Offset), while the layer's pixels live at
    // layer-local coords displaced by `offset`. So a layer-local pixel (lx, ly) samples the mask at
    // the canvas coord (lx + offset.X, ly + offset.Y) — matching LayerCompositor.CompositeRaster. A
    // zero offset reduces to the historical layer-local sampling; a non-zero one (Move tool) no longer
    // misaligns the bake against the live composite.
    internal static void MultiplyAlpha(
        TileSurface color,
        LayerMask mask,
        SurfaceWriter dst,
        PointI offset
    )
    {
        const int S = TileFormat.TileSize;
        var (tilesX, tilesY) = TileMath.TileCount(color.Size);
        using var sampler = new MaskSampling.TileCache(mask);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            int baseX = tx * S,
                baseY = ty * S;
            int w = Math.Min(S, color.Size.Width - baseX);
            int h = Math.Min(S, color.Size.Height - baseY);
            if (w <= 0 || h <= 0)
                continue;

            var span = dst.GetTileSpan(new TileIndex(tx, ty));
            if (color.Format.Depth == PixelDepth.Unorm16)
            {
                var pixels = MemoryMarshal.Cast<byte, ushort>(span);
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int a = (y * S + x) * 4 + 3;
                    byte m = sampler.Coverage8(baseX + x + offset.X, baseY + y + offset.Y);
                    pixels[a] = (ushort)((uint)pixels[a] * m / 255);
                }
            }
            else
            {
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int a = (y * S + x) * 4 + 3;
                    byte m = sampler.Coverage8(baseX + x + offset.X, baseY + y + offset.Y);
                    span[a] = (byte)(span[a] * m / 255);
                }
            }
        }
    }
}
