using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Transforms;

// Per-type transform application (doc 08 §Per-type transform application). One seam routes a canvas-space
// affine per node: a raster resamples into its transformed bounds (offset := transformed-AABB origin,
// NEVER canvas-clipped, so off-canvas content survives — FR-DOC-02); the layer's own mask follows only
// when linked (the unlinked mask stays put on a per-layer transform — PS behavior); a group recurses over
// its descendants with the same map; and text/shape/placed carriers route through the T6
// ITransformableContent seam, which composes the map into the content instead of resampling it. A carrier
// that cannot represent the map (a projective map on any of the three) falls to a typed rejection the app
// turns into a rasterize prompt. Only the Affine model is realized this stage; Homography faults earlier at
// Begin (X9 seam).
internal static class PerTypeTransform
{
    // True when this node — and, for a group, every descendant — can carry the transform: raster and group
    // always can; a content carrier can only if its content implements the T6 adapter (text, shape and
    // placed do). Used at Begin to fault an untransformable target before any pixel moves, mirroring the
    // lock pre-flight.
    internal static bool IsTransformable(LayerNode node)
    {
        switch (node)
        {
            case RasterLayer:
                return true;
            case GroupLayer g:
                foreach (var child in g.Children)
                    if (!IsTransformable(child))
                        return false;
                return true;
            default:
                return ContentTransforms.ContentAdapter(node) is not null;
        }
    }

    // Apply the canvas-space affine to one node subtree, resampling with `filter`. Validated targets never
    // reach the typed-rejection arm; it stands as the single source of the routing decision regardless.
    internal static LayerNode Transform(
        LayerNode node,
        in Matrix3x2D matrix,
        ResampleFilter filter,
        CommandContext ctx
    )
    {
        switch (node)
        {
            case RasterLayer r:
            {
                var (surface, offset) = SurfaceResample.Rotate(
                    ctx,
                    r.Surface,
                    r.Offset,
                    matrix,
                    filter
                );
                var common = TransformLinkedMask(r.Common, matrix, filter, ctx) with
                {
                    ContentVersion = ctx.NextContentVersion(),
                };
                return new RasterLayer(common, surface, offset);
            }
            case GroupLayer g:
            {
                var children = ImmutableArray.CreateBuilder<LayerNode>(g.Children.Length);
                foreach (var child in g.Children)
                    children.Add(Transform(child, matrix, filter, ctx));
                var common = TransformLinkedMask(g.Common, matrix, filter, ctx);
                return new GroupLayer(common, children.ToImmutable());
            }
            default:
            {
                if (ContentTransforms.TryApply(node, matrix, ctx) is { } rebuilt)
                    return rebuilt;
                throw new InvalidTransformException(
                    TransformErrorReason.TargetNotTransformable,
                    $"Layer {node.Id.Value} carries content that cannot be transformed without "
                        + "rasterizing; the app offers a rasterize."
                );
            }
        }
    }

    // The linked-mask rule (doc 08): a mask linked to its layer resamples through the SAME map so it stays
    // registered with the transformed pixels; an unlinked mask keeps its own canvas placement untouched.
    private static LayerCommon TransformLinkedMask(
        in LayerCommon c,
        in Matrix3x2D matrix,
        ResampleFilter filter,
        CommandContext ctx
    )
    {
        if (c.Mask is not { LinkedToLayer: true } mask)
            return c;
        var (surface, offset) = SurfaceResample.RotateMask(
            ctx,
            mask.Surface,
            mask.Offset,
            matrix,
            filter
        );
        return c with { Mask = mask.With(surface: surface, offset: offset) };
    }

    // Commit filter selection (doc 08 §Commit): the default Bicubic auto-upgrades to Lanczos3 when the
    // transform minifies by ≥ 2× on either axis — i.e. a forward per-axis scale magnitude ≤ 0.5, where the
    // wider kernel's extra taps prefilter the down-sample. An explicitly-requested non-Bicubic filter is
    // honoured verbatim (the caller opted out of the default). Scale magnitude is the length of the axis
    // vector the forward matrix produces: column (M11, M21) for x, column (M12, M22) for y.
    internal static ResampleFilter CommitFilterFor(ResampleFilter requested, in Matrix3x2D m)
    {
        if (requested != ResampleFilter.Bicubic)
            return requested;
        double scaleX = Math.Sqrt(m.M11 * m.M11 + m.M21 * m.M21);
        double scaleY = Math.Sqrt(m.M12 * m.M12 + m.M22 * m.M22);
        return scaleX <= 0.5 || scaleY <= 0.5 ? ResampleFilter.Lanczos3 : ResampleFilter.Bicubic;
    }

