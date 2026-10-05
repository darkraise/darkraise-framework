using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections.Commands;

// Build the selection slot from a freshly combined mask: an all-zero result auto-deselects with a
// warning (doc 04 §warnings-not-errors); otherwise a fresh monotonic version.
internal static class SelectionResult
{
    public static DocumentSelection From(CommandContext ctx, MaskSurface combined)
    {
        var prior = ctx.Revision.Selection;
        var bounds = MaskCombine.TightBounds(combined);
        if (bounds.IsEmpty)
        {
            ctx.AddWarning(
                new OperationWarning(
                    "NoPixelsSelected",
                    "No pixels are selected; the selection was cleared."
                )
            );
            return new DocumentSelection(SelectionState.None, prior.Stored, prior.QuickMask);
        }
        return new DocumentSelection(
            SelectionState.FromMask(combined, SelectionVersion.Next(ctx.Revision)),
            prior.Stored,
            prior.QuickMask
        );
    }
}

public sealed class SetSelectionShapeCommand : DocumentCommand
{
    private readonly SelectionShape _shape;
    private readonly SelectionCombineMode _mode;
    private readonly bool _antiAlias;
    private readonly double _feather;

    public SetSelectionShapeCommand(
        SelectionShape shape,
        SelectionCombineMode mode,
        bool antiAlias = true,
        double featherRadius = 0
    )
    {
        _shape = shape;
        _mode = mode;
        _antiAlias = antiAlias;
        _feather = featherRadius;
    }

    public override string DisplayName => "Set Selection";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        if (IsDegenerate(_shape))
        {
            ctx.AddWarning(
                new OperationWarning("EmptySelectionRegion", "The selection region is empty.")
            );
            return ctx.Revision; // no-op guard: leave the revision unchanged
        }

        var canvasRect = new RectI(
            0,
            0,
            ctx.Revision.CanvasSize.Width,
            ctx.Revision.CanvasSize.Height
        );
        var region = ShapeRasterizer.Rasterize(
            _shape,
            ctx.Revision.CanvasSize,
            _antiAlias,
            ctx.Store,
            ctx.RecordDelta
        );
        if (_feather > 0)
        {
            // Feather the NEW region BEFORE combining it (Photoshop order, doc 04).
            var featherBounds = MaskCombine.TightBounds(region);
            if (!featherBounds.IsEmpty)
                region = SelectionKernels.GaussianBlurMask(
                    region,
                    _feather / 2.0,
                    featherBounds,
                    ctx.Store,
                    ctx.RecordDelta
                );
        }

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

    private static bool IsDegenerate(SelectionShape s) =>
        s switch
        {
            RectangleShape r => r.Rect.Width <= 0 || r.Rect.Height <= 0,
            EllipseShape e => e.Bounds.Width <= 0 || e.Bounds.Height <= 0,
            PolygonShape p => p.Points.Length < 3,
            _ => true,
        };
}
