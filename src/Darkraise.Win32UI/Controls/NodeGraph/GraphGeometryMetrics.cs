namespace Darkraise.Win32UI.Controls;

/// <summary>The kind of whole-graph geometry conflict found in the rendered graph.</summary>
public enum GraphGeometryIssueKind
{
    NodeNode,
    FootprintFootprint,
    EdgeNode,
    EdgeOverlap,
    Crossing,
    UnmarkedCrossing,
}

/// <summary>A deterministic, graph-space diagnostic for one whole-graph geometry conflict.</summary>
public sealed record GraphGeometryIssue(
    GraphGeometryIssueKind Kind,
    string PrimaryId,
    string SecondaryId,
    GraphPoint At);

/// <summary>Authoritative counts over every visible node and every rendered edge path.</summary>
public sealed record GraphGeometryMetrics(
    int NodeOverlaps,
    int FootprintOverlaps,
    int EdgeNodeIntersections,
    int EdgeOverlaps,
    int Crossings,
    int UnmarkedCrossings,
    int Bridges,
    int Bends,
    float EdgeLength,
    long ElapsedMs,
    IReadOnlyList<GraphGeometryIssue> Issues);
