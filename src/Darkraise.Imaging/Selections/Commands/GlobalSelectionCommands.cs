using Darkraise.Imaging.Documents;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections.Commands;

public enum SelectionErrorReason
{
    NoActiveSelection,
    NothingToReselect,
    SeedOutsideCanvas,
    ParameterOutOfRange,
    UnknownChannel,
    NotInQuickMask,
    AlreadyInQuickMask,
}

public sealed class InvalidSelectionOperationException(SelectionErrorReason reason, string message)
    : ImagingException(message)
{
    public SelectionErrorReason Reason { get; } = reason;
}

// Monotonic within a selection lineage: every command that replaces Active bumps it, so a future
// outline cache keyed (in part) on Version never serves a stale ants path for a new mask.
internal static class SelectionVersion
{
    public static ulong Next(DocumentRevision rev) =>
        (rev.Selection.Active.IsActive ? rev.Selection.Active.Version : 0ul) + 1;
}

public sealed class SelectAllCommand : DocumentCommand
{
    public override string DisplayName => "Select All";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var all = MaskSurface.CreateUniform(ctx.Revision.CanvasSize, 255);
        var sel = new DocumentSelection(
            SelectionState.FromMask(all, SelectionVersion.Next(ctx.Revision)),
            ctx.Revision.Selection.Stored,
            ctx.Revision.Selection.QuickMask
        );
        ctx.MarkDirty(CanvasRect(ctx.Revision));
        return ctx.With(selection: sel);
    }

    internal static RectI CanvasRect(DocumentRevision rev) =>
        new(0, 0, rev.CanvasSize.Width, rev.CanvasSize.Height);
}

// Active mask moves to Stored (so Reselect can restore it); Active becomes None. Nothing active is a
// true no-op: returning ctx.Revision unchanged lets ExecuteAsync's ReferenceEquals guard skip
// publishing a redundant revision instead of manufacturing an equivalent-but-distinct one.
public sealed class DeselectCommand : DocumentCommand
{
    public override string DisplayName => "Deselect";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var prior = ctx.Revision.Selection;
        if (!prior.Active.IsActive)
            return ctx.Revision;
        ctx.MarkDirty(prior.Active.Bounds); // clear ants over the old bounds
        var sel = new DocumentSelection(SelectionState.None, prior.Active.Mask, prior.QuickMask);
        return ctx.With(selection: sel);
    }
}

public sealed class ReselectCommand : DocumentCommand
{
    public override string DisplayName => "Reselect";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var prior = ctx.Revision.Selection;
        if (prior.Stored is null)
            throw new InvalidSelectionOperationException(
                SelectionErrorReason.NothingToReselect,
                "No stored selection to reselect."
            );
        var sel = new DocumentSelection(
            SelectionState.FromMask(prior.Stored, SelectionVersion.Next(ctx.Revision)),
            prior.Stored,
            prior.QuickMask
        );
        ctx.MarkDirty(sel.Active.Bounds); // restore ants over the reselected bounds
        return ctx.With(selection: sel);
    }
}

public sealed class InvertSelectionCommand : DocumentCommand
{
    public override string DisplayName => "Inverse";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var active = ctx.Revision.Selection.Active;
        if (!active.IsActive)
            return new SelectAllCommand().Apply(ctx); // Photoshop: invert of None selects All

        var prior = ctx.Revision.Selection;
        var inverted = InvertMask(active.Mask, ctx);
        var bounds = MaskCombine.TightBounds(inverted);
        DocumentSelection sel;
        if (bounds.IsEmpty)
        {
            // All-zero result: warnings-not-errors (doc 04) — auto-deselect rather than fail the command.
            ctx.AddWarning(
                new OperationWarning(
                    "SelectionEmptyAfterInvert",
                    "Inverting the selection left nothing selected; selection cleared."
                )
            );
            sel = new DocumentSelection(SelectionState.None, prior.Stored, prior.QuickMask);
        }
        else
        {
            sel = new DocumentSelection(
                SelectionState.FromMask(inverted, SelectionVersion.Next(ctx.Revision)),
                prior.Stored,
                prior.QuickMask
            );
        }
        ctx.MarkDirty(SelectAllCommand.CanvasRect(ctx.Revision));
        return ctx.With(selection: sel);
    }

    // 255 - v over the canvas domain; uniform tiles stay uniform (doc 04 §Boolean combination). Writes
    // into a fresh uniform-0 destination surface via ctx.OpenWriter (rather than a writer opened on the
    // source m.Surface itself), since Invert always replaces every tile rather than editing in place.
    // Serial per-tile loop by design (mirrors MaskCombine.Combine): a nested TileJobs fan-out from
    // inside a command's Apply would run on a pool worker and could starve the pool.
    private static MaskSurface InvertMask(MaskSurface m, CommandContext ctx)
    {
        var dest = TileSurface.CreateUniform(m.Size, TileFormat.Alpha8, 0);
        using var writer = ctx.OpenWriter(dest);
        var (tilesX, tilesY) = TileMath.TileCount(m.Size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var tile = new TileIndex(tx, ty);
            if (m.Surface.TryGetUniform(tile, out ulong v))
            {
                writer.SetUniform(tile, 255 - v);
                continue;
            }
            using var lease = m.Surface.ReadTile(tile);
            var src = lease.Pixels;
            var dst = writer.GetTileSpan(tile);
            for (int p = 0; p < dst.Length; p++)
                dst[p] = (byte)(255 - src[p]);
        }
        var result = writer.Complete(out var delta);
        ctx.RecordDelta(delta);
        return MaskSurface.FromSurface(result);
    }
}
