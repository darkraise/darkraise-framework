using Darkraise.Imaging.Adjustments;

namespace Darkraise.Imaging.Documents.Commands;

public sealed class SetAdjustmentParametersCommand(LayerId id, AdjustmentParameters parameters)
    : DocumentCommand
{
    public override string DisplayName => "Edit Adjustment";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        if (ctx.RequireLayer(id) is not AdjustmentLayer a)
            throw new InvalidLayerOperationException(
                LayerOperationError.NotAnAdjustment,
                $"Layer {id.Value} is not an adjustment layer"
            );
        if (parameters.Kind != a.Kind)
            throw new AdjustmentParameterException(
                $"Cannot apply {parameters.Kind} parameters to a {a.Kind} adjustment layer"
            );
        parameters.Validate();
        var next = a.WithParameters(parameters)
            .WithCommon(a.Common with { ContentVersion = ctx.NextContentVersion() });
        ctx.MarkWholeCanvas(); // an adjustment edit recomposites the whole canvas (doc 02 rule 3)
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, id, next));
    }
}
