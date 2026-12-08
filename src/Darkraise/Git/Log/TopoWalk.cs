using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Git.Objects;

namespace Darkraise.Git.Log;

// git's incremental topo-order walk over a commit-graph (revision.c init_topo_walk, expand_topo_walk and
// next_topo_commit, REV_SORT_IN_GRAPH_ORDER). A commit's indegree is counted only down to the lowest generation
// the walk has reached, which is enough because a child's generation is always above its parent's; a commit is
// yielded once its last child has been. The order is HistoryWalker.TopologicalOrder's. A commit the graph does not
// hold is parsed from its object and gets an ID past the graph's positions and infinite generation, as git gives it.
internal sealed class TopoWalk
{
    private const int MaxTagDepth = 1000;

    private static readonly Comparer<(ulong Generation, ulong Date)> NewestFirst = Comparer<(
        ulong Generation,
        ulong Date
    )>.Create((x, y) => x.Generation != y.Generation ? y.Generation.CompareTo(x.Generation) : y.Date.CompareTo(x.Date));

    private readonly ObjectReadSession _session;
    private readonly CommitGraph _graph;
    private readonly CancellationToken _cancellationToken;
    private readonly List<Outside> _outside = [];
    private readonly Dictionary<IdKey, int> _outsideIds = [];
    private readonly int[] _indegree;
    private readonly bool[] _counted;
    private readonly string?[] _shas;
    private readonly PriorityQueue<int, (ulong Generation, ulong Date)> _indegreeQueue = new(NewestFirst);
    private readonly List<int> _topoStack = [];
    private readonly List<int> _expandParents = [];
    private readonly List<int> _countParents = [];
    private ulong _minGeneration = ulong.MaxValue;

    private TopoWalk(ObjectReadSession session, CommitGraph graph, CancellationToken cancellationToken)
    {
        _session = session;
        _graph = graph;
        _cancellationToken = cancellationToken;
        _indegree = new int[graph.Count];
        _counted = new bool[graph.Count];
        _shas = new string?[graph.Count];
    }

    // The commits whose parents the walk has counted or queued so far.
    internal int ExploredForTest { get; private set; }

    // Null when the graph carries no generation numbers: the caller then runs the full walk, as git runs its full
    // sort. The session must stay open while the walk is read, for the commits outside the graph.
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

        var walk = new TopoWalk(session, graph, cancellationToken);
        var starts = new List<int>();
        foreach (var sha in startObjects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = walk.Peel(sha);
            if (id >= 0 && !walk.Counted(id))
            {
                walk.Counted(id) = true;
                starts.Add(id);
            }
        }

        // prepare_revision_walk sorts the starts by commit date with a stable sort.
        var ordered = starts.OrderByDescending(walk.Date).ToList();
        foreach (var start in ordered)
        {
            var generation = walk.Generation(start);
            walk._indegreeQueue.Enqueue(start, (generation, walk.Date(start)));
            walk.ExploredForTest++;
            walk._minGeneration = Math.Min(walk._minGeneration, generation);
            walk.Indegree(start) = 1;
        }
        walk.CountToDepth(walk._minGeneration);

        for (var i = ordered.Count - 1; i >= 0; i--)
        {
            if (walk.Indegree(ordered[i]) == 1)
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

        var id = _topoStack[^1];
        _topoStack.RemoveAt(_topoStack.Count - 1);
        Indegree(id) = 0;

        GetParents(id, _expandParents);
        var parents = new string[_expandParents.Count];
        for (var i = 0; i < parents.Length; i++)
        {
            var parent = _expandParents[i];
            parents[i] = ShaOf(parent);
            var generation = Generation(parent);
            if (generation < _minGeneration)
            {
                _minGeneration = generation;
                CountToDepth(generation);
            }
            if (--Indegree(parent) == 1)
                _topoStack.Add(parent);
        }

        var sha = ShaOf(id);
        if (id < _graph.Count)
        {
            node = new HistoryNode(sha, parents, _graph.CommitDate(id));
            return true;
        }
        var outside = _outside[id - _graph.Count];
        node = new HistoryNode(sha, parents, outside.Date)
        {
            Info = new CommitInfo(
                sha,
                parents,
                outside.Commit.Author,
                outside.Commit.Committer,
                CommitObjectParser.ExtractSubject(outside.Commit.Message),
                CommitObjectParser.HasBody(outside.Commit.Message)
            ),
        };
        return true;
    }

    private string ShaOf(int id) =>
        id < _graph.Count ? _shas[id] ??= ObjectId.ToHex(_graph.Id(id)) : _outside[id - _graph.Count].Sha;

