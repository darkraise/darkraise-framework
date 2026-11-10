using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;

namespace Darkraise.Imaging.Ops.Paint.Commands;

/// <summary>
/// Fill the selection with a colour (FR-SEL-01, <c>Edit ▸ Fill</c>). With no active selection the whole
/// layer fills, because <c>SelectionCoverage</c> reads full coverage everywhere rather than needing a
/// second notion of "selected".
///
/// <para>Named separately from the bucket and the gradient although all three are one call into
/// <see cref="RasterFill"/>: the history panel shows <see cref="DisplayName"/>, and a person who used
/// the bucket should read "Paint Bucket" rather than a generic "Fill Region".</para>
/// </summary>
public sealed class FillSelectionCommand(
    LayerId targetLayer,
    ColorRgba color,
    float opacity,
    PaintTargetKind target = PaintTargetKind.LayerPixels
) : DocumentCommand
{
    public override string DisplayName => "Fill";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        if (target == PaintTargetKind.LayerMask)
        {
            var (node, mask) = MaskFill.RequireMask(ctx, targetLayer);
            return MaskFill.Apply(ctx, mask, null, opacity, new SolidFillSource(color)) is { } maskFilled
                ? MaskFill.Commit(ctx, node, mask, maskFilled)
                : ctx.Revision;
        }

        // Mirrors ClearSelectionCommand's guard so the two halves of the Edit menu refuse identically:
        // a layer that is missing, or that holds no pixels of its own, has nothing to fill.
        if (ctx.Revision.FindLayer(targetLayer) is not RasterLayer layer)
            throw new InvalidLayerOperationException(
                LayerOperationError.RasterizeUnsupported,
                "Filling requires a raster target layer."
            );
        ctx.EnsureUnlocked(layer, LayerMutationKind.Pixels);

        if (RasterFill.Apply(ctx, layer, null, opacity, new SolidFillSource(color), dither: false) is not { } filled)
            return ctx.Revision; // nothing of this layer is selected

        var root = TreeOps.Replace(ctx.Revision.Root, layer.Id, layer.WithSurface(filled.Surface, layer.Offset));
        LayerFootprint.MarkVisible(ctx, LayerFootprint.Inflate(filled.Region, layer));
        return ctx.With(root: root);
    }
}

/// <summary>
/// The paint bucket (FR-TOOL-06): grow a region of similar colour from a seed, then fill it.
///
/// <para>The region is the MAGIC WAND's, through <c>RegionGrow</c> — same tolerance predicate, same
/// scanline flood fill, same anti-aliasing pass, and "Sample All Layers" is the wand's own
/// <c>CompositeWandSource</c>. The wand turns that region into a selection; this fills it.</para>
///
/// <para>The grown region is combined with any active selection by <c>Math.Min</c> inside
/// <see cref="RasterFill"/>, which is what makes a bucket click inside a selection produce the same
/// picture as a wand-intersect followed by <see cref="FillSelectionCommand"/>.</para>
/// </summary>
public sealed class BucketFillCommand(
    LayerId targetLayer,
    PointI seed,
    byte tolerance,
    bool contiguous,
    bool sampleAllLayers,
    bool antiAlias,
    ColorRgba color,
    float opacity,
    PaintTargetKind target = PaintTargetKind.LayerPixels
) : DocumentCommand
{
    public override string DisplayName => "Paint Bucket";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var canvas = ctx.Revision.CanvasSize;
        if (!new RectI(0, 0, canvas.Width, canvas.Height).Contains(seed))
            throw new InvalidSelectionOperationException(
                SelectionErrorReason.SeedOutsideCanvas,
                $"Bucket seed ({seed.X}, {seed.Y}) lies outside the canvas."
            );

        // The conversion RegionGrow deliberately leaves to its caller: a 0..255 tolerance compared
        // against a 16-bit document would grow a region 257 times too tight, which reads as a tool
        // that simply does not work on 16-bit pictures rather than as a tolerance being ignored.
        bool is16 = ctx.Revision.Format.Depth == PixelDepth.Unorm16;
        int toleranceNative = is16 ? tolerance * 257 : tolerance;

        if (target == PaintTargetKind.LayerMask)
        {
            var (maskNode, mask) = MaskFill.RequireMask(ctx, targetLayer);
            using var maskSource = new MaskWandSource(mask, is16);
            var grown = RegionGrow.Grow(
                maskSource,
                seed,
                maskSource.Sample(seed.X, seed.Y),
                toleranceNative,
                contiguous,
                antiAlias,
                canvas,
                ctx
            );
            return MaskFill.Apply(ctx, mask, grown, opacity, new SolidFillSource(color)) is { } maskFilled
                ? MaskFill.Commit(ctx, maskNode, mask, maskFilled)
                : ctx.Revision;
        }

        if (ctx.Revision.FindLayer(targetLayer) is not RasterLayer layer)
            throw new InvalidLayerOperationException(
                LayerOperationError.RasterizeUnsupported,
                "Filling requires a raster target layer."
            );
        ctx.EnsureUnlocked(layer, LayerMutationKind.Pixels);

        using IWandSource source = sampleAllLayers
            ? new CompositeWandSource(ctx.Revision, ctx.Store, ctx.Text, ctx.Cancellation)
            : new LayerWandSource(ctx.RequireLayer(targetLayer));

        var region = RegionGrow.Grow(
            source,
            seed,
            source.Sample(seed.X, seed.Y),
            toleranceNative,
            contiguous,
            antiAlias,
            canvas,
            ctx
        );

        if (RasterFill.Apply(ctx, layer, region, opacity, new SolidFillSource(color), dither: false) is not { } filled)
            return ctx.Revision;

        var root = TreeOps.Replace(ctx.Revision.Root, layer.Id, layer.WithSurface(filled.Surface, layer.Offset));
        LayerFootprint.MarkVisible(ctx, LayerFootprint.Inflate(filled.Region, layer));
        return ctx.With(root: root);
    }
}

