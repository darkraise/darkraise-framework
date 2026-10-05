using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Transforms.Commands;

public enum RotationKind : byte
{
    Cw90,
    Ccw90,
    Half,
    Arbitrary,
}

public enum FlipAxis : byte
{
    Horizontal,
    Vertical,
}

// The five orthogonal moves collapse rotate/flip into one exact-permutation engine. FlipH/FlipV are
// separated out from the two 90° rotations because they preserve dimensions while the rotations swap
// width and height.
internal enum OrthoOp : byte
{
    Cw90,
    Ccw90,
    Half,
    FlipH,
    FlipV,
}

// Rotate & flip (doc 08 §Rotate & flip, FR-XFRM-04). 90°/180°/mirror are BIT-LOSSLESS integer
// permutations: the destination surface is allocated at the rotated dimensions and each destination
// pixel gathers the exact source pixel (a raw byte-for-byte move, correct at 8- and 16-bit). Arbitrary
// canvas rotation is the one resampling path: every layer rotates about the canvas center through the
// X1 sampler and the canvas expands to the rotated bounds (DocumentLimits validated first).
//
// Text/shape carriers (post-T6) rotate/flip WITH the canvas by composing the whole-canvas ortho matrix
// (CanvasContentMatrix) into their content transform through the ITransformableContent adapter, staying
// parametric; their masks transform alongside. A placed/fill/live-filter/adjustment carrier still has no
// adapter, so its opaque payload passes through unchanged while its mask transforms — deferred until the
// doc-07 placed-matrix-composition seam lands.
internal static class OrthoTransform
{
    internal static OrthoOp From(RotationKind kind) =>
        kind switch
        {
            RotationKind.Cw90 => OrthoOp.Cw90,
            RotationKind.Ccw90 => OrthoOp.Ccw90,
            RotationKind.Half => OrthoOp.Half,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    internal static OrthoOp From(FlipAxis axis) =>
        axis == FlipAxis.Horizontal ? OrthoOp.FlipH : OrthoOp.FlipV;

    internal static SizeI DestDims(OrthoOp op, SizeI src) =>
        op is OrthoOp.Cw90 or OrthoOp.Ccw90
            ? new SizeI(src.Height, src.Width)
            : new SizeI(src.Width, src.Height);

    // Destination→source gather. Derived (and each verified against its inverse) so that a full turn of
    // 90s, or a doubled flip/180, is the identity permutation:
    //   Cw90:  dst(dx,dy) ← src(dy,        H-1-dx)
    //   Ccw90: dst(dx,dy) ← src(W-1-dy,    dx)
    //   Half:  dst(dx,dy) ← src(W-1-dx,    H-1-dy)
    //   FlipH: dst(dx,dy) ← src(W-1-dx,    dy)
    //   FlipV: dst(dx,dy) ← src(dx,        H-1-dy)
    private static (int X, int Y) Gather(OrthoOp op, int dx, int dy, int srcW, int srcH) =>
        op switch
        {
            OrthoOp.Cw90 => (dy, srcH - 1 - dx),
            OrthoOp.Ccw90 => (srcW - 1 - dy, dx),
            OrthoOp.Half => (srcW - 1 - dx, srcH - 1 - dy),
            OrthoOp.FlipH => (srcW - 1 - dx, dy),
            _ => (dx, srcH - 1 - dy),
        };

    // A whole-canvas op rotates the entire document frame, so any document-space surface (a layer, its
    // mask) keeps its pixels but relocates. New offset per op, using the surface's own dims and the old
    // canvas dims (holds for negative offsets and off-canvas content — FR-DOC-02):
    //   Cw90:  (CH-oy-lh, ox)          Ccw90: (oy, CW-ox-lw)
    //   Half:  (CW-ox-lw, CH-oy-lh)    FlipH: (CW-ox-lw, oy)     FlipV: (ox, CH-oy-lh)
    internal static PointI CanvasOffset(OrthoOp op, PointI off, SizeI dims, SizeI canvas)
    {
        int ox = off.X,
            oy = off.Y,
            lw = dims.Width,
            lh = dims.Height,
            cw = canvas.Width,
            ch = canvas.Height;
        return op switch
        {
            OrthoOp.Cw90 => new PointI(ch - oy - lh, ox),
            OrthoOp.Ccw90 => new PointI(oy, cw - ox - lw),
            OrthoOp.Half => new PointI(cw - ox - lw, ch - oy - lh),
            OrthoOp.FlipH => new PointI(cw - ox - lw, oy),
            _ => new PointI(ox, ch - oy - lh),
        };
    }

    // Forward document-space map of a whole-canvas ortho op: where a point in the OLD (CW×CH) canvas lands
    // in the NEW canvas, as a Matrix3x2D. Composed into a parametric carrier's content transform (via the
    // T6 adapter) so text/shape rotate/flip WITH the canvas — the raster path uses the exact pixel
    // permutation above, and the two agree up to the pixel-corner convention. Each row is the forward inverse
    // of Gather, cross-checked against CanvasOffset:
    //   Cw90: (x,y)→(CH−y, x)   Ccw90: (x,y)→(y, CW−x)   Half: (x,y)→(CW−x, CH−y)
    //   FlipH: (x,y)→(CW−x, y)  FlipV: (x,y)→(x, CH−y)
    internal static Matrix3x2D CanvasContentMatrix(OrthoOp op, SizeI oldCanvas)
    {
        double cw = oldCanvas.Width,
            ch = oldCanvas.Height;
        return op switch
        {
            OrthoOp.Cw90 => new Matrix3x2D(0, -1, 1, 0, ch, 0),
            OrthoOp.Ccw90 => new Matrix3x2D(0, 1, -1, 0, 0, cw),
            OrthoOp.Half => new Matrix3x2D(-1, 0, 0, -1, cw, ch),
            OrthoOp.FlipH => new Matrix3x2D(-1, 0, 0, 1, cw, 0),
            _ => new Matrix3x2D(1, 0, 0, -1, 0, ch),
        };
    }

    // A per-layer op rotates one layer about its content-bounds center C (PS in-place behavior), leaving
    // the rest of the document put. c2 = 2·C carried as integers so the center is exact when the rotated
    // dimension parities match; the arithmetic right shift is a floor-divide that snaps the half-pixel
    // residue consistently otherwise. The layer and its mask pass the SAME layer center so they stay
    // aligned. Derived by rotating each surface's rect about C (see doc 08 §Per-type transform).
    internal static PointI LayerOffset(OrthoOp op, PointI off, SizeI dims, int c2x, int c2y)
    {
        int a = off.X,
            b = off.Y,
            w = dims.Width,
            h = dims.Height;
        return op switch
        {
            OrthoOp.Cw90 => new PointI((c2x + c2y - 2 * b - 2 * h) >> 1, (c2y - c2x + 2 * a) >> 1),
            OrthoOp.Ccw90 => new PointI((c2x - c2y + 2 * b) >> 1, (c2x + c2y - 2 * a - 2 * w) >> 1),
            OrthoOp.Half => new PointI(c2x - a - w, c2y - b - h),
            OrthoOp.FlipH => new PointI(c2x - a - w, b),
            _ => new PointI(a, c2y - b - h),
        };
    }

    internal static TileSurface Permute(TileSurface src, OrthoOp op, CommandContext ctx)
    {
        var format = src.Format;
        int bpp = format.BytesPerPixel;
        int srcW = src.Size.Width,
            srcH = src.Size.Height;
        var destSize = DestDims(op, src.Size);
        int destW = destSize.Width,
            destH = destSize.Height;

        var dest = TileSurface.CreateUniform(destSize, format, 0ul, ctx.Store);
        using var writer = new SurfaceWriter(dest, ctx.Store);
        var reader = new RawTileReader(src);
        int ts = TileFormat.TileSize;
        var (tilesX, tilesY) = TileMath.TileCount(destSize);
        var scratch = new byte[format.BytesPerTile];

        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            ctx.Cancellation.ThrowIfCancellationRequested();
            Array.Clear(scratch);
            bool any = false;
            int baseX = tx * ts,
                baseY = ty * ts;
            int cols = Math.Min(ts, destW - baseX),
                rows = Math.Min(ts, destH - baseY);
            for (int py = 0; py < rows; py++)
            for (int px = 0; px < cols; px++)
            {
                var (sx, sy) = Gather(op, baseX + px, baseY + py, srcW, srcH);
                int di = (py * ts + px) * bpp;
                if (reader.TryCopyPixel(sx, sy, scratch.AsSpan(di, bpp)))
                    for (int k = 0; k < bpp; k++)
                        any |= scratch[di + k] != 0;
            }
            if (any)
                scratch.CopyTo(writer.GetTileSpan(new TileIndex(tx, ty)));
        }

        var result = writer.Complete(out var delta);
        ctx.RecordDelta(delta);
        return result;
    }

