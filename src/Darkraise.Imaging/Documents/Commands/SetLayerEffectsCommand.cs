namespace Darkraise.Imaging.Documents.Commands;

// Sets a layer's effect stack (doc 07 §Layer-effect rendering, FR-DOC-14). Ranges are validated up front
// (Opacity 0..1, Distance/Size/Width ≥ 0; a gradient stroke is rejected) exactly like an adjustment edit,
// then the node is replaced and the whole canvas is marked dirty. A bounded dirty region would union the
// content bounds with the bounds inflated by MeasureOutset of the old and new stacks, but the Stage-3
// command set has no per-layer content-bounds API and every existing command marks the whole canvas, so
// this follows that conservative precedent (effect-driven invalidation stays correct, just not minimal).
public sealed class SetLayerEffectsCommand(LayerId id, LayerEffectStack effects) : DocumentCommand
{
    public override string DisplayName => "Edit Layer Effects";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        ArgumentNullException.ThrowIfNull(effects);
        var node = ctx.RequireLayer(id);
        effects.Validate();
        var next = node.WithCommon(
            node.Common with
            {
                Effects = effects,
                ContentVersion = ctx.NextContentVersion(),
            }
        );
        ctx.MarkWholeCanvas();
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, id, next));
    }
}