    // Commit filter selection for a perspective transform (doc 08 §Commit, X9). A homography's minification
    // varies per position, so — unlike the affine column-norm test — the decision is taken from the FORWARD
    // Jacobian at the content-bounds centre (a single representative point). The same ≤ 0.5 forward-scale (≥
    // 2× minification) rule then upgrades the default Bicubic to Lanczos3; an explicit filter is honoured.
    internal static ResampleFilter CommitFilterFor(
        ResampleFilter requested,
        in Homography h,
        PointD contentCenter
    )
    {
        if (requested != ResampleFilter.Bicubic)
            return requested;
        var (scaleX, scaleY) = HomographySampler.JacobianAxes(h, contentCenter);
        return scaleX <= 0.5 || scaleY <= 0.5 ? ResampleFilter.Lanczos3 : ResampleFilter.Bicubic;
    }

    // Apply a canvas-space homography to one node subtree (doc 08 §Distort & Perspective). The routing
    // mirrors the affine Transform above one-for-one — raster resamples into its projected bounds (offset :=
    // projected-AABB origin, never canvas-clipped), a linked mask follows through the same map, a group
    // recurses, and a dormant carrier routes to the T6 adapter (which returns false for perspective today) or
    // the typed rasterize rejection — differing only in that the map is projective.
    internal static LayerNode TransformPerspective(
        LayerNode node,
        in Homography homography,
        ResampleFilter filter,
        CommandContext ctx
    )
    {
        switch (node)
        {
            case RasterLayer r:
            {
                var (surface, offset) = SurfaceResample.RotatePerspective(
                    ctx,
                    r.Surface,
                    r.Offset,
                    homography,
                    filter
                );
                var common = TransformLinkedMaskPerspective(r.Common, homography, filter, ctx) with
                {
                    ContentVersion = ctx.NextContentVersion(),
                };
                return new RasterLayer(common, surface, offset);
            }
            case GroupLayer g:
            {
                var children = ImmutableArray.CreateBuilder<LayerNode>(g.Children.Length);
                foreach (var child in g.Children)
                    children.Add(TransformPerspective(child, homography, filter, ctx));
                var common = TransformLinkedMaskPerspective(g.Common, homography, filter, ctx);
                return new GroupLayer(common, children.ToImmutable());
            }
            default:
            {
                if (
                    ContentTransforms.TryApply(node, TransformModel.Perspective(homography), ctx) is
                    { } rebuilt
                )
                    return rebuilt;
                throw new InvalidTransformException(
                    TransformErrorReason.TargetNotTransformable,
                    $"Layer {node.Id.Value} carries content that cannot be transformed without "
                        + "rasterizing; the app offers a rasterize."
                );
            }
        }
    }

    private static LayerCommon TransformLinkedMaskPerspective(
        in LayerCommon c,
        in Homography homography,
        ResampleFilter filter,
        CommandContext ctx
    )
    {
        if (c.Mask is not { LinkedToLayer: true } mask)
            return c;
        var (surface, offset) = SurfaceResample.RotatePerspectiveMask(
            ctx,
            mask.Surface,
            mask.Offset,
            homography,
            filter
        );
        return c with { Mask = mask.With(surface: surface, offset: offset) };
    }
}