    internal static MaskSurface PermuteMask(MaskSurface mask, OrthoOp op, CommandContext ctx) =>
        MaskSurface.FromSurface(Permute(mask.Surface, op, ctx));

    internal static ImmutableArray<Guide> RemapGuides(
        OrthoOp op,
        ImmutableArray<Guide> guides,
        SizeI canvas
    )
    {
        if (guides.Length == 0)
            return guides;
        double cw = canvas.Width,
            ch = canvas.Height;
        var b = ImmutableArray.CreateBuilder<Guide>(guides.Length);
        foreach (var g in guides)
        {
            bool horizontal = g.Orientation == GuideOrientation.Horizontal;
            double p = g.Position;
            (GuideOrientation o, double np) = op switch
            {
                OrthoOp.Cw90 => horizontal
                    ? (GuideOrientation.Vertical, ch - p)
                    : (GuideOrientation.Horizontal, p),
                OrthoOp.Ccw90 => horizontal
                    ? (GuideOrientation.Vertical, p)
                    : (GuideOrientation.Horizontal, cw - p),
                OrthoOp.Half => horizontal
                    ? (GuideOrientation.Horizontal, ch - p)
                    : (GuideOrientation.Vertical, cw - p),
                OrthoOp.FlipH => horizontal
                    ? (GuideOrientation.Horizontal, p)
                    : (GuideOrientation.Vertical, cw - p),
                _ => horizontal
                    ? (GuideOrientation.Horizontal, ch - p)
                    : (GuideOrientation.Vertical, p),
            };
            b.Add(g with { Orientation = o, Position = np });
        }
        return b.ToImmutable();
    }

