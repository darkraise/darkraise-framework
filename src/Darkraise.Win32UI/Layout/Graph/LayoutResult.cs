namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>Deterministic route classification produced by a topology-aware layout.</summary>
public sealed record LayoutEdgeRoutingMetadata(
    string EdgeId,
    bool IsPlanarAccepted,
    bool IsResidual,
    IReadOnlyList<string> ParallelEdgeIds,
    bool IsSelfLoop,
    int SemanticPriority)
{
    /// <summary>Zero-based accepted-edge incidence in the source endpoint's cyclic rotation.</summary>
    public int SourceRotationIndex { get; init; } = -1;

    /// <summary>Accepted representative incidences in the source endpoint's cyclic rotation.</summary>
    public int SourceRotationCount { get; init; }

    /// <summary>Zero-based accepted-edge incidence in the target endpoint's cyclic rotation.</summary>
    public int TargetRotationIndex { get; init; } = -1;

    /// <summary>Accepted representative incidences in the target endpoint's cyclic rotation.</summary>
    public int TargetRotationCount { get; init; }
}

/// <summary>Machine-readable context for a physical-first placement refusal.</summary>
public sealed record LayoutPlacementRefusal(
    string Stage,
    IReadOnlyList<string> BodyIds,
    IReadOnlyList<string> NodeIds,
    IReadOnlyList<string> EdgeIds);

/// <summary>Internal counters and exact-oracle output from physical-first placement.</summary>
internal sealed record OrganicPlacementDiagnostics(
    OrganicPhysicalEmbeddingCounters Embedding,
    PhysicalEmbeddingSeedCounters Seed,
    OrganicClusterCompactionCounters Compaction,
    OrganicClusterValidationDiagnostics Validation);

/// <summary>
/// Positions of the anchors (top-left corners) and the metrics of the drawing. A non-null
/// <see cref="Refusal"/> means the order constraints could not be satisfied; then
/// <see cref="Positions"/> is empty and nothing should be applied.
/// </summary>
public sealed record LayoutResult(IReadOnlyDictionary<string, GraphPoint> Positions, LayoutMetrics Metrics, string? Refusal = null)
{
    private static readonly IReadOnlyDictionary<string, GraphPoint> None = new Dictionary<string, GraphPoint>();
    private static readonly IReadOnlyDictionary<string, LayoutEdgeRoutingMetadata> NoRouting
        = new Dictionary<string, LayoutEdgeRoutingMetadata>(StringComparer.Ordinal);

    /// <summary>The deterministic organic bodies that placement must preserve as units.</summary>
    public IReadOnlyList<LayoutRigidGroup> RigidGroups { get; init; } = [];

    /// <summary>Topology classifications keyed by <see cref="LayoutEdge.Id"/>.</summary>
    public IReadOnlyDictionary<string, LayoutEdgeRoutingMetadata> EdgeRouting { get; init; }
        = NoRouting;

    /// <summary>Structured context when physical placement declines to publish a drawing.</summary>
    public LayoutPlacementRefusal? PlacementRefusal { get; init; }

    /// <summary>Exact physical-first placement diagnostics, available to in-assembly diagnostics.</summary>
    internal OrganicPlacementDiagnostics? PhysicalPlacementDiagnostics { get; init; }

    public bool Applied => Refusal is null;

    public static LayoutResult Refused(string reason)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);
        return new LayoutResult(None, LayoutMetrics.Empty, reason);
    }

    internal static LayoutResult Refused(OrganicPlacementException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return Refused(error.Message) with
        {
            PlacementRefusal = new LayoutPlacementRefusal(
                error.Stage.ToString(), error.BodyIds, error.NodeIds, error.EdgeIds),
        };
    }
}