    private ref int Indegree(int id) => ref id < _graph.Count ? ref _indegree[id] : ref _outside[id - _graph.Count].Indegree;

    private ref bool Counted(int id) => ref id < _graph.Count ? ref _counted[id] : ref _outside[id - _graph.Count].Counted;

    private ulong Generation(int id) => id < _graph.Count ? _graph.Generation(id) : ulong.MaxValue;

    private ulong Date(int id) => id < _graph.Count ? _graph.CommitDate(id) : _outside[id - _graph.Count].Date;

    private void GetParents(int id, List<int> parents)
    {
        if (id < _graph.Count)
        {
            _graph.GetParents(id, parents);
            return;
        }
        var outside = _outside[id - _graph.Count];
        outside.Parents ??= [.. outside.ParentShas.Select(Resolve)];
        parents.Clear();
        parents.AddRange(outside.Parents);
    }

    // A parent's ID: its graph position, or the keyed commit read from its object.
    private int Resolve(string sha)
    {
        var bytes = ObjectId.Parse(sha);
        if (_graph.TryFind(bytes, out var position))
            return position;
        if (_outsideIds.TryGetValue(IdKey.Of(bytes), out var id))
            return id;
        var obj = Read(sha);
        if (obj.Type != GitObjectType.Commit)
            throw new InvalidDataException($"Parent {sha} is a {obj.Type}, not a commit.");
        return AddOutside(sha, bytes, obj);
    }

    private int AddOutside(string sha, byte[] bytes, GitObject obj)
    {
        var content = obj.Content.Span;
        var header = CommitObjectParser.ParseHeader(sha, content);
        var id = _graph.Count + _outside.Count;
        _outside.Add(new Outside(sha, header.Parents, header.CommitDate, CommitObjectParser.Parse(sha, content, header)));
        _outsideIds.Add(IdKey.Of(bytes), id);
        return id;
    }

    private GitObject Read(string sha)
    {
        if (!_session.TryRead(sha, out var obj))
            throw new ManagedHistoryUnavailableException($"Object {sha} is not in the object store.");
        return obj;
    }

    // compute_indegrees_to_depth: counts the children of every commit down to the cutoff generation.
    private void CountToDepth(ulong cutoff)
    {
        var steps = 0;
        while (_indegreeQueue.TryPeek(out var position, out var priority) && priority.Generation >= cutoff)
        {
            if ((++steps & 1023) == 0)
                _cancellationToken.ThrowIfCancellationRequested();
            _indegreeQueue.Dequeue();
            GetParents(position, _countParents);
            foreach (var parent in _countParents)
            {
                ref var indegree = ref Indegree(parent);
                indegree = indegree == 0 ? 2 : indegree + 1;
                ref var counted = ref Counted(parent);
                if (counted)
                    continue;
                counted = true;
                _indegreeQueue.Enqueue(parent, (Generation(parent), Date(parent)));
                ExploredForTest++;
            }
        }
    }

    // A starting object: tags peel to what they point at, and git skips a start that is not a commit (-1).
    private int Peel(string sha)
    {
        for (var depth = 0; depth < MaxTagDepth; depth++)
        {
            var bytes = ObjectId.Parse(sha);
            if (_graph.TryFind(bytes, out var position))
                return position;
            if (_outsideIds.TryGetValue(IdKey.Of(bytes), out var id))
                return id;
            var obj = Read(sha);
            switch (obj.Type)
            {
                case GitObjectType.Commit:
                    return AddOutside(sha, bytes, obj);
                case GitObjectType.Tag:
                    sha = HistoryWalker.TagTarget(sha, obj.Content.Span);
                    break;
                default:
                    return -1;
            }
        }
        throw new InvalidDataException($"Tag chain from {sha} is deeper than {MaxTagDepth}.");
    }

    private sealed class Outside(string sha, string[] parentShas, ulong date, ParsedCommit commit)
    {
        public string Sha { get; } = sha;

        public string[] ParentShas { get; } = parentShas;

        public ulong Date { get; } = date;

        public ParsedCommit Commit { get; } = commit;

        public int[]? Parents { get; set; }

        public int Indegree;

        public bool Counted;
    }

    // A commit's 20 ID bytes as a dictionary key.
    private readonly record struct IdKey(ulong High, ulong Middle, uint Low)
    {
        public static IdKey Of(ReadOnlySpan<byte> id) =>
            new(
                BinaryPrimitives.ReadUInt64BigEndian(id),
                BinaryPrimitives.ReadUInt64BigEndian(id[8..]),
                BinaryPrimitives.ReadUInt32BigEndian(id[16..])
            );
    }
}
