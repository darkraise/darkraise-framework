using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Selections.Commands;

// Nudge/keyboard-arrow selection translate (doc 08 §Transform selection, FR-XFRM-10). Reuses X7's
// MaskTranslate exactly (Selections/MaskTranslate.cs, marked "SEAM (S7)" there) rather than
// reimplementing the shift math.
//
// The fence's "whole-tile-multiple deltas are a pure tile-index remap, nothing cloned" claim does not
// hold in this codebase: TileSurface's page table (Tiles/TileSurface.cs) has no supported way to build a
// surface that references an existing surface's tile buffers at shifted tile indices — the closest
// precedent, CanvasReanchor.TranslateSurface (used by Canvas Size / Reveal All), still clones every
// non-uniform tile through a SurfaceWriter even for a tile-aligned shift; only a uniform source tile
// gets a clone-free SetUniform fast path. Inventing a page-remap API is out of this task's scope, so
// MaskTranslate (a writer-copy) is used for every delta, tile-aligned or not, and no zero-clone
// assertion is made — see the task report's page-remap perf follow-up note.
public sealed class TranslateSelectionCommand(PointI delta) : DocumentCommand
{
    public override string DisplayName => "Translate Selection";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var active = ctx.Revision.Selection.Active;
        if (!active.IsActive)
            throw new InvalidSelectionOperationException(
                SelectionErrorReason.NoActiveSelection,
                "Translate selection requires an active selection."
            );
        if (delta == default)
            return ctx.Revision; // true no-op: ExecuteAsync's ReferenceEquals guard skips publishing

        var moved = MaskTranslate.Translate(active.Mask, delta, ctx.Store, ctx.RecordDelta);
        var shifted = new RectI(
            active.Bounds.X + delta.X,
            active.Bounds.Y + delta.Y,
            active.Bounds.Width,
            active.Bounds.Height
        );
        ctx.MarkDirty(RectI.Union(active.Bounds, shifted));
        return ctx.With(selection: SelectionResult.From(ctx, moved));
    }
}
