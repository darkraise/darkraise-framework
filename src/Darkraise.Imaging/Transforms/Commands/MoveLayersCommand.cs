using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Transforms.Commands;

// Canvas-space bounding box of what a layer subtree actually paints, or null when placement alone does not
// determine it. Only raster placement (Offset + surface extent) and groups built purely from such layers
// answer: a parametric carrier's ink lives in its content transform, and an adjustment/fill/live-filter
// layer restyles the pixels beneath it rather than owning a footprint at all — a pass-through group holding
// one of those reaches the whole document. Callers must treat null as "the whole canvas": marking a move's
// dirty region too small leaves stale pixels on screen, which is worse than marking too much.
internal static class LayerFootprint
{
    public static RectI? TryMeasure(LayerNode node)
    {
        switch (node)
        {
            case RasterLayer r:
                return Inflate(
                    new RectI(r.Offset.X, r.Offset.Y, r.Surface.Size.Width, r.Surface.Size.Height),
                    node
                );
            case GroupLayer g:
                var union = default(RectI);
                foreach (var child in g.Children)
                {
                    if (TryMeasure(child) is not { } childBox)
                        return null;
                    union = RectI.Union(union, childBox);
                }
                return Inflate(union, node);
            default:
                return null;
        }
    }

    // Clamp before marking: TileMath.TilesCovering divides by the tile size with C# truncation toward
    // zero, so a region reaching outside the canvas names tiles that cannot exist rather than merely
    // repainting too much.
    public static void MarkVisible(CommandContext ctx, RectI region)
    {
        var canvas = new RectI(0, 0, ctx.Revision.CanvasSize.Width, ctx.Revision.CanvasSize.Height);
        var visible = RectI.Intersect(region, canvas);
        if (!visible.IsEmpty)
            ctx.MarkDirty(visible);
    }

    // A drop shadow, outer glow or stroke paints beyond the content it derives from, so the visible
    // footprint is the content box grown by the stack's reach at 1:1.
    public static RectI Inflate(RectI box, LayerNode node)
    {
        if (box.IsEmpty || node.Effects.IsEmpty)
            return box;
        int outset = LayerEffectRenderer.MeasureOutset(node.Effects, 1.0);
        return outset <= 0
            ? box
            : new RectI(
                box.X - outset,
                box.Y - outset,
                box.Width + (2 * outset),
                box.Height + (2 * outset)
            );
    }
}

// Rewrites a subtree's placement by an integer delta (doc 08 §Move is the fast path): a raster layer's
// Offset shifts with ZERO pixel work, a linked mask's Offset shifts with it, an unlinked mask keeps its
// offset (doc 02 §Masks). Groups recurse; the group's own linked mask shifts too. Because the raster
// TileSurface is carried by reference, an offset-only raster move clones no tile. A text/shape carrier has
// no Offset field — post-T6 it renders in the compositor — so it moves by composing a canvas-space
// translation into its parametric content transform via the ITransformableContent adapter, while its linked
// mask still follows by offset; the two land registered (offset shift == translation of the content).
internal static class LayerTranslate
{
    public static LayerNode Translate(LayerNode node, PointI delta, CommandContext ctx)
    {
        var common = node.Common;
        if (common.Mask is { LinkedToLayer: true } m)
            common = common with
            {
                Mask = m.With(offset: new PointI(m.Offset.X + delta.X, m.Offset.Y + delta.Y)),
            };
        switch (node)
        {
            case RasterLayer r:
                return new RasterLayer(
                    common,
                    r.Surface,
                    new PointI(r.Offset.X + delta.X, r.Offset.Y + delta.Y)
                );
            case GroupLayer g:
                return new GroupLayer(common, TranslateChildren(g.Children, delta, ctx));
            default:
                // Content carrier: translate the parametric content so the visible glyphs/geometry move;
                // the linked mask keeps its offset-shift (already applied in `common`). A carrier without an
                // adapter (placed content) stays a dormant offset-only pass-through — the deferral stands.
                var shifted = node.WithCommon(common);
                return ContentTransforms.TryApply(
                        shifted,
                        Matrix3x2D.Translation(delta.X, delta.Y),
                        ctx
                    ) ?? shifted;
        }
    }

    private static ImmutableArray<LayerNode> TranslateChildren(
        ImmutableArray<LayerNode> children,
        PointI delta,
        CommandContext ctx
    )
    {
        var b = ImmutableArray.CreateBuilder<LayerNode>(children.Length);
        foreach (var c in children)
            b.Add(Translate(c, delta, ctx));
        return b.ToImmutable();
    }
}

