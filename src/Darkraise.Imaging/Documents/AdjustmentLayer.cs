using Darkraise.Imaging.Adjustments;

namespace Darkraise.Imaging.Documents;

public sealed class AdjustmentLayer : LayerNode
{
    public AdjustmentLayer(in LayerCommon c, AdjustmentKind kind, AdjustmentParameters parameters)
        : base(c) => (Kind, Parameters) = (kind, parameters);

    public AdjustmentKind Kind { get; }
    public AdjustmentParameters Parameters { get; }

    internal override LayerNode WithCommon(in LayerCommon c) =>
        new AdjustmentLayer(c, Kind, Parameters);

    internal AdjustmentLayer WithParameters(AdjustmentParameters p) => new(Common, Kind, p);
}
