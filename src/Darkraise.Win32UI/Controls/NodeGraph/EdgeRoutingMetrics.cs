namespace Darkraise.Win32UI.Controls;

/// <summary>
/// What the obstacle-avoiding router did on its last build. These are router-local counts over
/// <see cref="Routed"/> eligible Straight/Auto/Step/SmoothStep edges; custom, waypoint, self-loop,
/// hidden-endpoint, and otherwise ineligible edges are excluded. Use
/// <see cref="NodeGraph.ValidateGeometry"/> for authoritative whole-graph rendered geometry. Of the
/// eligible edges, <see cref="Searched"/> needed the corridor search because the plain path ran under a
/// card and <see cref="Occluded"/> had no valid route and kept its authored-style fallback;
/// <see cref="Crossings"/> between the routed polylines, <see cref="Bends"/> over all of them,
/// and the build time.
/// </summary>
public sealed record EdgeRoutingMetrics(int Routed, int Searched, int Occluded, int Crossings, int Bends, long ElapsedMs)
{
    /// <summary>The ids of the <see cref="Occluded"/> edges, in routing order.</summary>
    public IReadOnlyList<string> OccludedEdges { get; init; } = [];

    /// <summary>Those of <see cref="OccludedEdges"/> whose polyline port had no corridor cell to start from, as opposed to an obstructed Straight or no path between valid cells.</summary>
    public IReadOnlyList<string> WalledIn { get; init; } = [];

    /// <summary>Exact segment candidates examined while enforcing accepted-planar crossings.</summary>
    public int ConflictCandidates { get; init; }

    /// <summary>Exact segment candidates examined while creating residual bridge marks.</summary>
    public int BridgeCandidates { get; init; }

    public bool Equals(EdgeRoutingMetrics? other) =>
        other is not null
        && Routed == other.Routed
        && Searched == other.Searched
        && Occluded == other.Occluded
        && Crossings == other.Crossings
        && Bends == other.Bends
        && ElapsedMs == other.ElapsedMs
        && ConflictCandidates == other.ConflictCandidates
        && BridgeCandidates == other.BridgeCandidates
        && OccludedEdges.SequenceEqual(other.OccludedEdges)
        && WalledIn.SequenceEqual(other.WalledIn);

    public override int GetHashCode() =>
        HashCode.Combine(
            HashCode.Combine(Routed, Searched, Occluded, Crossings, Bends, ElapsedMs),
            HashCode.Combine(ConflictCandidates, BridgeCandidates, OccludedEdges.Count, WalledIn.Count)
        );
}
