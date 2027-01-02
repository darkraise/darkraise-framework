using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Documents.Commands;

public sealed class AddSliceCommand(Slice slice) : DocumentCommand
{
    public override string DisplayName => "New Slice";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var slices = ctx.Revision.Slices;
        SliceRules.RequireBounds(slice.Bounds);
        foreach (var existing in slices)
            if (existing.Id == slice.Id)
                throw SliceRules.DuplicateId();
        return ctx.With(slices: slices.Add(slice));
    }
}

public sealed class UpdateSliceCommand(SliceId id, string? name, RectI? bounds) : DocumentCommand
{
    public override string DisplayName => "Edit Slice";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var slices = ctx.Revision.Slices;
        int i = -1;
        for (int j = 0; j < slices.Length; j++)
            if (slices[j].Id == id)
            {
                i = j;
                break;
            }
        if (i < 0)
            throw new InvalidLayerOperationException(LayerOperationError.UnknownLayer, $"No slice {id.Value}");
        if (bounds is { } b)
            SliceRules.RequireBounds(b);
        var current = slices[i];
        var updated = current with { Name = name ?? current.Name, Bounds = bounds ?? current.Bounds };
        if (updated == current)
            return ctx.Revision;
        return ctx.With(slices: slices.SetItem(i, updated));
    }
}

public sealed class RemoveSlicesCommand(IReadOnlyCollection<SliceId> ids) : DocumentCommand
{
    public override string DisplayName => "Delete Slice";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var slices = ctx.Revision.Slices;
        var drop = ids.ToHashSet();
        var kept = slices.RemoveAll(s => drop.Contains(s.Id));
        if (kept.Length == slices.Length)
            return ctx.Revision;
        return ctx.With(slices: kept);
    }
}

public sealed class SetSlicesCommand(ImmutableArray<Slice> slices) : DocumentCommand
{
    public override string DisplayName => "Set Slices";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var next = slices.IsDefault ? [] : slices;
        var seen = new HashSet<SliceId>();
        foreach (var slice in next)
        {
            SliceRules.RequireBounds(slice.Bounds);
            if (!seen.Add(slice.Id))
                throw SliceRules.DuplicateId();
        }
        if (next.SequenceEqual(ctx.Revision.Slices))
            return ctx.Revision;
        return ctx.With(slices: next);
    }
}

internal static class SliceRules
{
    public static void RequireBounds(RectI bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
            throw new InvalidSliceException("Slice bounds must have a positive width and height.");
        if ((long)bounds.X + bounds.Width > int.MaxValue || (long)bounds.Y + bounds.Height > int.MaxValue)
            throw new InvalidSliceException("Slice bounds reach past the largest coordinate.");
    }

    public static InvalidSliceException DuplicateId() => new("Slice ids must be unique.");
}
