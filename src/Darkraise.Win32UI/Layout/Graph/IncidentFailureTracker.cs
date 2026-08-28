namespace Darkraise.Win32UI.Layout.Graph;

internal readonly record struct IncidentConeFailure(int BodyId, int NodeId, int EdgeId);

internal sealed record IncidentFailureSummary(int[] BodyIds, int[] NodeIds, int[] EdgeIds);

/// <summary>Retains only incident-cone certificates observed on otherwise-admissible probes.</summary>
internal sealed class IncidentFailureTracker
{
    private readonly SortedSet<int> _bodies = [];
    private readonly SortedSet<int> _nodes = [];
    private readonly SortedSet<int> _edges = [];

    internal int BlockedCandidates { get; private set; }

    internal IncidentFailureSummary Summary => new(
        _bodies.ToArray(), _nodes.ToArray(), _edges.ToArray());

    internal void RecordBlockedCandidate(IEnumerable<IncidentConeFailure> failures)
    {
        IncidentConeFailure[] actual = failures.ToArray();
        if (actual.Length == 0)
            throw new ArgumentException("A blocked candidate requires an actual incident certificate.", nameof(failures));
        BlockedCandidates++;
        foreach (IncidentConeFailure failure in actual)
        {
            _bodies.Add(failure.BodyId);
            _nodes.Add(failure.NodeId);
            _edges.Add(failure.EdgeId);
        }
    }
}