// Free-Transform commit for TransformTarget.Layers (doc 08 §Free Transform pipeline): replays the final
// matrix at L0 through PerTypeTransform for each target subtree, in ONE revision (one history entry). The
// same command instance backs numeric entry and interactive drag — the session always commits the latest
// matrix from the pinned baseline — so identical final matrices produce bit-identical content (FR-XFRM-05).
internal sealed class LayerTransformCommand(
    ImmutableArray<LayerId> targets,
    Matrix3x2D matrix,
    ResampleFilter commitFilter
) : DocumentCommand
{
    public override string DisplayName => "Free Transform";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        if (targets.IsDefaultOrEmpty)
            throw new InvalidTransformException(
                TransformErrorReason.EmptyTarget,
                "Free Transform requires at least one target layer."
            );
        var filter = PerTypeTransform.CommitFilterFor(commitFilter, matrix);
        var root = ctx.Revision.Root;
        var dirty = default(RectI);
        bool wholeCanvas = false;
        foreach (var id in targets)
        {
            var node =
                ctx.Revision.FindLayer(id)
                ?? throw new InvalidLayerOperationException(
                    LayerOperationError.UnknownLayer,
                    $"No layer {id.Value}."
                );
            var transformed = PerTypeTransform.Transform(node, matrix, filter, ctx);
            root = TreeOps.Replace(root, id, transformed);
            if (wholeCanvas)
                continue;
            if (
                LayerFootprint.TryMeasure(node) is { } was
                && LayerFootprint.TryMeasure(transformed) is { } now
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
}

// Free-Transform commit for a perspective (Distort) gesture on TransformTarget.Layers (doc 08 §Distort &
// Perspective). The projective twin of LayerTransformCommand: replays the final homography at L0 through
// PerTypeTransform for each target subtree in ONE revision. A null homography — CommitAsync fired with no
// non-degenerate quad ever set — fails typed (DegenerateQuad) so the session surfaces a failed CommandResult
// rather than throwing (the document stays on its baseline). The commit filter auto-upgrade evaluates the
// Jacobian at the content-bounds centre.
internal sealed class LayerHomographyTransformCommand(
    ImmutableArray<LayerId> targets,
    Homography? homography,
    ResampleFilter commitFilter
) : DocumentCommand
{
    public override string DisplayName => "Free Transform";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        if (homography is not { } h)
            throw new InvalidTransformException(
                TransformErrorReason.DegenerateQuad,
                "Free Transform commit requires a valid perspective quad; every corner set during the "
                    + "gesture was degenerate."
            );
        if (targets.IsDefaultOrEmpty)
            throw new InvalidTransformException(
                TransformErrorReason.EmptyTarget,
                "Free Transform requires at least one target layer."
            );
        var bounds = TransformGeometry.GetContentBounds(ctx.Revision, targets);
        var center = new PointD(bounds.X + bounds.Width / 2.0, bounds.Y + bounds.Height / 2.0);
        var filter = PerTypeTransform.CommitFilterFor(commitFilter, h, center);
        var root = ctx.Revision.Root;
        var dirty = default(RectI);
        bool wholeCanvas = false;
        foreach (var id in targets)
        {
            var node =
                ctx.Revision.FindLayer(id)
                ?? throw new InvalidLayerOperationException(
                    LayerOperationError.UnknownLayer,
                    $"No layer {id.Value}."
                );
            var transformed = PerTypeTransform.TransformPerspective(node, h, filter, ctx);
            root = TreeOps.Replace(root, id, transformed);
            if (wholeCanvas)
                continue;
            if (
                LayerFootprint.TryMeasure(node) is { } was
                && LayerFootprint.TryMeasure(transformed) is { } now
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
}

// Free-Transform commit for TransformTarget.SelectionPixels (doc 08 §Floating selection contents): the
// source layer keeps content×(1−coverage) (the cut, pinned at begin by the FloatingPixels lift), the
// floating buffer is resampled by the final matrix and over-composited back onto the cut source at its
// transformed position, and the selection mask is replaced by the transformed coverage — all one revision.
internal sealed class FloatTransformCommand(
    FloatingPixels floating,
    Matrix3x2D matrix,
    ResampleFilter commitFilter
) : DocumentCommand
{
    public override string DisplayName => "Free Transform";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        if (ctx.Revision.FindLayer(floating.SourceLayer) is not RasterLayer src)
            throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                "The floating-transform source layer is no longer present."
            );
        ctx.EnsureUnlocked(src, LayerMutationKind.Pixels);

        bool is16 = ctx.Revision.Format.Depth == PixelDepth.Unorm16;
        int unit = is16 ? 65535 : 255;
        var filter = PerTypeTransform.CommitFilterFor(commitFilter, matrix);
        var bounds = floating.Bounds;
        var origin = floating.Origin;
        var size = src.Surface.Size;

        // Resample the lifted float by the transform BEFORE opening the source writer: the resample rents
        // its own tiles and records its own delta, and the transformed origin is the float's new placement.
        var (transformedFloat, floatOffset) = SurfaceResample.Rotate(
            ctx,
            floating.Pixels,
            origin,
            matrix,
            filter
        );
        var floatSize = transformedFloat.Size;

        using var writer = ctx.OpenWriter(src.Surface);
        using var coverageReader = new MaskPixelReader(floating.Coverage);
        using var floatReader = new RasterPixelReader(transformedFloat);

        // CUT: the source retains content×(1−coverage) across the originally-lifted region.
        for (int by = 0; by < bounds.Height; by++)
        for (int bx = 0; bx < bounds.Width; bx++)
        {
            byte cov = coverageReader.At(bx, by);
            if (cov == 0)
                continue;
            int lx = origin.X + bx - src.Offset.X;
            int ly = origin.Y + by - src.Offset.Y;
            if (lx < 0 || ly < 0 || lx >= size.Width || ly >= size.Height)
                continue;
            FloatComposite.CutAlpha(writer, lx, ly, is16, 255 - cov);
        }

        // MERGE: over-composite the resampled float onto the (already cut) source at its transformed origin.
        for (int fy = 0; fy < floatSize.Height; fy++)
        for (int fx = 0; fx < floatSize.Width; fx++)
        {
            floatReader.At(fx, fy, is16, out int fb, out int fg, out int fr, out int fa);
            if (fa == 0)
                continue;
            int lx = floatOffset.X + fx - src.Offset.X;
            int ly = floatOffset.Y + fy - src.Offset.Y;
            if (lx < 0 || ly < 0 || lx >= size.Width || ly >= size.Height)
                continue;
            FloatComposite.MergeOver(writer, lx, ly, is16, unit, fb, fg, fr, fa);
        }

        var newSurface = writer.Complete(out var pixelDelta);
        ctx.RecordDelta(pixelDelta);
        var root = TreeOps.Replace(
            ctx.Revision.Root,
            src.Id,
            src.WithSurface(newSurface, src.Offset)
        );

        // The selection follows the transformed coverage (doc 04's transform-selection, this doc's kernel):
        // resample the lifted coverage by the same map into a canvas-clipped mask. An empty result deselects.
        var selection = ctx.Revision.Selection;
        var active = selection.Active;
        var canvasBounds = new RectI(
            0,
            0,
            ctx.Revision.CanvasSize.Width,
            ctx.Revision.CanvasSize.Height
        );
        var coverageToCanvas = matrix * Matrix3x2D.Translation(origin.X, origin.Y);
        var movedCoverage = SurfaceResample.RotateCanvasMask(
            ctx,
            floating.Coverage,
            coverageToCanvas,
            canvasBounds,
            ResampleFilter.Bilinear,
            out bool empty
        );
        selection = selection with
        {
            Active = empty
                ? SelectionState.None
                : SelectionState.FromMask(movedCoverage, active.IsActive ? active.Version + 1 : 1),
        };

        // Pixels change only where the lift was cut and where the resampled float landed; the source
        // layer's effects then reach `outset` beyond whatever changed. The selection is not in the
        // composite — the marching-ants outline is re-extracted for the whole viewport every frame.
        var cut = new RectI(origin.X, origin.Y, bounds.Width, bounds.Height);
        var landed = new RectI(floatOffset.X, floatOffset.Y, floatSize.Width, floatSize.Height);
        LayerFootprint.MarkVisible(ctx, LayerFootprint.Inflate(RectI.Union(cut, landed), src));
        return ctx.With(root: root, selection: selection);
    }
}

// The canonical integer straight-alpha compositing shared by the floating-selection commits (X7 canon):
// round-half-away merge in premultiplied-sum / outA form, kept bit-identical across Debug/Release JITs
// (doc 01 determinism rule). Mirrors FloatMoveCommand's math so a translate-only transform reconstructs
// the Move result exactly.
internal static class FloatComposite
{
    private const int T = TileFormat.TileSize;

    internal static void CutAlpha(SurfaceWriter w, int lx, int ly, bool is16, int keepCoverage) =>
        FloatingPixels.CutAlpha(
            w.GetTileSpan(new TileIndex(lx / T, ly / T)),
            (ly % T) * T + (lx % T),
            is16,
            keepCoverage
        );

    internal static void MergeOver(
        SurfaceWriter w,
        int lx,
        int ly,
        bool is16,
        int unit,
        int fb,
        int fg,
        int fr,
        int fa
    )
    {
        var span = w.GetTileSpan(new TileIndex(lx / T, ly / T));
        int pix = (ly % T) * T + (lx % T);
        if (is16)
        {
            var s = MemoryMarshal.Cast<byte, ushort>(span);
            Over(
                unit,
                fb,
                fg,
                fr,
                fa,
                s[pix * 4],
                s[pix * 4 + 1],
                s[pix * 4 + 2],
                s[pix * 4 + 3],
                out int ob,
                out int og,
                out int or,
                out int oa
            );
            s[pix * 4] = (ushort)ob;
            s[pix * 4 + 1] = (ushort)og;
            s[pix * 4 + 2] = (ushort)or;
            s[pix * 4 + 3] = (ushort)oa;
        }
        else
        {
            Over(
                unit,
                fb,
                fg,
                fr,
                fa,
                span[pix * 4],
                span[pix * 4 + 1],
                span[pix * 4 + 2],
                span[pix * 4 + 3],
                out int ob,
                out int og,
                out int or,
                out int oa
            );
            span[pix * 4] = (byte)ob;
            span[pix * 4 + 1] = (byte)og;
            span[pix * 4 + 2] = (byte)or;
            span[pix * 4 + 3] = (byte)oa;
        }
    }

    private static void Over(
        int unit,
        int fb,
        int fg,
        int fr,
        int fa,
        int db,
        int dg,
        int dr,
        int da,
        out int ob,
        out int og,
        out int or,
        out int oa
    )
    {
        long dAeff = ((long)da * (unit - fa) + unit / 2) / unit; // da·(1 − fa)
        long outA = fa + dAeff;
        if (outA <= 0)
        {
            ob = og = or = oa = 0;
            return;
        }
        ob = (int)(((long)fb * fa + (long)db * dAeff + outA / 2) / outA);
        og = (int)(((long)fg * fa + (long)dg * dAeff + outA / 2) / outA);
        or = (int)(((long)fr * fa + (long)dr * dAeff + outA / 2) / outA);
        oa = (int)outA;
    }
}