    // Raw byte-level source reader: buffer tiles are cached whole, uniform tiles decode a single pixel
    // on demand (no full-tile materialization, so a mostly-transparent surface stays cheap). Copies the
    // exact bpp bytes so the permutation is bit-lossless at any depth/channel count.
    private sealed class RawTileReader
    {
        private readonly TileSurface _surface;
        private readonly Dictionary<TileIndex, byte[]> _buffers = new();
        private readonly Dictionary<TileIndex, ulong> _uniforms = new();
        private readonly int _width,
            _height,
            _bpp;

        internal RawTileReader(TileSurface surface)
        {
            _surface = surface;
            _width = surface.Size.Width;
            _height = surface.Size.Height;
            _bpp = surface.Format.BytesPerPixel;
        }

        internal bool TryCopyPixel(int x, int y, Span<byte> dst)
        {
            if ((uint)x >= (uint)_width || (uint)y >= (uint)_height)
                return false;
            int ts = TileFormat.TileSize;
            var ti = new TileIndex(x / ts, y / ts);
            int i = ((y % ts) * ts + (x % ts)) * _bpp;
            if (_buffers.TryGetValue(ti, out var data))
            {
                data.AsSpan(i, _bpp).CopyTo(dst);
                return true;
            }
            if (_uniforms.TryGetValue(ti, out ulong cached))
            {
                WriteUniform(cached, dst);
                return true;
            }
            if (_surface.TryGetUniform(ti, out ulong value))
            {
                _uniforms[ti] = value;
                WriteUniform(value, dst);
                return true;
            }
            using var lease = _surface.ReadTile(ti);
            data = lease.Pixels.ToArray();
            _buffers[ti] = data;
            data.AsSpan(i, _bpp).CopyTo(dst);
            return true;
        }

        private void WriteUniform(ulong value, Span<byte> dst)
        {
            Span<byte> tmp = stackalloc byte[8];
            BitConverter.TryWriteBytes(tmp, value);
            tmp[.._bpp].CopyTo(dst);
        }
    }
}

// Canvas rotate/flip: 90/180/mirror is an exact permutation of every canvas-sized raster (layer
// surfaces + masks, adjustment/dormant masks, alpha channels, both selection masks), with layer/mask
// offsets and guides remapped and the canvas dimensions swapped for the 90s. Arbitrary angle resamples
// all layers about the canvas center and expands the canvas to the rotated bounds.
public sealed class RotateCanvasCommand(
    RotationKind kind,
    double arbitraryDegrees = 0,
    ResampleFilter filter = ResampleFilter.Bicubic
) : DocumentCommand
{
    public override string DisplayName => "Rotate Canvas";

    protected internal override DocumentRevision Apply(CommandContext ctx) =>
        kind == RotationKind.Arbitrary
            ? ArbitraryRotate.Apply(ctx, arbitraryDegrees, filter)
            : CanvasOrtho.Apply(ctx, OrthoTransform.From(kind));
}

public sealed class FlipCanvasCommand(FlipAxis axis) : DocumentCommand
{
    public override string DisplayName => "Flip Canvas";

    protected internal override DocumentRevision Apply(CommandContext ctx) =>
        CanvasOrtho.Apply(ctx, OrthoTransform.From(axis));
}

