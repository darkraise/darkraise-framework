using System.Diagnostics.CodeAnalysis;
using Darkraise.Git.Objects;

namespace Darkraise.Git.Log;

// git's incremental topo-order walk over a commit-graph (revision.c init_topo_walk, expand_topo_walk and
// next_topo_commit, REV_SORT_IN_GRAPH_ORDER). A commit's indegree is counted only down to the lowest generation
// the walk has reached, which is enough because a child's generation is always above its parent's; a commit is
// yielded once its last child has been. The order is HistoryWalker.TopologicalOrder's.
internal sealed class TopoWalk
{
    private const int MaxTagDepth = 1000;

    private static readonly Comparer<(ulong Generation, ulong Date)> NewestFirst = Comparer<(
        ulong Generation,
        ulong Date
    )>.Create((x, y) => x.Generation != y.Generation ? y.Generation.CompareTo(x.Generation) : y.Date.CompareTo(x.Date));

    private readonly CommitGraph _graph;
    private readonly CancellationToken _cancellationToken;
    private readonly int[] _indegree;
    private readonly bool[] _counted;
    private readonly string?[] _shas;
    private readonly PriorityQueue<int, (ulong Generation, ulong Date)> _indegreeQueue = new(NewestFirst);
    private readonly List<int> _topoStack = [];
    private readonly List<int> _expandParents = [];
    private readonly List<int> _countParents = [];
    private ulong _minGeneration = ulong.MaxValue;

    private TopoWalk(CommitGraph graph, CancellationToken cancellationToken)
    {
        _graph = graph;
        _cancellationToken = cancellationToken;
        _indegree = new int[graph.Count];
        _counted = new bool[graph.Count];
        _shas = new string?[graph.Count];
    }

    // The commits whose parents the walk has counted or queued so far.
    internal int ExploredForTest { get; private set; }

    // Null when the graph carries no generation numbers or a starting commit is outside it: the caller then
    // runs the full walk, as git runs its full sort.
    public static TopoWalk? TryStart(
        ObjectReadSession session,
        CommitGraph graph,
        IReadOnlyList<string> startObjects,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(startObjects);
        if (!graph.HasGenerationNumbers)
            return null;

        var walk = new TopoWalk(graph, cancellationToken);
        var starts = new List<int>();
        foreach (var sha in startObjects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryPeel(session, graph, sha, out var position))
                return null;
            if (position >= 0 && !walk._counted[position])
            {
                walk._counted[position] = true;
                starts.Add(position);
            }
        }

        // prepare_revision_walk sorts the starts by commit date with a stable sort.
        var ordered = starts.OrderByDescending(graph.CommitDate).ToList();
        foreach (var start in ordered)
        {
            var generation = graph.Generation(start);
            walk._indegreeQueue.Enqueue(start, (generation, graph.CommitDate(start)));
            walk.ExploredForTest++;
            walk._minGeneration = Math.Min(walk._minGeneration, generation);
            walk._indegree[start] = 1;
        }
        walk.CountToDepth(walk._minGeneration);

        for (var i = ordered.Count - 1; i >= 0; i--)
        {
            if (walk._indegree[ordered[i]] == 1)
                walk._topoStack.Add(ordered[i]);
        }
        return walk;
    }

    public bool TryNext([NotNullWhen(true)] out HistoryNode? node)
    {
        if (_topoStack.Count == 0)
        {
            node = null;
            return false;
        }

        var position = _topoStack[^1];
        _topoStack.RemoveAt(_topoStack.Count - 1);
        _indegree[position] = 0;

        _graph.GetParents(position, _expandParents);
        var parents = new string[_expandParents.Count];
        for (var i = 0; i < parents.Length; i++)
        {
            var parent = _expandParents[i];
            parents[i] = ShaOf(parent);
            var generation = _graph.Generation(parent);
            if (generation < _minGeneration)
            {
                _minGeneration = generation;
                CountToDepth(generation);
            }
            if (--_indegree[parent] == 1)
                _topoStack.Add(parent);
        }

        node = new HistoryNode(ShaOf(position), parents, _graph.CommitDate(position));
        return true;
    }

    private string ShaOf(int position) => _shas[position] ??= ObjectId.ToHex(_graph.Id(position));

    // compute_indegrees_to_depth: counts the children of every commit down to the cutoff generation.
    private void CountToDepth(ulong cutoff)
    {
        var steps = 0;
        while (_indegreeQueue.TryPeek(out var position, out var priority) && priority.Generation >= cutoff)
        {
            if ((++steps & 1023) == 0)
                _cancellationToken.ThrowIfCancellationRequested();
            _indegreeQueue.Dequeue();
            _graph.GetParents(position, _countParents);
            foreach (var parent in _countParents)
            {
                _indegree[parent] = _indegree[parent] == 0 ? 2 : _indegree[parent] + 1;
                if (_counted[parent])
                    continue;
                _counted[parent] = true;
                _indegreeQueue.Enqueue(parent, (_graph.Generation(parent), _graph.CommitDate(parent)));
                ExploredForTest++;
            }
        }
    }

    // A starting object: tags peel to what they point at, and git skips a start that is not a commit. Position
    // is -1 for a skipped start; false means a starting commit is outside the graph.
    private static bool TryPeel(ObjectReadSession session, CommitGraph graph, string sha, out int position)
    {
        for (var depth = 0; depth < MaxTagDepth; depth++)
        {
            if (graph.TryFind(ObjectId.Parse(sha), out position))
                return true;
            if (!session.TryRead(sha, out var obj))
                throw new ManagedHistoryUnavailableException($"Object {sha} is not in the object store.");
            switch (obj.Type)
            {
                case GitObjectType.Commit:
                    position = -1;
                    return false;
                case GitObjectType.Tag:
                    sha = HistoryWalker.TagTarget(sha, obj.Content.Span);
                    break;
                default:
                    position = -1;
                    return true;
            }
        }
        throw new InvalidDataException($"Tag chain from {sha} is deeper than {MaxTagDepth}.");
    }
}
