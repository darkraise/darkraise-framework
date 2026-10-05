using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections.Commands;

public sealed class WandSelectCommand : DocumentCommand
{
    private readonly PointI _seed;
    private readonly byte _tolerance;
    private readonly bool _contiguous;
    private readonly bool _sampleAllLayers;
    private readonly bool _antiAlias;
    private readonly SelectionCombineMode _mode;
    private readonly LayerId? _layer;

    public WandSelectCommand(
        PointI seed,
        byte tolerance,
        bool contiguous,
        bool sampleAllLayers,
        bool antiAlias,
        SelectionCombineMode mode,
        LayerId? layer = null
    )
    {
        if (!sampleAllLayers && layer is null)
            throw new ArgumentException(
                "layer is required when sampleAllLayers is false.",
                nameof(layer)
            );
        _seed = seed;
        _tolerance = tolerance;
        _contiguous = contiguous;
        _sampleAllLayers = sampleAllLayers;
        _antiAlias = antiAlias;
        _mode = mode;
        _layer = layer;
    }

    public override string DisplayName => "Magic Wand";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var canvasRect = new RectI(
            0,
            0,
            ctx.Revision.CanvasSize.Width,
            ctx.Revision.CanvasSize.Height
        );
        if (!canvasRect.Contains(_seed))
            throw new InvalidSelectionOperationException(
                SelectionErrorReason.SeedOutsideCanvas,
                $"Wand seed ({_seed.X}, {_seed.Y}) lies outside the canvas."
            );

        bool is16 = ctx.Revision.Format.Depth == PixelDepth.Unorm16;
        using IWandSource source = _sampleAllLayers
            ? new CompositeWandSource(ctx.Revision, ctx.Store, ctx.Cancellation)
            : new LayerWandSource(ctx.RequireLayer(_layer!.Value));

        var seedColor = source.Sample(_seed.X, _seed.Y);
        int tolNative = is16 ? _tolerance * 257 : _tolerance;

        var region = RegionGrow.Grow(
            source,
            _seed,
            seedColor,
            tolNative,
            _contiguous,
            _antiAlias,
            ctx.Revision.CanvasSize,
            ctx
        );

        var current = ctx.Revision.Selection.Active.IsActive
            ? ctx.Revision.Selection.Active.Mask
            : MaskSurface.CreateUniform(ctx.Revision.CanvasSize, 0);
        var combined = MaskCombine.Combine(
            current,
            region,
            _mode,
            canvasRect,
            ctx.Store,
            out var combineDelta
        );
        ctx.RecordDelta(combineDelta);
        ctx.MarkDirty(canvasRect);
        return ctx.With(selection: SelectionResult.From(ctx, combined));
    }
}
