using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections.Commands;

// Feather/expand/contract/border/smooth over the active selection (doc 04 §Modify operations,
// FR-SEL-05). No active selection is a typed failure (NoActiveSelection); out-of-range parameters are
// ParameterOutOfRange. The modified mask routes through SelectionResult.From, so a contract that empties
// the selection auto-deselects with a warning rather than erroring.
public sealed class ModifySelectionCommand(SelectionModification modification) : DocumentCommand
{
    private readonly SelectionModification _modification = modification;

    public override string DisplayName => "Modify Selection";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var active = ctx.Revision.Selection.Active;
        if (!active.IsActive)
            throw new InvalidSelectionOperationException(
                SelectionErrorReason.NoActiveSelection,
                "No active selection to modify."
            );

        Validate(_modification);

        var mask = active.Mask;
        var bounds = active.Bounds;
        var modified = _modification switch
        {
            FeatherModification f => ModifyOps.Feather(
                mask,
                bounds,
                f.Radius,
                ctx.Store,
                ctx.RecordDelta
            ),
            ExpandModification e => ModifyOps.ExpandContract(
                mask,
                bounds,
                e.Pixels,
                ctx.Store,
                ctx.RecordDelta
            ),
            ContractModification c => ModifyOps.ExpandContract(
                mask,
                bounds,
                -c.Pixels,
                ctx.Store,
                ctx.RecordDelta
            ),
            BorderModification b => ModifyOps.Border(
                mask,
                bounds,
                b.Width,
                ctx.Store,
                ctx.RecordDelta
            ),
            SmoothModification s => ModifyOps.Smooth(
                mask,
                bounds,
                s.Radius,
                ctx.Store,
                ctx.RecordDelta
            ),
            _ => throw new InvalidSelectionOperationException(
                SelectionErrorReason.ParameterOutOfRange,
                $"Unknown modification {_modification.GetType().Name}."
            ),
        };

        var result = SelectionResult.From(ctx, modified);
        var newBounds = result.Active.IsActive ? result.Active.Bounds : default;
        // Old-bounds inflated by the op radius covers the region the modify could touch; union the new
        // active bounds so a growth beyond the inflated old region still repaints its ants.
        var dirty = RectI.Union(
            Inflate(bounds, DirtyRadius(_modification), ctx.Revision),
            newBounds
        );
        ctx.MarkDirty(dirty);
        return ctx.With(selection: result);
    }

    private static void Validate(SelectionModification m)
    {
        switch (m)
        {
            case FeatherModification f when f.Radius is < 0.1 or > 1000:
                throw OutOfRange("Feather radius", f.Radius, "0.1..1000");
            case ExpandModification e when e.Pixels is < 1 or > 500:
                throw OutOfRange("Expand pixels", e.Pixels, "1..500");
            case ContractModification c when c.Pixels is < 1 or > 500:
                throw OutOfRange("Contract pixels", c.Pixels, "1..500");
            case BorderModification b when b.Width is < 1 or > 200:
                throw OutOfRange("Border width", b.Width, "1..200");
            case SmoothModification s when s.Radius is < 1 or > 100:
                throw OutOfRange("Smooth radius", s.Radius, "1..100");
        }
    }

    private static InvalidSelectionOperationException OutOfRange(
        string name,
        double value,
        string range
    ) =>
        new(SelectionErrorReason.ParameterOutOfRange, $"{name} {value} is out of range ({range}).");

    private static int DirtyRadius(SelectionModification m) =>
        m switch
        {
            FeatherModification f => (int)Math.Ceiling((3 * f.Radius) / 2.0) + 1,
            ExpandModification e => e.Pixels + 1,
            ContractModification c => c.Pixels + 1,
            BorderModification b => (b.Width / 2) + 2,
            SmoothModification s => s.Radius,
            _ => 1,
        };

    private static RectI Inflate(RectI r, int d, DocumentRevision rev)
    {
        var inflated = new RectI(r.X - d, r.Y - d, r.Width + (2 * d), r.Height + (2 * d));
        return RectI.Intersect(
            inflated,
            new RectI(0, 0, rev.CanvasSize.Width, rev.CanvasSize.Height)
        );
    }
}