// Shared whole-canvas exact-permutation apply for both rotate-90/180 and flip. Every canvas-sized raster
// permutes; layer/mask offsets remap; guides remap; canvas dims swap for the 90s (identity for flips/180).
internal static class CanvasOrtho
{
    internal static DocumentRevision Apply(CommandContext ctx, OrthoOp op)
    {
        var rev = ctx.Revision;
        var oldCanvas = rev.CanvasSize;
        var newCanvas = OrthoTransform.DestDims(op, oldCanvas);

        var root = new Walker(ctx, op, oldCanvas).Rewrite(rev.Root);
        var channels = TransformChannels(ctx, op, rev.AlphaChannels);
        var selection = TransformSelection(ctx, op, rev.Selection);
        var guides = OrthoTransform.RemapGuides(op, rev.Guides, oldCanvas);

        ctx.MarkWholeCanvas();
        ctx.MarkDirty(new RectI(0, 0, newCanvas.Width, newCanvas.Height));

        return ctx.With(
            root: root,
            guides: guides,
            channels: channels,
            selection: selection,
            canvasSize: newCanvas,
            develop: Develop.DevelopFollow.After(
                rev,
                OrthoTransform.CanvasContentMatrix(op, oldCanvas),
                root
            )
        );
    }

    private static ImmutableArray<AlphaChannel> TransformChannels(
        CommandContext ctx,
        OrthoOp op,
        ImmutableArray<AlphaChannel> channels
    )
    {
        if (channels.Length == 0)
            return channels;
        var b = ImmutableArray.CreateBuilder<AlphaChannel>(channels.Length);
        foreach (var ch in channels)
            b.Add(
                new AlphaChannel(ch.Id, ch.Name, OrthoTransform.PermuteMask(ch.Surface, op, ctx))
            );
        return b.ToImmutable();
    }

    private static DocumentSelection TransformSelection(
        CommandContext ctx,
        OrthoOp op,
        DocumentSelection sel
    )
    {
        if (!sel.Active.IsActive && sel.Stored is null && sel.QuickMask is null)
            return sel;
        var active = SelectionState.None;
        if (sel.Active.IsActive)
        {
            var mask = OrthoTransform.PermuteMask(sel.Active.Mask, op, ctx);
            active = SelectionState.FromMask(mask, sel.Active.Version + 1);
        }
        var stored = sel.Stored is null ? null : OrthoTransform.PermuteMask(sel.Stored, op, ctx);
        var quickMask = sel.QuickMask is null
            ? null
            : sel.QuickMask with
            {
                Mask = OrthoTransform.PermuteMask(sel.QuickMask.Mask, op, ctx),
            };
        return new DocumentSelection(active, stored, quickMask);
    }

    private sealed class Walker(CommandContext ctx, OrthoOp op, SizeI oldCanvas)
    {
        private readonly Matrix3x2D _contentMatrix = OrthoTransform.CanvasContentMatrix(
            op,
            oldCanvas
        );

        internal GroupLayer Rewrite(GroupLayer root) => (GroupLayer)Node(root);