// FR-XFRM-09 nudge: a discrete, single-undo-step move of one or more layers by an integer delta (the
// app sends ±1 px per arrow key, ±10 px with Shift). Validation precedes any mutation (doc 08 §Error
// handling): unknown target or a Position-locked layer faults with no state change; a zero delta is a
// documented no-op.
public sealed class MoveLayersCommand(ImmutableArray<LayerId> ids, PointI delta) : DocumentCommand
{
    public override string DisplayName => "Move";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        if (ids.IsDefaultOrEmpty)
            throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                "Move requires at least one target layer."
            );
        foreach (var id in ids)
        {
            if (id == LayerId.Root)
                throw new InvalidLayerOperationException(
                    LayerOperationError.ModifyRoot,
                    "cannot move the root"
                );
            var node = ctx.RequireLayer(id);
            ctx.EnsureUnlocked(node, LayerMutationKind.Position);
        }
        if (delta == default)
            return ctx.Revision; // identity nudge: no-op guard (doc 08 §Error handling)

        var root = ctx.Revision.Root;
        var dirty = default(RectI);
        bool wholeCanvas = false;
        foreach (var id in ids)
        {
            var before = ctx.Revision.FindLayer(id)!;
            var after = LayerTranslate.Translate(before, delta, ctx);
            root = TreeOps.Replace(root, id, after);
            if (wholeCanvas)
                continue;
            if (
                LayerFootprint.TryMeasure(before) is { } was
                && LayerFootprint.TryMeasure(after) is { } now
            )
                dirty = RectI.Union(dirty, RectI.Union(was, now));
            else
                wholeCanvas = true;
        }
        if (wholeCanvas)
            ctx.MarkWholeCanvas();
        else
            LayerFootprint.MarkVisible(ctx, dirty);
        return ctx.With(
            root: root,
            develop: Develop.DevelopFollow.AfterBaseMoved(
                ctx.Revision,
                root,
                (_, _) => Matrix3x2D.Translation(delta.X, delta.Y)
            )
        );
    }
}

// Alt-drag "Duplicate & Move" (doc 08 §Move tool): duplicate the targets in place (COW — fresh ids,
// surfaces shared by reference, near-zero per FR-ENG-01) and move the duplicates by delta, all in ONE
// revision so the gesture is a single undo step. The originals stay put.
internal sealed class DuplicateAndMoveCommand(ImmutableArray<LayerId> ids, PointI delta)
    : DocumentCommand
{
    public override string DisplayName => "Duplicate & Move";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var sources = new LayerNode[ids.Length];
        int added = 0;
        for (int i = 0; i < ids.Length; i++)
        {
            if (ids[i] == LayerId.Root)
                throw new InvalidLayerOperationException(
                    LayerOperationError.ModifyRoot,
                    "cannot duplicate the root"
                );
            sources[i] = ctx.RequireLayer(ids[i]);
            ctx.EnsureUnlocked(sources[i], LayerMutationKind.Position);
            added += CountNodes(sources[i]);
        }
        DocumentLimits.ValidateLayerCount(ctx.Revision.NodeCount + added);

        var root = ctx.Revision.Root;
        var dirty = default(RectI);
        bool wholeCanvas = false;
        for (int i = 0; i < ids.Length; i++)
        {
            var clone = CloneWithFreshIds(sources[i], ctx, isTop: true);
            var moved = LayerTranslate.Translate(clone, delta, ctx);
            root = TreeOps.Insert(root, moved, new LayerInsertion(ids[i], InsertRelation.Above));
            if (wholeCanvas)
                continue;
            // The source's own footprint belongs in the region even though the source does not move: the
            // copy lands directly above it, so anything clipped to the source re-bases onto the copy and a
            // non-Normal blend or a sub-1 opacity restacks there. Only the copy's arrival is new ink, but
            // the departure is a change too.
            //
            // Bounding the re-base by the two footprints is sound only because a clip unit's alpha is
            // reassigned from its base's footprint, so clipped ink cannot escape the base that carries
            // it (LayerCompositor.CompositeClipUnit; pinned by ClippedLayer_LimitedToBaseFootprint).
            if (
                LayerFootprint.TryMeasure(sources[i]) is { } was
                && LayerFootprint.TryMeasure(moved) is { } now
            )
                dirty = RectI.Union(dirty, RectI.Union(was, now));
            else
                wholeCanvas = true;
        }
        if (wholeCanvas)
            ctx.MarkWholeCanvas();
        else
            LayerFootprint.MarkVisible(ctx, dirty);
        return ctx.With(root: root);
    }

    // Mirrors DuplicateLayersCommand.CloneWithFreshIds: every descendant of a duplicated group gets a
    // fresh id (the tree's id-uniqueness invariant), while raster surfaces stay shared by reference.
    private static LayerNode CloneWithFreshIds(LayerNode node, CommandContext ctx, bool isTop)
    {
        var common = node.Common with
        {
            Id = ctx.NewLayerId(),
            Name = isTop ? node.Name + " copy" : node.Name,
            ContentVersion = ctx.NextContentVersion(),
        };
        if (node is not GroupLayer g)
            return node.WithCommon(common);
        var children = ImmutableArray.CreateBuilder<LayerNode>(g.Children.Length);
        foreach (var child in g.Children)
            children.Add(CloneWithFreshIds(child, ctx, isTop: false));
        return new GroupLayer(common, children.ToImmutable());
    }

    private static int CountNodes(LayerNode node)
    {
        int total = 1;
        if (node is GroupLayer g)
            foreach (var c in g.Children)
                total += CountNodes(c);
        return total;
    }
}
