using System.Collections.Immutable;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Documents.Commands;

public sealed class MergeDownCommand(LayerId top) : DocumentCommand
{
    public override string DisplayName => "Merge Down";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var parent =
            TreeOps.FindParent(ctx.Revision.Root, top, out int idx)
            ?? throw new InvalidLayerOperationException(LayerOperationError.UnknownLayer, "missing");
        if (idx == 0)
            throw new InvalidLayerOperationException(LayerOperationError.MergeTargetNotBakeable, "no layer below");
        var below = parent.Children[idx - 1];
        if (below is AdjustmentLayer)
            throw new InvalidLayerOperationException(LayerOperationError.MergeTargetNotBakeable, "cannot merge onto adjustment");
        var above = parent.Children[idx];
        // A hidden layer draws nothing, so its pixels would be gone from the merged layer without a word.
        if (!below.IsVisible || !above.IsVisible)
            throw new InvalidLayerOperationException(LayerOperationError.MergeTargetNotBakeable, "cannot merge a hidden layer");
        // One layer cannot be cut to a base in the part that was the lower layer and free in the rest.
        if (below.ClipsToBelow && !above.ClipsToBelow && parent.Children.Take(idx - 1).Any(c => !c.ClipsToBelow))
            throw new InvalidLayerOperationException(
                LayerOperationError.MergeTargetNotBakeable,
                "cannot merge an unclipped layer onto a clipped one"
            );
        var merged = SubtreeRasterizer.Render(ImmutableArray.Create(below, above), ctx, opaqueWhite: false);
        var rasterId = ctx.NewLayerId();
        var node = new RasterLayer(
            new LayerCommon(
                rasterId,
                below.Name,
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                below.ClipsToBelow && above.ClipsToBelow,
                null,
                LayerEffectStack.Empty,
                ctx.NextContentVersion()
            ),
            merged,
            new PointI(0, 0)
        );
        var children = parent.Children.RemoveAt(idx).SetItem(idx - 1, node);
        ctx.MarkWholeCanvas();
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, parent.Id, parent.WithChildren(children)));
    }
}

public sealed class MergeVisibleCommand : DocumentCommand
{
    public override string DisplayName => "Merge Visible";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var visible = ImmutableArray.CreateBuilder<LayerNode>();
        var kept = ImmutableArray.CreateBuilder<LayerNode>();
        LayerNode? clipBase = null;
        foreach (var c in ctx.Revision.Root.Children)
        {
            if (!c.ClipsToBelow)
                clipBase = c;
            // A hidden base hides the layers clipped to it, whatever their own state: they stay with it.
            (c.IsVisible && clipBase is not { IsVisible: false } ? visible : kept).Add(c);
        }

        var merged = SubtreeRasterizer.Render(visible.ToImmutable(), ctx, opaqueWhite: false);
        var node = new RasterLayer(
            new LayerCommon(
                ctx.NewLayerId(),
                "Merged",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                ctx.NextContentVersion()
            ),
            merged,
            new PointI(0, 0)
        );
        kept.Add(node);
        ctx.MarkWholeCanvas();
        return ctx.With(root: ctx.Revision.Root.WithChildren(kept.ToImmutable()));
    }
}

public sealed class FlattenCommand : DocumentCommand
{
    public override string DisplayName => "Flatten Image";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        // Every child, the hidden ones too: the compositor skips them with the layers clipped to them.
        var merged = SubtreeRasterizer.Render(ctx.Revision.Root.Children, ctx, opaqueWhite: true); // onto white
        var node = new RasterLayer(
            new LayerCommon(
                ctx.NewLayerId(),
                "Background",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                ctx.NextContentVersion()
            ),
            merged,
            new PointI(0, 0)
        );
        ctx.MarkWholeCanvas();
        return ctx.With(root: ctx.Revision.Root.WithChildren(ImmutableArray.Create<LayerNode>(node)));
    }
}

// Turns one layer's parametric content into pixels while leaving the LAYER alone. That is the whole
// difference from MergeDownCommand above, and it is the difference the neutralisation below exists for:
// a merge BAKES opacity, blend, mask and effects into the pixels and neutralises the result, because a
// merge IS the composite. A rasterize must not. Rendering the node as it stands and then handing the
// result the same layer state would apply that state twice — once into the pixels and once again at
// composite time — so a 50% layer would render at 25%. Nothing throws and the output looks plausible,
// which is why RasterizeLayerCommandTests asserts on the whole root composite rather than the surface.
//
// IsVisible is part of the neutralisation for a sharper reason than the rest: an invisible node
// contributes nothing to a composite (LayerCompositor rule 1), so rendering a hidden layer as-is
// produces an EMPTY surface and silently destroys its content — a loss that only shows up later, when
// someone turns the eye back on.
public sealed class RasterizeLayerCommand(LayerId id) : DocumentCommand
{
    public override string DisplayName => "Rasterize Layer";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = ctx.RequireLayer(id);
        if (node is RasterLayer)
            return ctx.Revision; // already raster: no-op

        // A group is a MERGE, not a rasterize, and offering this on one would silently mean something
        // else. An adjustment layer is not content at all. Fill and live-filter layers composite as
        // nothing (LayerCompositor's dormant arm), so rasterizing one would yield an empty layer, which
        // is worse than refusing. Text, shape and placed layers are exactly the set the compositor draws.
        if (node is GroupLayer or AdjustmentLayer or FillLayer or LiveFilterLayer)
            throw new InvalidLayerOperationException(
                LayerOperationError.RasterizeUnsupported,
                $"{node.GetType().Name} cannot be rasterized"
            );

        // Everything the compositor would otherwise apply on top of the content itself. Locks are absent
        // deliberately: they gate edits, never compositing, so clearing them here would imply a role in
        // the render that they do not have.
        var neutral = node.Common with
        {
            IsVisible = true,
            Opacity = 1f,
            FillOpacity = 1f,
            BlendMode = BlendMode.Normal,
            ClipsToBelow = false,
            Mask = null,
            Effects = LayerEffectStack.Empty,
        };
        var surface = SubtreeRasterizer.Render(ImmutableArray.Create(node.WithCommon(neutral)), ctx, opaqueWhite: false);
        // Canvas-sized rather than cropped to the content's own bounds (owner's call, v0.13): the empty
        // tiles dedupe back to one shared uniform inside SubtreeRasterizer, so a small text layer on a
        // large canvas costs almost nothing, and this stays the same render the merge path already uses.
        var raster = new RasterLayer(node.Common with { ContentVersion = ctx.NextContentVersion() }, surface, new PointI(0, 0));
        ctx.MarkWholeCanvas();
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, id, raster));
    }
}
