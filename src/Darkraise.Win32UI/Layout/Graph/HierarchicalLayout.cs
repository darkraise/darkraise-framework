namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>
/// The layered (Sugiyama) layout: cycle removal, longest-path layering with a dummy in every
/// column a long edge crosses, constraint-aware crossing minimisation, then block compaction and
/// balance. Left-to-right lays layers out as columns and is order-safe by construction: within a
/// column the cross-axis coordinate strictly increases, across columns the layer-axis coordinate
/// differs, and every order constraint is an inequality the compaction honoured. Top-to-bottom
/// runs the same pipeline on transposed sizes and transposes the result back, which puts the
/// comparator's first axis on the layers — a relation the compaction does not model — so there
/// the order repair does the work. The repair runs in both orientations as the safety net (a
/// footprint hanging far to the left of its anchor can still invert two anchors on one row) and
/// reports through <see cref="LayoutMetrics.Repaired"/>: zero is the expected reading left-to-right.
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

        if (Options.EdgeStyle != LayoutEdgeStyle.Orthogonal)
            StraightOcclusionPass.Run(
                graph,
                positions,
                leftToRight,
                Options.NodeSpacing,
                Options.EdgeStyle == LayoutEdgeStyle.Curved ? Options.NodeSpacing : 0f,
                StraightOcclusionPass.DefaultPasses
            );

        var rank = graph.Anchors.Select(a => a.Id).ToList();
        if (!LayoutOrderRepair.Apply(positions, graph.OrderConstraints, rank, 1f, out int repaired))
            return LayoutResult.Refused("The order constraints could not be satisfied by the hierarchical layout.");
        repaired += LayoutOrderRepair.SeparateAcross(graph, positions, Options.NodeSpacing);
        return new LayoutResult(
            positions,
            LayoutMetricsCounter.Count(graph, positions, repaired, leftToRight, Options.EdgeStyle)
        );
    }
}
