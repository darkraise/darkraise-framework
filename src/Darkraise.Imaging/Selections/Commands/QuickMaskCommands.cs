using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections.Commands;

internal static class QuickMaskMessages
{
    public const string AlreadyOn = "Quick Mask is already on.";
    public const string NotOn = "Quick Mask is not on.";
    public const string TurnedOffMidStroke =
        "Quick Mask was turned off while the stroke was in progress.";
}

// FR-SEL-08 (doc 04 §Quick Mask). Entering starts from the live selection, or from everything selected when
// there is none, and leaves the live selection alone until exit (v0.34 D92).
public sealed class EnterQuickMaskCommand(ColorRgba overlayColor, float overlayOpacity)
    : DocumentCommand
{
    public override string DisplayName => "Quick Mask";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var prior = ctx.Revision.Selection;
        if (prior.QuickMask is not null)
            throw new InvalidSelectionOperationException(
                SelectionErrorReason.AlreadyInQuickMask,
                QuickMaskMessages.AlreadyOn
            );
        // Store-backed like every surface a command writes, so nothing downstream meets a store-less
        // tile. Readers tolerate one anyway: an Enter from Select All shares that command's mask.
        var mask = prior.Active.IsActive
            ? prior.Active.Mask
            : MaskSurface.FromSurface(
                TileSurface.CreateUniform(
                    ctx.Revision.CanvasSize,
                    TileFormat.Alpha8,
                    255ul,
                    ctx.Store
                )
            );
        var state = new QuickMaskState(mask, overlayColor, Math.Clamp(overlayOpacity, 0f, 1f));
        // The overlay covers the whole canvas, and a command repaints only what it marks.
        ctx.MarkWholeCanvas();
        return ctx.With(selection: prior with { QuickMask = state });
    }
}

// v0.34 D100: the extremes both mean "no selection" — all white because nothing was masked, all black
// because nothing is left selected, which is the one that warns.
public sealed class ExitQuickMaskCommand : DocumentCommand
{
    public override string DisplayName => "Exit Quick Mask";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var prior = ctx.Revision.Selection;
        var quickMask =
            prior.QuickMask
            ?? throw new InvalidSelectionOperationException(
                SelectionErrorReason.NotInQuickMask,
                QuickMaskMessages.NotOn
            );
        var (anySelected, allSelected) = Scan(quickMask.Mask);
        var active = SelectionState.None;
        if (!anySelected)
            ctx.AddWarning(
                new OperationWarning(
                    "NoPixelsSelected",
                    "No pixels are selected; the selection was cleared."
                )
            );
        else if (!allSelected)
            active = SelectionState.FromMask(quickMask.Mask, SelectionVersion.Next(ctx.Revision));
        ctx.MarkWholeCanvas();
        return ctx.With(selection: new DocumentSelection(active, prior.Stored, null));
    }

    // Only pixels inside the canvas count: an edge tile's bytes past the canvas edge are not mask.
    private static (bool AnySelected, bool AllSelected) Scan(MaskSurface mask)
    {
        const int T = TileFormat.TileSize;
        var size = mask.Size;
        bool any = false,
            all = true;
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var index = new TileIndex(tx, ty);
            if (mask.Surface.TryGetUniform(index, out var value))
            {
                any |= (byte)value != 0;
                all &= (byte)value == 255;
            }
            else
            {
                int width = Math.Min(T, size.Width - (tx * T));
                int height = Math.Min(T, size.Height - (ty * T));
                using var lease = mask.Surface.ReadTile(index);
                var pixels = lease.Pixels;
                for (int y = 0; y < height; y++)
                {
                    var row = pixels.Slice(y * T, width);
                    any |= row.ContainsAnyExcept((byte)0);
                    all &= !row.ContainsAnyExcept((byte)255);
                }
            }
            if (any && !all)
                return (true, false);
        }
        return (any, all);
    }
}