        private LayerNode Node(LayerNode node)
        {
            var common = RewriteMask(node.Common, out bool maskChanged);
            switch (node)
            {
                case RasterLayer r:
                    var surface = OrthoTransform.Permute(r.Surface, op, ctx);
                    var offset = OrthoTransform.CanvasOffset(
                        op,
                        r.Offset,
                        r.Surface.Size,
                        oldCanvas
                    );
                    return new RasterLayer(Bump(common), surface, offset);
                case GroupLayer g:
                    var b = g.Children.ToBuilder();
                    for (int i = 0; i < b.Count; i++)
                        b[i] = Node(b[i]);
                    return new GroupLayer(maskChanged ? Bump(common) : common, b.ToImmutable());
                default:
                    // Content carrier: rotate/flip the parametric content through the T6 adapter so text/
                    // shape follow the canvas; its mask (permuted + offset-remapped in `common`) still
                    // registers. A carrier without an adapter (placed content) stays a dormant pass-through.
                    var permuted = node.WithCommon(common);
                    return ContentTransforms.TryApply(permuted, _contentMatrix, ctx)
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
            var mask = OrthoTransform.PermuteMask(c.Mask.Surface, op, ctx);
            var offset = OrthoTransform.CanvasOffset(
                op,
                c.Mask.Offset,
                c.Mask.Surface.Size,
                oldCanvas
            );
            changed = true;
            return c with { Mask = c.Mask.With(surface: mask, offset: offset) };
        }

        private LayerCommon Bump(in LayerCommon c) =>
            c with
            {
                ContentVersion = ctx.NextContentVersion(),
            };
    }
}

// Per-layer rotate: the targeted raster layers (and their masks) permute about each layer's own content
// center; the canvas, selection, guides, and every other layer are untouched (AC). Arbitrary angle
// resamples the targeted layers about their content centers, expanding each layer's surface.
public sealed class RotateLayersCommand(
    ImmutableArray<LayerId> ids,
    RotationKind kind,
    double arbitraryDegrees = 0,
    ResampleFilter filter = ResampleFilter.Bicubic
) : DocumentCommand
{
    public override string DisplayName => "Rotate Layer";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var targets = LayerTargets.Validate(ctx, ids);
        if (kind == RotationKind.Arbitrary)
        {
            double radians = arbitraryDegrees * Math.PI / 180.0;
            var root = new PerLayerResampleWalker(ctx, targets, radians, filter).Rewrite(
                ctx.Revision.Root
            );
            ctx.MarkWholeCanvas();
            return ctx.With(
                root: root,
                develop: Develop.DevelopFollow.AfterBaseMoved(
                    ctx.Revision,
                    root,
                    (old, _) =>
                        Matrix3x2D.Rotation(
                            radians,
                            new PointD(
                                old.Offset.X + old.Surface.Size.Width / 2.0,
                                old.Offset.Y + old.Surface.Size.Height / 2.0
                            )
                        )
                )
            );
        }
        else
        {
            var op = OrthoTransform.From(kind);
            var root = new PerLayerOrthoWalker(ctx, targets, op).Rewrite(ctx.Revision.Root);
            ctx.MarkWholeCanvas();
            return ctx.With(
                root: root,
                develop: Develop.DevelopFollow.AfterBaseMoved(
                    ctx.Revision,
                    root,
                    (old, moved) =>
                        Matrix3x2D.Translation(moved.Offset.X, moved.Offset.Y)
                        * OrthoTransform.CanvasContentMatrix(op, old.Surface.Size)
                        * Matrix3x2D.Translation(-old.Offset.X, -old.Offset.Y)
                )
            );
        }
    }
}

public sealed class FlipLayersCommand(ImmutableArray<LayerId> ids, FlipAxis axis) : DocumentCommand
{
    public override string DisplayName => "Flip Layer";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var targets = LayerTargets.Validate(ctx, ids);
        var op = OrthoTransform.From(axis);
        var root = new PerLayerOrthoWalker(ctx, targets, op).Rewrite(ctx.Revision.Root);
        ctx.MarkWholeCanvas();
        return ctx.With(
            root: root,
            develop: Develop.DevelopFollow.AfterBaseMoved(
                ctx.Revision,
                root,
                (old, moved) =>
                    Matrix3x2D.Translation(moved.Offset.X, moved.Offset.Y)
                    * OrthoTransform.CanvasContentMatrix(op, old.Surface.Size)
                    * Matrix3x2D.Translation(-old.Offset.X, -old.Offset.Y)
            )
        );
    }
}

internal static class LayerTargets
{
    internal static HashSet<LayerId> Validate(CommandContext ctx, ImmutableArray<LayerId> ids)
    {
        if (ids.IsDefaultOrEmpty)
            throw new InvalidTransformException(
                TransformErrorReason.EmptyTarget,
                "No layers were specified for the transform."
            );
        var set = new HashSet<LayerId>();
        foreach (var id in ids)
        {
            if (ctx.Revision.FindLayer(id) is not RasterLayer)
                throw new InvalidTransformException(
                    TransformErrorReason.TargetNotTransformable,
                    $"Layer {id.Value} is not a raster layer and cannot be rotated or flipped."
                );
            set.Add(id);
        }
        return set;
    }
}

internal sealed class PerLayerOrthoWalker(CommandContext ctx, HashSet<LayerId> targets, OrthoOp op)
{
    internal GroupLayer Rewrite(GroupLayer root) => (GroupLayer)Node(root, out _);

    private LayerNode Node(LayerNode node, out bool changed)
    {
        switch (node)
        {
            case RasterLayer r when targets.Contains(r.Id):
                changed = true;
                return Transform(r);
            case GroupLayer g:
                var b = g.Children.ToBuilder();
                bool any = false;
                for (int i = 0; i < b.Count; i++)
                {
                    b[i] = Node(b[i], out bool c);
                    any |= c;
                }
                if (!any)
                {
                    changed = false;
                    return g;
                }
                changed = true;
                return g.WithChildren(b.ToImmutable());
            default:
                changed = false;
                return node;
        }
    }

