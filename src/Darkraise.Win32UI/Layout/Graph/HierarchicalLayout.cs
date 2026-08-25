namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// The layered (Sugiyama) layout: cycle removal, longest-path layering with a dummy in every
/// column a long edge crosses, constraint-aware crossing minimisation, then block compaction and
/// balance. Order-safe by construction: within a column the cross-axis coordinate strictly
/// increases, across columns the layer-axis coordinate differs, and every order constraint is an
/// inequality the compaction honoured — so no two anchors share (Y, X) and every pair sorts as
/// asked. Left-to-right lays layers out as columns; top-to-bottom runs the same pipeline on
/// transposed sizes and transposes the result back.
/// </summary>
public sealed class HierarchicalLayout : IGraphLayout
{
    public HierarchicalLayoutOptions Options { get; init; } = new();

    public LayoutResult Compute(LayoutGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var positions = new Dictionary<string, GraphPoint>(graph.Anchors.Count);
        if (graph.Anchors.Count == 0)
            return new LayoutResult(positions, LayoutMetrics.Empty);

        bool leftToRight = Options.Orientation == LayoutOrientation.LeftToRight;
        var layered = LayeredGraph.Build(graph, Options.EdgeThickness, swapAxes: !leftToRight);
        HierarchicalOrdering.Run(layered, Options.Sweeps);
        var coordinates = HierarchicalCoordinates.Assign(layered, Options);
        if (coordinates is null)
            return LayoutResult.Refused("The order constraints could not be satisfied by the hierarchical layout.");

        var (x, y) = coordinates.Value;
        for (int i = 0; i < layered.RealCount; i++)
        {
            float boxX = x[i] - layered.BoxX[i];
            float boxY = y[i] - layered.BoxY[i];
            positions[layered.Ids[i]] = leftToRight ? new GraphPoint(boxX, boxY) : new GraphPoint(boxY, boxX);
        }

        return new LayoutResult(positions, LayoutMetricsCounter.Count(graph, positions, 0, leftToRight));
    }
}
