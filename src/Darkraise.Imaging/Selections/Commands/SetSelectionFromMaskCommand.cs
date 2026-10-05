using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections.Commands;

// Ingress for author-supplied masks (doc 09 subject-select / doc 02 channel-load): combine an existing
// coverage mask into the document selection. An oversized mask is clipped to the canvas first.
public sealed class SetSelectionFromMaskCommand : DocumentCommand
{
    private readonly MaskSurface _mask;
    private readonly SelectionCombineMode _mode;

    public SetSelectionFromMaskCommand(MaskSurface mask, SelectionCombineMode mode)
    {
        _mask = mask;
        _mode = mode;
    }

    public override string DisplayName => "Set Selection";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var canvasRect = new RectI(
            0,
            0,
            ctx.Revision.CanvasSize.Width,
            ctx.Revision.CanvasSize.Height
        );
        MaskSurface clipped;
        if (_mask.Size == ctx.Revision.CanvasSize)
        {
            clipped = _mask;
        }
        else
        {
            clipped = MaskCombine.Combine(
                MaskSurface.CreateUniform(ctx.Revision.CanvasSize, 0),
                _mask,
                SelectionCombineMode.Add,
                canvasRect,
                ctx.Store,
                out var clipDelta
            );
            ctx.RecordDelta(clipDelta);
        }

        var current = ctx.Revision.Selection.Active.IsActive
            ? ctx.Revision.Selection.Active.Mask
            : MaskSurface.CreateUniform(ctx.Revision.CanvasSize, 0);
        var combined = MaskCombine.Combine(
            current,
            clipped,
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
