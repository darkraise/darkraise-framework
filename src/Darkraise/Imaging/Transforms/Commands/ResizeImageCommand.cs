using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Transforms.Commands;

// Image Size (doc 08 §Image Size & resamplers): a pure-scale affine over the whole document. Every
// pixel-bearing surface — raster layers, every layer mask (linked or not — whole-image ops transform
// them regardless), adjustment-layer masks, named alpha channels, and the selection masks — resamples
// through X1's separable two-pass TileResampler; offsets and guides scale by the same factor; the canvas
// resizes. Text/shape carriers (post-T6) scale WITH the image by composing the scale into their parametric
// content through the ITransformableContent adapter (FR-DOC-11); a placed/fill/live-filter carrier has no
// adapter yet, so its opaque payload passes through unchanged while its mask still scales (FR-DOC-12).
public sealed class ResizeImageCommand(SizeI newSize, ResampleFilter filter) : DocumentCommand
{
    public override string DisplayName => "Image Size";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        DocumentLimits.Validate(newSize); // throws DocumentLimitException before any pixel work

        var rev = ctx.Revision;
        var oldCanvas = rev.CanvasSize;
        if (newSize == oldCanvas)
            return ctx.Revision; // no-op: ExecuteAsync's ReferenceEquals guard skips publishing

        double sx = (double)newSize.Width / oldCanvas.Width;
        double sy = (double)newSize.Height / oldCanvas.Height;

        int total =
            CountSurfaces(rev.Root)
            + rev.AlphaChannels.Length
            + (rev.Selection.Active.IsActive ? 1 : 0)
            + (rev.Selection.Stored is null ? 0 : 1);

        var rescaler = new Rescaler(ctx, sx, sy, filter, total, rev.CanvasSize);

        var root = rescaler.ScaleTree(rev.Root);
        var channels = ScaleChannels(rescaler, rev.AlphaChannels);
        var selection = ScaleSelection(ctx, rescaler, rev.Selection);
        var guides = ScaleGuides(rev.Guides, sx, sy);
        var slices = SliceTransforms.Scale(rev.Slices, sx, sy);

        ctx.MarkWholeCanvas(); // old extent
        ctx.MarkDirty(new RectI(0, 0, newSize.Width, newSize.Height)); // new extent (covers upscale)

