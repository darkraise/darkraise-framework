using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Transforms.Commands;

// Crop tool (doc 08 §Crop tool, FR-XFRM-01). Three ordered steps, exactly as the design doc states:
// (1) if straightenDegrees != 0, rotate every layer (+ linked mask, + the canvas-domain selection and
//     alpha channels) about the CROP RECT's own center — not the canvas center. This reuses X5's
//     arbitrary-rotate machinery verbatim (ArbitraryRotate.Walker, SurfaceResample.RotateCanvasMask):
//     the only difference from RotateCanvasCommand(Arbitrary) is the pivot and that the canvas frame
//     itself does not move at this step. Rotating about the crop rect's own center keeps that rect
//     fixed in document coordinates, so step 2 can crop to the ORIGINAL (pre-rotation) cropRect as-is.
// (2) re-anchor the canvas to the integer-snapped crop rect: an offset shift of -snappedRect.TopLeft
//     plus a canvas-size change, reusing X4's CanvasReanchor.Remap — layer/mask offsets, alpha
//     channels, the active/stored selection (including its SelectionEmptyAfterCanvasResize clip
//     warning), and guides all shift together, identically to ResizeCanvasCommand. A zero-angle,
//     non-destructive crop touches no raster layer surface at all: ShiftNode's plain-RasterLayer case
//     only rewraps the SAME TileSurface reference under a new offset (no writer, no clone, no rent).
// (3) if deletePixelsOutside, trim every raster surface (+ linked mask) down to its intersection with
//     the new canvas via the same TranslateSurface COW rebuild X4 uses to grow a surface for
//     extensionColor — used here to shrink instead, so tiles fully outside the new canvas are simply
//     absent from the smaller surface and boundary tiles read only their in-canvas portion.
//
// Snap rule (doc 08 leaves the exact rounding an implementation choice): round each of the crop rect's
// four edges (left, top, right, bottom) independently to the nearest integer, then take width/height as
// the difference between the rounded edges. Rounding edges — not origin and size independently — keeps
// adjacent/abutting crops edge-consistent and avoids a compounding one-pixel width drift.
public sealed class CropCommand(
    RectD cropRect,
    double straightenDegrees,
    bool deletePixelsOutside,
    ResampleFilter filter
) : DocumentCommand
{
    public override string DisplayName => "Crop";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var rev = ctx.Revision;
        var oldCanvas = rev.CanvasSize;
        var oldCanvasRect = new RectI(0, 0, oldCanvas.Width, oldCanvas.Height);

        var snapped = SnapRect(cropRect);
        if (snapped.IsEmpty || RectI.Intersect(snapped, oldCanvasRect).IsEmpty)
            throw new InvalidTransformException(
                TransformErrorReason.EmptyTarget,
                "The crop rectangle does not intersect the canvas."
            );
        DocumentLimits.Validate(new SizeI(snapped.Width, snapped.Height)); // before any mutation

        var root = rev.Root;
        var channels = rev.AlphaChannels;
        var selection = rev.Selection;
        var guides = rev.Guides;

        // No lock check here (matches ResizeCanvasCommand / RotateCanvasCommand precedent): a crop
        // re-anchors and can rotate the WHOLE canvas, it is not a per-layer edit, so Position/Pixels
        // locks on individual layers do not gate it.
        if (straightenDegrees != 0)
        {
            double radians = straightenDegrees * Math.PI / 180.0;
            var pivot = new PointD(
                cropRect.X + cropRect.Width / 2.0,
                cropRect.Y + cropRect.Height / 2.0
            );
            var rotate = Matrix3x2D.Rotation(radians, pivot);

            root = new ArbitraryRotate.Walker(ctx, rotate, filter).Rewrite(root);
            channels = RotateChannels(ctx, rotate, oldCanvasRect, filter, channels);
            selection = RotateSelection(ctx, rotate, oldCanvasRect, selection);
            if (guides.Length > 0)
            {
                ctx.AddWarning(
                    new OperationWarning(
                        "GuidesDroppedOnRotate",
                        "Guides were removed because straightening does not keep them axis-aligned."
                    )
                );
                guides = ImmutableArray<Guide>.Empty;
            }
        }

        int dx = -snapped.X;
        int dy = -snapped.Y;
        var newCanvas = new SizeI(snapped.Width, snapped.Height);
        var (shiftedRoot, shiftedChannels, shiftedSelection, shiftedGuides) = CanvasReanchor.Remap(
            ctx,
            root,
            channels,
            selection,
            guides,
            oldCanvas,
            newCanvas,
            dx,
            dy,
            extensionColor: null
        );

        var finalRoot = deletePixelsOutside
            ? (GroupLayer)TrimNode(
                shiftedRoot,
                new RectI(0, 0, newCanvas.Width, newCanvas.Height),
                ctx
            )
            : shiftedRoot;

        ctx.MarkWholeCanvas(); // old extent (ctx.Revision's true, pre-command canvas)
        ctx.MarkDirty(new RectI(0, 0, newCanvas.Width, newCanvas.Height)); // new extent

        var documentMap = Matrix3x2D.Translation(dx, dy);
        if (straightenDegrees != 0)
            documentMap *= Matrix3x2D.Rotation(
                straightenDegrees * Math.PI / 180.0,
                new PointD(cropRect.X + cropRect.Width / 2.0, cropRect.Y + cropRect.Height / 2.0)
            );

        return ctx.With(
            root: finalRoot,
            guides: shiftedGuides,
            channels: shiftedChannels,
            selection: shiftedSelection,
            canvasSize: newCanvas,
            develop: Develop.DevelopFollow.After(rev, documentMap, finalRoot)
        );
    }

    internal static RectI SnapRect(RectD r)
    {
        int x0 = (int)Math.Round(r.X, MidpointRounding.AwayFromZero);
        int y0 = (int)Math.Round(r.Y, MidpointRounding.AwayFromZero);
        int x1 = (int)Math.Round(r.X + r.Width, MidpointRounding.AwayFromZero);
        int y1 = (int)Math.Round(r.Y + r.Height, MidpointRounding.AwayFromZero);
        return new RectI(x0, y0, x1 - x0, y1 - y0);
    }

    // ---- straighten: canvas-domain (selection / alpha channel) rotation ---------------------------
    // Mirrors ArbitraryRotate's TransformChannels/TransformSelection, but into a FIXED destination
    // rect: the canvas frame does not move at this step, only the content rotates about the crop
    // rect's own center.

    private static ImmutableArray<AlphaChannel> RotateChannels(
        CommandContext ctx,
        Matrix3x2D rotate,
        RectI destBounds,
        ResampleFilter filter,
        ImmutableArray<AlphaChannel> channels
    )
    {
        if (channels.Length == 0)
            return channels;
        var b = ImmutableArray.CreateBuilder<AlphaChannel>(channels.Length);
        foreach (var ch in channels)
        {
            var mask = SurfaceResample.RotateCanvasMask(
                ctx,
                ch.Surface,
                rotate,
                destBounds,
                filter,
                out _
            );
            b.Add(new AlphaChannel(ch.Id, ch.Name, mask));
        }
        return b.ToImmutable();
    }

    private static DocumentSelection RotateSelection(
        CommandContext ctx,
        Matrix3x2D rotate,
        RectI destBounds,
        DocumentSelection sel
    )
    {
        if (!sel.Active.IsActive && sel.Stored is null && sel.QuickMask is null)
            return sel;
        var active = SelectionState.None;
        if (sel.Active.IsActive)
        {
            var mask = SurfaceResample.RotateCanvasMask(
                ctx,
                sel.Active.Mask,
                rotate,
                destBounds,
                ResampleFilter.Bilinear,
                out bool empty
            );
            if (empty)
                ctx.AddWarning(
                    new OperationWarning(
                        "SelectionEmptyAfterRotate",
                        "Straightening left nothing selected; the selection was cleared."
                    )
                );
            else
                active = SelectionState.FromMask(mask, sel.Active.Version + 1);
        }
        var stored = sel.Stored is null
            ? null
            : SurfaceResample.RotateCanvasMask(
                ctx,
                sel.Stored,
                rotate,
                destBounds,
                ResampleFilter.Bilinear,
                out _
            );
        var quickMask = sel.QuickMask is null
            ? null
            : sel.QuickMask with
            {
                Mask = SurfaceResample.RotateCanvasMask(
                    ctx,
                    sel.QuickMask.Mask,
                    rotate,
                    destBounds,
                    ResampleFilter.Bilinear,
                    out _
                ),
            };
        return new DocumentSelection(active, stored, quickMask);
    }

    // ---- deletePixelsOutside: trim raster surfaces (+ linked masks) to the new canvas --------------
    // Dormant content (text/shape/placed/linked/fill/live-filter/adjustment) has no raster surface of
    // its own to trim and passes through unchanged (X3/X5 precedent).

    private static LayerNode TrimNode(LayerNode node, RectI canvasRect, CommandContext ctx)
    {
        switch (node)
        {
            case RasterLayer r:
                return TrimRaster(r, canvasRect, ctx);
            case GroupLayer g:
                var b = g.Children.ToBuilder();
                for (int i = 0; i < b.Count; i++)
                    b[i] = TrimNode(b[i], canvasRect, ctx);
                return g.WithChildren(b.ToImmutable());
            default:
                return node;
        }
    }

    private static RasterLayer TrimRaster(RasterLayer r, RectI canvasRect, CommandContext ctx)
    {
        var layerRect = new RectI(
            r.Offset.X,
            r.Offset.Y,
            r.Surface.Size.Width,
            r.Surface.Size.Height
        );
        var (surface, offset, layerChanged) = TrimSurface(
            r.Surface,
            r.Offset,
            layerRect,
            canvasRect,
            ctx
        );

        var mask = r.Common.Mask;
        bool maskChanged = false;
        if (mask is not null)
        {
            var maskRect = new RectI(
                mask.Offset.X,
                mask.Offset.Y,
                mask.Surface.Size.Width,
                mask.Surface.Size.Height
            );
            var (maskSurface, maskOffset, changed) = TrimSurface(
                mask.Surface.Surface,
                mask.Offset,
                maskRect,
                canvasRect,
                ctx
            );
            maskChanged = changed;
            if (changed)
                mask = mask.With(surface: MaskSurface.FromSurface(maskSurface), offset: maskOffset);
        }

        if (!layerChanged && !maskChanged)
            return r; // already fully on-canvas: nothing to trim, surface references kept

        var common = r.Common with { ContentVersion = ctx.NextContentVersion(), Mask = mask };
        return new RasterLayer(common, surface, offset);
    }

    private static (TileSurface Surface, PointI Offset, bool Changed) TrimSurface(
        TileSurface src,
        PointI srcOffset,
        RectI srcRect,
        RectI canvasRect,
        CommandContext ctx
    )
    {
        var overlap = RectI.Intersect(srcRect, canvasRect);
        if (overlap == srcRect)
            return (src, srcOffset, false); // already fully on-canvas

        if (overlap.IsEmpty)
        {
            // Wholly outside the trimmed canvas: collapse to a single cleared pixel clamped on-canvas,
            // so a content-bounds query (RevealAllCommand) never sees stray off-canvas content that
            // deletePixelsOutside was meant to remove.
            var clamped = new PointI(
                Math.Clamp(srcRect.X, 0, Math.Max(0, canvasRect.Width - 1)),
                Math.Clamp(srcRect.Y, 0, Math.Max(0, canvasRect.Height - 1))
            );
            return (
                TileSurface.CreateUniform(new SizeI(1, 1), src.Format, 0ul, ctx.Store),
                clamped,
                true
            );
        }

        int dx = srcOffset.X - overlap.X;
        int dy = srcOffset.Y - overlap.Y;
        var trimmed = CanvasReanchor.TranslateSurface(
            src,
            new SizeI(overlap.Width, overlap.Height),
            dx,
            dy,
            0ul,
            ctx
        );
        return (trimmed, new PointI(overlap.X, overlap.Y), true);
    }
}