/// <summary>
/// The gradient tool's commit (FR-TOOL-06): one multi-stop ramp laid into raster pixels.
///
/// <para>The colour maths is <see cref="GradientSampler"/>'s, which has been complete since S7-12c and
/// is already live in production rendering gradient-filled shape layers. It implements
/// <c>IFillSource</c> directly rather than through an adapter, because its <c>Sample16</c> is already
/// exactly that interface.</para>
///
/// <para><b>This takes <c>Darkraise.Imaging.Ops.Paint.GradientSpec</c>, not the same-named type in
/// <c>Darkraise.Imaging.Documents</c>.</b> That one belongs to fill LAYERS, carries no alpha track and no
/// dither flag, and — because both are called <c>GradientSpec</c> — a <c>using</c> that resolved to it
/// would compile and silently drop both.</para>
/// </summary>
public sealed class GradientFillCommand(
    LayerId targetLayer,
    GradientSpec spec,
    GradientPlacement placement,
    float opacity,
    PaintTargetKind target = PaintTargetKind.LayerPixels
) : DocumentCommand
{
    public override string DisplayName => "Gradient";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var canvas = ctx.Revision.CanvasSize;
        var sampler = new GradientSampler(spec, placement, new RectD(0, 0, canvas.Width, canvas.Height));

        if (target == PaintTargetKind.LayerMask)
        {
            var (maskNode, mask) = MaskFill.RequireMask(ctx, targetLayer);
            return MaskFill.Apply(ctx, mask, null, opacity, sampler) is { } maskFilled
                ? MaskFill.Commit(ctx, maskNode, mask, maskFilled)
                : ctx.Revision;
        }

        if (ctx.Revision.FindLayer(targetLayer) is not RasterLayer layer)
            throw new InvalidLayerOperationException(
                LayerOperationError.RasterizeUnsupported,
                "Filling requires a raster target layer."
            );
        ctx.EnsureUnlocked(layer, LayerMutationKind.Pixels);

        // The dither flag travels with the PLACEMENT (its own remarks: so every re-render of a stored
        // gradient reproduces the same banding decision), and RasterFill is where it is spent — once,
        // at the 8-bit write, after the composite rather than before it.
        if (RasterFill.Apply(ctx, layer, null, opacity, sampler, placement.Dither) is not { } filled)
            return ctx.Revision;

        var root = TreeOps.Replace(ctx.Revision.Root, layer.Id, layer.WithSurface(filled.Surface, layer.Offset));
        LayerFootprint.MarkVisible(ctx, LayerFootprint.Inflate(filled.Region, layer));
        return ctx.With(root: root);
    }
}