        return ctx.With(
            root: root,
            guides: guides,
            channels: channels,
            selection: selection,
            canvasSize: newSize,
            slices: slices
        );
    }

    private static int CountSurfaces(LayerNode node)
    {
        int n = node.Common.Mask is null ? 0 : 1;
        switch (node)
        {
            case RasterLayer:
                n++;
                break;
            case GroupLayer g:
                foreach (var c in g.Children)
                    n += CountSurfaces(c);
                break;
        }
        return n;
    }

    private static ImmutableArray<AlphaChannel> ScaleChannels(Rescaler rescaler, ImmutableArray<AlphaChannel> channels)
    {
        if (channels.Length == 0)
            return channels;
        var b = ImmutableArray.CreateBuilder<AlphaChannel>(channels.Length);
        foreach (var ch in channels)
            b.Add(new AlphaChannel(ch.Id, ch.Name, rescaler.ScaleMaskOnly(ch.Surface)));
        return b.ToImmutable();
    }

    // Docs are silent on the selection under a whole-image resize (doc 04 owns transform-*selection*
    // as a separate op, doc 08 lists only layers/masks/guides/canvas). Photoshop scales the selection
    // with the image, so scale both Active and Stored via the doc-04 Alpha8 bilinear kernel. An
    // Active mask that resolves all-zero auto-deselects with a warning (doc 04 warnings-not-errors).
    private static DocumentSelection ScaleSelection(CommandContext ctx, Rescaler rescaler, DocumentSelection sel)
    {
        if (!sel.Active.IsActive && sel.Stored is null && sel.QuickMask is null)
            return sel;

        SelectionState active = SelectionState.None;
        if (sel.Active.IsActive)
        {
            ulong version = ctx.NextSelectionVersion();
            var scaled = rescaler.ScaleMaskOnly(sel.Active.Mask, ResampleFilter.Bilinear);
            var state = SelectionState.FromMask(scaled, version);
            if (state.Bounds.IsEmpty)
                ctx.AddWarning(
                    new OperationWarning(
                        "SelectionEmptyAfterResize",
                        "Resizing left nothing selected; the selection was cleared."
                    )
                );
            else
                active = state;
        }
        var stored = sel.Stored is null ? null : rescaler.ScaleMaskOnly(sel.Stored, ResampleFilter.Bilinear);
        var quickMask = sel.QuickMask is null
            ? null
            : sel.QuickMask with
            {
                Mask = rescaler.ScaleMaskOnly(sel.QuickMask.Mask, ResampleFilter.Bilinear),
            };
        return new DocumentSelection(active, stored, quickMask);
    }

    // Horizontal guides sit at a y-coordinate (scale by sy); vertical guides at an x-coordinate (sx).
    private static ImmutableArray<Guide> ScaleGuides(ImmutableArray<Guide> guides, double sx, double sy)
    {
        if (guides.Length == 0)
            return guides;
        var b = guides.ToBuilder();
        for (int i = 0; i < b.Count; i++)
        {
            double s = b[i].Orientation == GuideOrientation.Horizontal ? sy : sx;
            b[i] = b[i] with { Position = b[i].Position * s };
        }
        return b.ToImmutable();
    }

    // Maps a destination fraction into this surface's slice of the whole operation so a many-layer
    // resize reports smooth, monotonic progress (constraint 5; the TileResampler itself is cancellable).
    private sealed class SliceProgress(IProgress<OperationProgress>? inner, int index, int total) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value)
        {
            if (inner is null || total <= 0)
                return;
            double f = value.Fraction ?? 0;
            inner.Report(new OperationProgress((index + f) / total, "Resizing"));
        }
    }

    private sealed class Rescaler(CommandContext ctx, double sx, double sy, ResampleFilter filter, int total, SizeI canvas)
    {
        private int _done;

        internal GroupLayer ScaleTree(GroupLayer root) => (GroupLayer)ScaleNode(root);

        private LayerNode ScaleNode(LayerNode node)
        {
            var common = RewriteMask(node.Common, out bool maskChanged);
            switch (node)
            {
                case RasterLayer r:
                    var (surface, offset) = ScaleSurface(r.Surface, r.Offset, filter);
                    return new RasterLayer(Bump(common), surface, offset);
                case GroupLayer g:
                    var b = g.Children.ToBuilder();
                    for (int i = 0; i < b.Count; i++)
                        b[i] = ScaleNode(b[i]);
                    return new GroupLayer(maskChanged ? Bump(common) : common, b.ToImmutable());
                default:
                    // Text/shape carriers (post-T6) scale WITH the image: compose the whole-document scale
                    // into their parametric content through the T6 adapter; a present mask is scaled in
                    // `common`, and the two register. A carrier without an adapter (placed/fill/live-filter/
                    // adjustment) still passes its opaque payload through with only its mask scaled.
                    var scaledMaskNode = node.WithCommon(common);
                    return ContentTransforms.TryApply(scaledMaskNode, Matrix3x2D.Scale(sx, sy), ctx)
                        ?? node.WithCommon(maskChanged ? Bump(common) : common);
            }
        }

        private LayerCommon RewriteMask(in LayerCommon c, out bool changed)
        {
            if (c.Mask is null)
            {
                changed = false;
                return c;
            }
            var (surface, offset) = ScaleSurface(c.Mask.Surface.Surface, c.Mask.Offset, filter, c.Mask.DefaultValue);
            changed = true;
            return c with { Mask = c.Mask.With(surface: MaskSurface.FromSurface(surface), offset: offset) };
        }

        private LayerCommon Bump(in LayerCommon c) => c with { ContentVersion = ctx.NextContentVersion() };

        // Canvas-space mask (selection / alpha channel): no offset to carry.
        internal MaskSurface ScaleMaskOnly(MaskSurface m, ResampleFilter? f = null)
        {
            var (surface, _) = ScaleSurface(m.Surface, default, f ?? filter);
            return MaskSurface.FromSurface(surface);
        }

        private (TileSurface Surface, PointI Offset) ScaleSurface(
            TileSurface src,
            PointI oldOffset,
            ResampleFilter f,
            byte outside = 0
        )
        {
            int newW = Math.Max(1, RoundScaled(src.Size.Width, sx));
            int newH = Math.Max(1, RoundScaled(src.Size.Height, sy));
            var progress = new SliceProgress(ctx.Progress, _done, total);
            var scaled = TileResampler.Scale(
                src,
                Matrix3x2D.Scale(sx, sy),
                f,
                new RectI(0, 0, newW, newH),
                ctx.Store,
                EdgesOf(new RectI(oldOffset.X, oldOffset.Y, src.Size.Width, src.Size.Height)),
                out var delta,
                progress,
                outside,
                ctx.Cancellation
            );
            _done++;
            ctx.RecordDelta(delta);
            // Offset scales by the same global factor, rounded to the nearest pixel — positions may
            // drift up to half a pixel, the accepted whole-image-resample bookkeeping (matches PS).
            return (scaled, new PointI(RoundScaled(oldOffset.X, sx), RoundScaled(oldOffset.Y, sy)));
        }

        // A layer that ends inside the canvas has transparent pixels around it; one that reaches the canvas's edge does not.
        private PictureEdges EdgesOf(RectI bounds) =>
            (bounds.X <= 0 ? PictureEdges.Left : 0)
            | (bounds.Y <= 0 ? PictureEdges.Top : 0)
            | (bounds.X + bounds.Width >= canvas.Width ? PictureEdges.Right : 0)
            | (bounds.Y + bounds.Height >= canvas.Height ? PictureEdges.Bottom : 0);

        private static int RoundScaled(int v, double s) => (int)Math.Round(v * s, MidpointRounding.AwayFromZero);
    }
}