    private RasterLayer Transform(RasterLayer r)
    {
        int c2x = 2 * r.Offset.X + r.Surface.Size.Width;
        int c2y = 2 * r.Offset.Y + r.Surface.Size.Height;

        var surface = OrthoTransform.Permute(r.Surface, op, ctx);
        var offset = OrthoTransform.LayerOffset(op, r.Offset, r.Surface.Size, c2x, c2y);
        var common = r.Common with { ContentVersion = ctx.NextContentVersion() };
        if (r.Common.Mask is { } mask)
        {
            var maskSurface = OrthoTransform.PermuteMask(mask.Surface, op, ctx);
            var maskOffset = OrthoTransform.LayerOffset(
                op,
                mask.Offset,
                mask.Surface.Size,
                c2x,
                c2y
            );
            common = common with { Mask = mask.With(surface: maskSurface, offset: maskOffset) };
        }
        return new RasterLayer(common, surface, offset);
    }
}

internal sealed class PerLayerResampleWalker(
    CommandContext ctx,
    HashSet<LayerId> targets,
    double radians,
    ResampleFilter filter
)
{
    internal GroupLayer Rewrite(GroupLayer root) => (GroupLayer)Node(root, out _);

    private LayerNode Node(LayerNode node, out bool changed)
    {
        switch (node)
        {
            case RasterLayer r when targets.Contains(r.Id):
                changed = true;
                return Transform(r);
            case GroupLayer g:
                var b = g.Children.ToBuilder();
                bool any = false;
                for (int i = 0; i < b.Count; i++)
                {
                    b[i] = Node(b[i], out bool c);
                    any |= c;
                }
                if (!any)
                {
                    changed = false;
                    return g;
                }
                changed = true;
                return g.WithChildren(b.ToImmutable());
            default:
                changed = false;
                return node;
        }
    }

    private RasterLayer Transform(RasterLayer r)
    {
        var center = new PointD(
            r.Offset.X + r.Surface.Size.Width / 2.0,
            r.Offset.Y + r.Surface.Size.Height / 2.0
        );
        var rotate = Matrix3x2D.Rotation(radians, center);
        var (surface, offset) = SurfaceResample.Rotate(ctx, r.Surface, r.Offset, rotate, filter);
        var common = r.Common with { ContentVersion = ctx.NextContentVersion() };
        if (r.Common.Mask is { } mask)
        {
            var (maskSurface, maskOffset) = SurfaceResample.RotateMask(
                ctx,
                mask.Surface,
                mask.Offset,
                rotate,
                filter
            );
            common = common with { Mask = mask.With(surface: maskSurface, offset: maskOffset) };
        }
        return new RasterLayer(common, surface, offset);
    }
}

// Shared arbitrary-angle resample of one surface through a document-space matrix. The matrix maps
// document space to the new document space; the surface's own offset is folded in so the sampler gathers
// straight from source-pixel space into the rotated bounding box (the returned offset).
internal static class SurfaceResample
{
    internal static (TileSurface Surface, PointI Offset) Rotate(
        CommandContext ctx,
        TileSurface src,
        PointI srcOffset,
        Matrix3x2D docToNew,
        ResampleFilter filter
    )
    {
        var model = docToNew * Matrix3x2D.Translation(srcOffset.X, srcOffset.Y);
        var bounds = RotatedBounds(model, src.Size);
        var surface = Resampler.Resample(
            src,
            TransformModel.Affine(model),
            filter,
            bounds,
            ctx.Store,
            out var delta,
            ctx.Progress,
            ctx.Cancellation
        );
        ctx.RecordDelta(delta);
        return (surface, new PointI(bounds.X, bounds.Y));
    }

    internal static (MaskSurface Surface, PointI Offset) RotateMask(
        CommandContext ctx,
        MaskSurface src,
        PointI srcOffset,
        Matrix3x2D docToNew,
        ResampleFilter filter
    )
    {
        var (surface, offset) = Rotate(ctx, src.Surface, srcOffset, docToNew, filter);
        return (MaskSurface.FromSurface(surface), offset);
    }

    // Canvas-space mask (selection / alpha channel): no offset, resampled into a fixed destination rect.
    internal static MaskSurface RotateCanvasMask(
        CommandContext ctx,
        MaskSurface src,
        Matrix3x2D docToNew,
        RectI destBounds,
        ResampleFilter filter,
        out bool empty
    )
    {
        var surface = Resampler.Resample(
            src.Surface,
            TransformModel.Affine(docToNew),
            filter,
            destBounds,
            ctx.Store,
            out var delta,
            ctx.Progress,
            ctx.Cancellation
        );
        ctx.RecordDelta(delta);
        var mask = MaskSurface.FromSurface(surface);
        empty = MaskCombine.TightBounds(mask).IsEmpty;
        return mask;
    }

