namespace Darkraise.Imaging.Documents.Commands;

public sealed class AddGuideCommand(Guide guide) : DocumentCommand
{
    public override string DisplayName => "Add Guide";

    protected internal override DocumentRevision Apply(CommandContext ctx) =>
        ctx.With(guides: ctx.Revision.Guides.Add(guide));
}

public sealed class MoveGuideCommand(GuideId id, double position) : DocumentCommand
{
    public override string DisplayName => "Move Guide";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var b = ctx.Revision.Guides.ToBuilder();
        int i = -1;
        for (int j = 0; j < b.Count; j++)
            if (b[j].Id == id)
            {
                i = j;
                break;
            }
        if (i < 0)
            throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                $"No guide {id.Value}"
            );
        b[i] = b[i] with { Position = position };
        return ctx.With(guides: b.ToImmutable());
    }
}

public sealed class DeleteGuideCommand(GuideId id) : DocumentCommand
{
    public override string DisplayName => "Delete Guide";

    protected internal override DocumentRevision Apply(CommandContext ctx) =>
        ctx.With(guides: ctx.Revision.Guides.RemoveAll(g => g.Id == id));
}
