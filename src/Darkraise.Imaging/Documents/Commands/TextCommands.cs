using Darkraise.Imaging.Text;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Documents.Commands;

// Discrete (single history entry) edits to a text layer's parametric content (doc 07 §Editability
// contract). Each targets a TextLayer by id and rejects any other layer kind with the Stage-3 typed
// exception (mirroring SetAdjustmentParametersCommand's NotAnAdjustment guard). Dirty is reported over
// the whole canvas: a precise ink rect would need a DirectWrite relayout here. A preview may pass the
// region its editing session already computed from its own layout; the commit keeps the whole canvas.

public sealed class SetTextContentCommand(
    LayerId id,
    TextContent content,
    RectI? previewDirty = null
) : DocumentCommand
{
    public override string DisplayName => "Edit Text";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var target = TextTarget.Require(ctx, id);
        ctx.EnsureUnlocked(target, LayerMutationKind.Pixels);
        var next = target
            .WithContent(content)
            .WithCommon(target.Common with { ContentVersion = ctx.NextContentVersion() });
        if (ctx.IsPreview && previewDirty is { } region)
            ctx.MarkDirty(region);
        else
            ctx.MarkWholeCanvas();
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, id, next));
    }
}

public sealed class SetTextLayerStyleCommand(LayerId id, TextStyle style) : DocumentCommand
{
    public override string DisplayName => "Text Style";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var target = TextTarget.Require(ctx, id);
        ctx.EnsureUnlocked(target, LayerMutationKind.Pixels);
        var next = target
            .WithContent(target.Content with { Style = style })
            .WithCommon(target.Common with { ContentVersion = ctx.NextContentVersion() });
        ctx.MarkWholeCanvas();
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, id, next));
    }
}

public sealed class SetContentTransformCommand(LayerId id, Matrix3x2D transform) : DocumentCommand
{
    public override string DisplayName => "Transform Text";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var target = TextTarget.Require(ctx, id);
        ctx.EnsureUnlocked(target, LayerMutationKind.Position);
        var next = target
            .WithContent(target.Content with { Transform = transform })
            .WithCommon(target.Common with { ContentVersion = ctx.NextContentVersion() });
        ctx.MarkWholeCanvas();
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, id, next));
    }
}

internal static class TextTarget
{
    public static TextLayer Require(CommandContext ctx, LayerId id) =>
        ctx.RequireLayer(id) is TextLayer t
            ? t
            : throw new InvalidLayerOperationException(
                LayerOperationError.NotAText,
                $"Layer {id.Value} is not a text layer"
            );
}