    internal static RectI RotatedBounds(Matrix3x2D model, SizeI src)
    {
        double w = src.Width,
            h = src.Height;
        var p0 = model.Transform(new PointD(0, 0));
        var p1 = model.Transform(new PointD(w, 0));
        var p2 = model.Transform(new PointD(w, h));
        var p3 = model.Transform(new PointD(0, h));
        double minX = Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X));
        double minY = Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y));
        double maxX = Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X));
        double maxY = Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y));
        int ox = (int)Math.Floor(minX),
            oy = (int)Math.Floor(minY);
        int width = Math.Max(1, (int)Math.Ceiling(maxX) - ox),
            height = Math.Max(1, (int)Math.Ceiling(maxY) - oy);
        return new RectI(ox, oy, width, height);
    }

    // Projective twin of Rotate (doc 08 §Distort & Perspective, X9). The surface offset is folded into the
    // homography as a translation (composed via projective multiply), and the surface resamples into the
    // AABB of its four projected corners. The returned offset is that AABB origin — never canvas-clipped, so
    // off-canvas content survives (FR-DOC-02), exactly like the affine path.
    internal static (TileSurface Surface, PointI Offset) RotatePerspective(
        CommandContext ctx,
        TileSurface src,
        PointI srcOffset,
        Homography docToNew,
        ResampleFilter filter
    )
    {
        var toDoc = new Homography(1, 0, srcOffset.X, 0, 1, srcOffset.Y, 0, 0, 1);
        var model = docToNew * toDoc;
        var bounds = PerspectiveBounds(model, src.Size);
        var surface = Resampler.Resample(
            src,
            TransformModel.Perspective(model),
            filter,
            bounds,
            ctx.Store,
            out var delta,
            ctx.Progress,
            ctx.Cancellation
        );
        ctx.RecordDelta(delta);
        return (surface, new PointI(bounds.X, bounds.Y));
    }

    internal static (MaskSurface Surface, PointI Offset) RotatePerspectiveMask(
        CommandContext ctx,
        MaskSurface src,
        PointI srcOffset,
        Homography docToNew,
        ResampleFilter filter
    )
    {
        var (surface, offset) = RotatePerspective(ctx, src.Surface, srcOffset, docToNew, filter);
        return (MaskSurface.FromSurface(surface), offset);
    }

    // AABB of the four source-rect corners projected through the homography. A corner on the map's horizon
    // (w ≈ 0, mapping to infinity) makes the transform's bounds undefined; that is treated as a degenerate
    // quad (the commit fails typed) rather than producing an infinite/NaN extent.
    private static RectI PerspectiveBounds(in Homography model, SizeI src)
    {
        double w = src.Width,
            h = src.Height;
        var p0 = ProjectCorner(model, 0, 0);
        var p1 = ProjectCorner(model, w, 0);
        var p2 = ProjectCorner(model, w, h);
        var p3 = ProjectCorner(model, 0, h);
        double minX = Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X));
        double minY = Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y));
        double maxX = Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X));
        double maxY = Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y));
        int ox = (int)Math.Floor(minX),
            oy = (int)Math.Floor(minY);
        int width = Math.Max(1, (int)Math.Ceiling(maxX) - ox),
            height = Math.Max(1, (int)Math.Ceiling(maxY) - oy);
        return new RectI(ox, oy, width, height);
    }

    private static PointD ProjectCorner(in Homography h, double x, double y)
    {
        double w = h.H31 * x + h.H32 * y + h.H33;
        if (Math.Abs(w) < 1e-9)
            throw new InvalidTransformException(
                TransformErrorReason.DegenerateQuad,
                "Perspective transform maps a source corner to infinity (horizon crossing)."
            );
        double invW = 1.0 / w;
        return new PointD(
            (h.H11 * x + h.H12 * y + h.H13) * invW,
            (h.H21 * x + h.H22 * y + h.H23) * invW
        );
    }
}

