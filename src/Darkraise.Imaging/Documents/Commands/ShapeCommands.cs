using Darkraise.Imaging.Vector;

namespace Darkraise.Imaging.Documents.Commands;

// Discrete (single history entry) replacement of a shape layer's parametric content (doc 07 §Editability
// contract). Mirrors SetTextContentCommand: it targets a ShapeLayer by id and rejects any other layer kind
// with the Stage-3 typed exception. Dirty is reported over the whole canvas — the compositor still skips
// shape layers until the parametric hook lands, so a tighter old∪new ink rect buys nothing yet (the same
// rationale as SetTextContentCommand).
public sealed class SetShapeContentCommand(LayerId id, ShapeContent content) : DocumentCommand
{
    public override string DisplayName => "Edit Shape";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        ArgumentNullException.ThrowIfNull(content);
        var target = ShapeTarget.Require(ctx, id);
        ctx.EnsureUnlocked(target, LayerMutationKind.Pixels);
        var next = target
            .WithContent(content)
            .WithCommon(target.Common with { ContentVersion = ctx.NextContentVersion() });
        ctx.MarkWholeCanvas();
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, id, next));
    }
}

internal static class ShapeTarget
{
    public static ShapeLayer Require(CommandContext ctx, LayerId id) =>
        ctx.RequireLayer(id) is ShapeLayer s
            ? s
            : throw new InvalidLayerOperationException(
                LayerOperationError.NotAShape,
                $"Layer {id.Value} is not a shape layer"
            );
}