// Arbitrary-angle canvas rotation: rotate every layer about the canvas center, expand the canvas to the
// rotated bounds. DocumentLimits is validated on the new canvas BEFORE any pixel work (doc 08 §Error
// handling). Guides are DROPPED with a warning — doc 08 defines guide remapping only for the exact
// orthogonal ops, and an arbitrary angle would leave axis-aligned guides no longer axis-aligned.
internal static class ArbitraryRotate
{
    internal static DocumentRevision Apply(
        CommandContext ctx,
        double degrees,
        ResampleFilter filter
    )
    {
        var rev = ctx.Revision;
        var oldCanvas = rev.CanvasSize;
        double radians = degrees * Math.PI / 180.0;
        var center = new PointD(oldCanvas.Width / 2.0, oldCanvas.Height / 2.0);
        var rotate = Matrix3x2D.Rotation(radians, center);

        var canvasBounds = SurfaceResample.RotatedBounds(rotate, oldCanvas);
        var newCanvas = new SizeI(canvasBounds.Width, canvasBounds.Height);
        DocumentLimits.Validate(newCanvas); // throws before any pixel is written

        // Shift so the rotated canvas starts at the origin; every surface maps through this same matrix.
        var docToNew = Matrix3x2D.Translation(-canvasBounds.X, -canvasBounds.Y) * rotate;
        var destBounds = new RectI(0, 0, newCanvas.Width, newCanvas.Height);

        var root = new Walker(ctx, docToNew, filter).Rewrite(rev.Root);
        var channels = TransformChannels(ctx, docToNew, destBounds, filter, rev.AlphaChannels);
        var selection = TransformSelection(ctx, docToNew, destBounds, rev.Selection);

        if (rev.Guides.Length > 0)
            ctx.AddWarning(
                new OperationWarning(
                    "GuidesDroppedOnRotate",
                    "Guides were removed because an arbitrary rotation does not keep them axis-aligned."
                )
            );

        ctx.MarkWholeCanvas();
        ctx.MarkDirty(destBounds);

        return ctx.With(
            root: root,
            guides: ImmutableArray<Guide>.Empty,
            channels: channels,
            selection: selection,
            canvasSize: newCanvas,
            develop: Develop.DevelopFollow.After(rev, docToNew, root)
        );
    }

    internal static ImmutableArray<AlphaChannel> TransformChannels(
        CommandContext ctx,
        Matrix3x2D docToNew,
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
                docToNew,
                destBounds,
                filter,
                out _
            );
            b.Add(new AlphaChannel(ch.Id, ch.Name, mask));
        }
        return b.ToImmutable();
    }

    internal static DocumentSelection TransformSelection(
        CommandContext ctx,
        Matrix3x2D docToNew,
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
                docToNew,
                destBounds,
                ResampleFilter.Bilinear,
                out bool empty
            );
            if (empty)
                ctx.AddWarning(
                    new OperationWarning(
                        "SelectionEmptyAfterRotate",
                        "Rotating left nothing selected; the selection was cleared."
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
                docToNew,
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
                    docToNew,
                    destBounds,
                    ResampleFilter.Bilinear,
                    out _
                ),
            };
        return new DocumentSelection(active, stored, quickMask);
    }

    // Internal (not private): reused as-is by CropCommand's straighten step (X6), which rotates every
    // layer + mask about the crop rect's own center via this SAME matrix-driven walk — only the pivot
    // differs (crop rect center vs. canvas center) and whether the canvas itself expands afterward.
    internal sealed class Walker(
        CommandContext ctx,
        Matrix3x2D docToNew,
        ResampleFilter filter,
        LayerId? skip = null
    )
    {
        internal GroupLayer Rewrite(GroupLayer root) => (GroupLayer)Node(root);

        private LayerNode Node(LayerNode node)
        {
            var common = RewriteMask(node.Common, out bool maskChanged);
            switch (node)
            {
                case RasterLayer kept when kept.Id == skip:
                    // Develop rebuilds this layer from its source; only its mask moves with the rest.
                    return new RasterLayer(
                        maskChanged ? Bump(common) : common,
                        kept.Surface,
                        kept.Offset
                    );
                case RasterLayer r:
                    var (surface, offset) = SurfaceResample.Rotate(
                        ctx,
                        r.Surface,
                        r.Offset,
                        docToNew,
                        filter
                    );
                    return new RasterLayer(Bump(common), surface, offset);
                case GroupLayer g:
                    var b = g.Children.ToBuilder();
                    for (int i = 0; i < b.Count; i++)
                        b[i] = Node(b[i]);
                    return new GroupLayer(maskChanged ? Bump(common) : common, b.ToImmutable());
                default:
                    return node.WithCommon(maskChanged ? Bump(common) : common);
            }
        }

        private LayerCommon RewriteMask(in LayerCommon c, out bool changed)
        {
            if (c.Mask is null)
            {
                changed = false;
                return c;
            }
            var (mask, offset) = SurfaceResample.RotateMask(
                ctx,
                c.Mask.Surface,
                c.Mask.Offset,
                docToNew,
                filter
            );
            changed = true;
            return c with { Mask = c.Mask.With(surface: mask, offset: offset) };
        }

        private LayerCommon Bump(in LayerCommon c) =>
            c with
            {
                ContentVersion = ctx.NextContentVersion(),
            };
    }
}
