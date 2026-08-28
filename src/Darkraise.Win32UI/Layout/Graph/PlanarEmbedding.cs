namespace Darkraise.Win32UI.Layout.Graph;

internal readonly record struct PlanarEdge(
    int Id,
    int A,
    int B,
    int ReferencePriority = 2,
    int FlowRank = 0);

internal sealed record PlanarEmbeddingResult(
    bool InputIsPlanar,
    IReadOnlyDictionary<int, IReadOnlyList<int>> Rotation,
    IReadOnlyList<PlanarEdge> AcceptedEdges,
    IReadOnlyList<PlanarEdge> ResidualEdges,
    IReadOnlyDictionary<int, IReadOnlyList<int>> ParallelEdgeIds,
    IReadOnlyList<int> SelfLoopEdgeIds);

/// <summary>
/// Computes a deterministic cyclic embedding of a simple undirected quotient graph. The
/// planarity decision and rotation use the left-right conflict-stack algorithm; coordinates are
/// deliberately absent from every topology decision.
/// </summary>
internal static class PlanarEmbedding
{
    /// <summary>
    /// Runs the exact whole-graph left-right oracle over an already normalized simple graph.
    /// Returns a complete rotation when planar and <see langword="null"/> otherwise.
    /// </summary>
    internal static IReadOnlyDictionary<int, IReadOnlyList<int>>? TryComputeExactSimple(
        int nodeCount,
        IReadOnlyList<PlanarEdge> simpleEdges) =>
        LeftRightPlanarity.TryEmbed(nodeCount, simpleEdges);

    public static PlanarEmbeddingResult Compute(int nodeCount, IReadOnlyList<PlanarEdge> edges)
    {
        if (nodeCount < 0)
            throw new ArgumentOutOfRangeException(nameof(nodeCount), nodeCount, "Node count cannot be negative.");
        ArgumentNullException.ThrowIfNull(edges);

        var orderedInput = edges
            .OrderBy(edge => edge.Id)
            .ThenBy(edge => Math.Min(edge.A, edge.B))
            .ThenBy(edge => Math.Max(edge.A, edge.B))
            .ToArray();
        var duplicateIds = orderedInput
            .GroupBy(edge => edge.Id)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToArray();
        if (duplicateIds.Length > 0)
            throw new ArgumentException(
                $"Edge ids must be unique. Duplicate ids: {string.Join(", ", duplicateIds)}.",
                nameof(edges));

        foreach (var edge in orderedInput)
        {
            if ((uint)edge.A >= (uint)nodeCount || (uint)edge.B >= (uint)nodeCount)
                throw new ArgumentOutOfRangeException(
                    nameof(edges),
                    $"Edge {edge.Id} has endpoint ({edge.A}, {edge.B}) outside [0, {nodeCount}).");
        }

        var selfLoops = orderedInput
            .Where(edge => edge.A == edge.B)
            .Select(edge => edge.Id)
            .ToArray();
        var groups = orderedInput
            .Where(edge => edge.A != edge.B)
            .GroupBy(edge => (A: Math.Min(edge.A, edge.B), B: Math.Max(edge.A, edge.B)))
            .OrderBy(group => group.Key.A)
            .ThenBy(group => group.Key.B)
            .ToArray();
        var representatives = new List<PlanarEdge>(groups.Length);
        var parallelIds = new SortedDictionary<int, IReadOnlyList<int>>();
        foreach (var group in groups)
        {
            var copies = group.OrderBy(edge => edge.Id).ToArray();
            var representative = copies[0] with { A = group.Key.A, B = group.Key.B };
            representatives.Add(representative);
            if (copies.Length > 1)
                parallelIds.Add(representative.Id, new StableList<int>(copies.Select(edge => edge.Id)));
        }

        var fullEmbedding = TryComputeExactSimple(nodeCount, representatives);
        bool inputIsPlanar = fullEmbedding is not null;
        IReadOnlyList<PlanarEdge> accepted;
        IReadOnlyList<PlanarEdge> residual;
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation;
        if (inputIsPlanar)
        {
            accepted = new StableList<PlanarEdge>(representatives);
            residual = new StableList<PlanarEdge>([]);
            rotation = fullEmbedding!;
        }
        else
        {
            var priorityOrder = representatives
                .OrderBy(edge => edge.ReferencePriority)
                .ThenBy(edge => edge.FlowRank)
                .ThenBy(edge => edge.Id)
                .ToArray();
            var acceptedBuilder = new List<PlanarEdge>();
            var residualBuilder = new List<PlanarEdge>();
            IReadOnlyDictionary<int, IReadOnlyList<int>>? acceptedRotation = null;
            foreach (var edge in priorityOrder)
            {
                acceptedBuilder.Add(edge);
                var trialRotation = TryComputeExactSimple(nodeCount, acceptedBuilder);
                if (trialRotation is null)
                {
                    acceptedBuilder.RemoveAt(acceptedBuilder.Count - 1);
                    residualBuilder.Add(edge);
                }
                else
                {
                    acceptedRotation = trialRotation;
                }
            }

            accepted = new StableList<PlanarEdge>(acceptedBuilder);
            residual = new StableList<PlanarEdge>(residualBuilder);
            rotation = acceptedRotation
                ?? throw new InvalidOperationException("A non-planar graph produced no accepted planar edge.");
        }

        return new PlanarEmbeddingResult(
            inputIsPlanar,
            rotation,
            accepted,
            residual,
            new StableDictionary<int, IReadOnlyList<int>>(parallelIds),
            new StableList<int>(selfLoops));
    }

    private sealed class LeftRightPlanarity
    {
        private readonly int _nodeCount;
        private readonly IReadOnlyList<PlanarEdge> _edges;
        private readonly List<int>[] _adjacency;
        private readonly List<int>[] _outgoing;
        private readonly List<int>[] _orderedOutgoing;
        private readonly bool[] _oriented;
        private readonly int[] _from;
        private readonly int[] _to;
        private readonly int[] _height;
        private readonly int[] _parentEdge;
        private readonly int[] _lowPoint;
        private readonly int[] _secondLowPoint;
        private readonly int[] _nestingDepth;
        private readonly int[] _reference;
        private readonly int[] _side;
        private readonly int[] _stackBottom;
        private readonly int[] _lowPointEdge;
        private readonly List<ConflictPair> _conflicts = [];
        private readonly List<int> _roots = [];
        private readonly RotationBuilder[] _rotation;
        private readonly int[] _leftReference;
        private readonly int[] _rightReference;

        private LeftRightPlanarity(int nodeCount, IReadOnlyList<PlanarEdge> edges)
        {
            _nodeCount = nodeCount;
            _edges = edges;
            _adjacency = NewLists(nodeCount);
            _outgoing = NewLists(nodeCount);
            _orderedOutgoing = NewLists(nodeCount);
            _rotation = Enumerable.Range(0, nodeCount).Select(_ => new RotationBuilder()).ToArray();
            _oriented = new bool[edges.Count];
            _from = new int[edges.Count];
            _to = new int[edges.Count];
            _height = Enumerable.Repeat(-1, nodeCount).ToArray();
            _parentEdge = Enumerable.Repeat(-1, nodeCount).ToArray();
            _lowPoint = new int[edges.Count];
            _secondLowPoint = new int[edges.Count];
            _nestingDepth = new int[edges.Count];
            _reference = Enumerable.Repeat(-1, edges.Count).ToArray();
            _side = Enumerable.Repeat(1, edges.Count).ToArray();
            _stackBottom = new int[edges.Count];
            _lowPointEdge = Enumerable.Repeat(-1, edges.Count).ToArray();
            _leftReference = Enumerable.Repeat(-1, nodeCount).ToArray();
            _rightReference = Enumerable.Repeat(-1, nodeCount).ToArray();

            for (int edge = 0; edge < edges.Count; edge++)
            {
                _adjacency[edges[edge].A].Add(edge);
                _adjacency[edges[edge].B].Add(edge);
            }
            for (int node = 0; node < nodeCount; node++)
                _adjacency[node].Sort((left, right) =>
                {
                    int byNeighbor = Other(left, node).CompareTo(Other(right, node));
                    return byNeighbor != 0 ? byNeighbor : edges[left].Id.CompareTo(edges[right].Id);
                });
        }

        public static IReadOnlyDictionary<int, IReadOnlyList<int>>? TryEmbed(
            int nodeCount,
            IReadOnlyList<PlanarEdge> edges)
        {
            if (nodeCount > 2 && edges.Count > (3L * nodeCount) - 6)
                return null;

            var state = new LeftRightPlanarity(nodeCount, edges);
            return state.Run();
        }

        private IReadOnlyDictionary<int, IReadOnlyList<int>>? Run()
        {
            for (int root = 0; root < _nodeCount; root++)
            {
                if (_height[root] >= 0)
                    continue;
                _height[root] = 0;
                _roots.Add(root);
                Orient(root);
            }

            for (int node = 0; node < _nodeCount; node++)
            {
                _orderedOutgoing[node].AddRange(_outgoing[node]);
                _orderedOutgoing[node].Sort(CompareNesting);
            }
            foreach (int root in _roots)
                if (!Test(root))
                    return null;

            for (int edge = 0; edge < _edges.Count; edge++)
                _nestingDepth[edge] *= ResolveSide(edge);
            for (int node = 0; node < _nodeCount; node++)
            {
                _orderedOutgoing[node].Sort(CompareNesting);
                foreach (int edge in _orderedOutgoing[node])
                    _rotation[node].AddLast(_to[edge]);
            }
            foreach (int root in _roots)
                CompleteEmbedding(root);

            var edgeByPair = _edges.ToDictionary(edge => (edge.A, edge.B), edge => edge.Id);
            var result = new SortedDictionary<int, IReadOnlyList<int>>();
            for (int node = 0; node < _nodeCount; node++)
            {
                var ids = _rotation[node].Values()
                    .Select(neighbor => edgeByPair[(Math.Min(node, neighbor), Math.Max(node, neighbor))])
                    .ToList();
                RotateToSmallest(ids);
                result.Add(node, new StableList<int>(ids));
            }
            return new StableDictionary<int, IReadOnlyList<int>>(result);
        }

        private void Orient(int node)
        {
            int parent = _parentEdge[node];
            foreach (int edge in _adjacency[node])
            {
                if (_oriented[edge])
                    continue;
                _oriented[edge] = true;
                _from[edge] = node;
                _to[edge] = Other(edge, node);
                _outgoing[node].Add(edge);
                _lowPoint[edge] = _height[node];
                _secondLowPoint[edge] = _height[node];

                int next = _to[edge];
                if (_height[next] < 0)
                {
                    _parentEdge[next] = edge;
                    _height[next] = _height[node] + 1;
                    Orient(next);
                }
                else
                {
                    _lowPoint[edge] = _height[next];
                }

                _nestingDepth[edge] = 2 * _lowPoint[edge];
                if (_secondLowPoint[edge] < _height[node])
                    _nestingDepth[edge]++;

                if (parent < 0)
                    continue;
                if (_lowPoint[edge] < _lowPoint[parent])
                {
                    _secondLowPoint[parent] = Math.Min(_lowPoint[parent], _secondLowPoint[edge]);
                    _lowPoint[parent] = _lowPoint[edge];
                }
                else if (_lowPoint[edge] > _lowPoint[parent])
                {
                    _secondLowPoint[parent] = Math.Min(_secondLowPoint[parent], _lowPoint[edge]);
                }
                else
                {
                    _secondLowPoint[parent] = Math.Min(_secondLowPoint[parent], _secondLowPoint[edge]);
                }
            }
        }

        private bool Test(int node)
        {
            int parent = _parentEdge[node];
            for (int index = 0; index < _orderedOutgoing[node].Count; index++)
            {
                int edge = _orderedOutgoing[node][index];
                _stackBottom[edge] = _conflicts.Count;
                int next = _to[edge];
                if (_parentEdge[next] == edge)
                {
                    if (!Test(next))
                        return false;
                }
                else
                {
                    _lowPointEdge[edge] = edge;
                    _conflicts.Add(new ConflictPair(new Interval(), new Interval(edge, edge)));
                }

                if (_lowPoint[edge] >= _height[node])
                    continue;
                if (index == 0)
                    _lowPointEdge[parent] = _lowPointEdge[edge];
                else if (!AddConstraints(edge, parent))
                    return false;
            }

            if (parent >= 0)
                RemoveBackEdges(parent);
            return true;
        }

        private bool AddConstraints(int edge, int parent)
        {
            var merged = new ConflictPair();
            do
            {
                var pair = PopConflict();
                if (!pair.Left.IsEmpty)
                    pair.Swap();
                if (!pair.Left.IsEmpty)
                    return false;
                if (_lowPoint[pair.Right.Low] > _lowPoint[parent])
                {
                    if (merged.Right.IsEmpty)
                        merged.Right = pair.Right.Copy();
                    else
                        _reference[merged.Right.Low] = pair.Right.High;
                    merged.Right.Low = pair.Right.Low;
                }
                else
                {
                    _reference[pair.Right.Low] = _lowPointEdge[parent];
                }
            }
            while (_conflicts.Count > _stackBottom[edge]);

            while (_conflicts.Count > 0
                   && (Conflicts(_conflicts[^1].Left, edge) || Conflicts(_conflicts[^1].Right, edge)))
            {
                var pair = PopConflict();
                if (Conflicts(pair.Right, edge))
                    pair.Swap();
                if (Conflicts(pair.Right, edge))
                    return false;

                if (!merged.Right.IsEmpty)
                    _reference[merged.Right.Low] = pair.Right.High;
                if (pair.Right.Low >= 0)
                    merged.Right.Low = pair.Right.Low;

                if (merged.Left.IsEmpty)
                    merged.Left = pair.Left.Copy();
                else
                    _reference[merged.Left.Low] = pair.Left.High;
                merged.Left.Low = pair.Left.Low;
            }

            if (!merged.Left.IsEmpty || !merged.Right.IsEmpty)
                _conflicts.Add(merged);
            return true;
        }

        private void RemoveBackEdges(int edge)
        {
            int origin = _from[edge];
            while (_conflicts.Count > 0 && Lowest(_conflicts[^1]) == _height[origin])
            {
                var pair = PopConflict();
                if (pair.Left.Low >= 0)
                    _side[pair.Left.Low] = -1;
            }

            if (_conflicts.Count > 0)
            {
                var pair = PopConflict();
                while (pair.Left.High >= 0 && _to[pair.Left.High] == origin)
                    pair.Left.High = _reference[pair.Left.High];
                if (pair.Left.High < 0 && pair.Left.Low >= 0)
                {
                    _reference[pair.Left.Low] = pair.Right.Low;
                    _side[pair.Left.Low] = -1;
                    pair.Left.Low = -1;
                }

                while (pair.Right.High >= 0 && _to[pair.Right.High] == origin)
                    pair.Right.High = _reference[pair.Right.High];
                if (pair.Right.High < 0 && pair.Right.Low >= 0)
                {
                    _reference[pair.Right.Low] = pair.Left.Low;
                    _side[pair.Right.Low] = -1;
                    pair.Right.Low = -1;
                }
                _conflicts.Add(pair);
            }

            if (_lowPoint[edge] < _height[origin])
            {
                var pair = _conflicts[^1];
                int leftHigh = pair.Left.High;
                int rightHigh = pair.Right.High;
                _reference[edge] = leftHigh >= 0
                    && (rightHigh < 0 || _lowPoint[leftHigh] > _lowPoint[rightHigh])
                        ? leftHigh
                        : rightHigh;
            }
        }

        private int ResolveSide(int edge)
        {
            if (_reference[edge] >= 0)
            {
                _side[edge] *= ResolveSide(_reference[edge]);
                _reference[edge] = -1;
            }
            return _side[edge];
        }

        private void CompleteEmbedding(int node)
        {
            foreach (int edge in _orderedOutgoing[node])
            {
                int next = _to[edge];
                if (_parentEdge[next] == edge)
                {
                    InsertFirst(next, node);
                    _leftReference[node] = next;
                    _rightReference[node] = next;
                    CompleteEmbedding(next);
                }
                else if (_side[edge] == 1)
                {
                    InsertAfter(next, node, _rightReference[next]);
                }
                else
                {
                    InsertBefore(next, node, _leftReference[next]);
                    _leftReference[next] = node;
                }
            }
        }

        private int CompareNesting(int left, int right)
        {
            int byDepth = _nestingDepth[left].CompareTo(_nestingDepth[right]);
            if (byDepth != 0)
                return byDepth;
            int byTarget = _to[left].CompareTo(_to[right]);
            return byTarget != 0 ? byTarget : _edges[left].Id.CompareTo(_edges[right].Id);
        }

        private bool Conflicts(Interval interval, int edge) =>
            !interval.IsEmpty && _lowPoint[interval.High] > _lowPoint[edge];

        private int Lowest(ConflictPair pair)
        {
            if (pair.Left.IsEmpty)
                return _lowPoint[pair.Right.Low];
            if (pair.Right.IsEmpty)
                return _lowPoint[pair.Left.Low];
            return Math.Min(_lowPoint[pair.Left.Low], _lowPoint[pair.Right.Low]);
        }

        private ConflictPair PopConflict()
        {
            var pair = _conflicts[^1];
            _conflicts.RemoveAt(_conflicts.Count - 1);
            return pair;
        }

        private int Other(int edge, int node) => _edges[edge].A == node ? _edges[edge].B : _edges[edge].A;

        private void InsertFirst(int node, int neighbor) => _rotation[node].AddFirst(neighbor);

        private void InsertAfter(int node, int neighbor, int reference)
        {
            _rotation[node].InsertAfter(neighbor, reference);
        }

        private void InsertBefore(int node, int neighbor, int reference)
        {
            _rotation[node].InsertBefore(neighbor, reference);
        }

        private static List<int>[] NewLists(int count) =>
            Enumerable.Range(0, count).Select(_ => new List<int>()).ToArray();

        private static void RotateToSmallest(List<int> values)
        {
            if (values.Count < 2)
                return;
            int start = 0;
            for (int index = 1; index < values.Count; index++)
                if (values[index] < values[start])
                    start = index;
            if (start == 0)
                return;
            var ordered = values.Skip(start).Concat(values.Take(start)).ToArray();
            values.Clear();
            values.AddRange(ordered);
        }

        private sealed class Interval(int low = -1, int high = -1)
        {
            public int Low { get; set; } = low;
            public int High { get; set; } = high;
            public bool IsEmpty => Low < 0 && High < 0;
            public Interval Copy() => new(Low, High);
        }

        private sealed class ConflictPair(Interval? left = null, Interval? right = null)
        {
            public Interval Left { get; set; } = left ?? new Interval();
            public Interval Right { get; set; } = right ?? new Interval();

            public void Swap() => (Left, Right) = (Right, Left);
        }

        /// <summary>Constant-time half-edge insertion with an explicit deterministic start.</summary>
        private sealed class RotationBuilder
        {
            private readonly Dictionary<int, RotationEntry> _byNeighbor = [];
            private RotationEntry? _first;

            public void AddLast(int neighbor)
            {
                var entry = new RotationEntry(neighbor);
                _byNeighbor.Add(neighbor, entry);
                if (_first is null)
                {
                    entry.Previous = entry;
                    entry.Next = entry;
                    _first = entry;
                    return;
                }
                InsertBetween(entry, _first.Previous!, _first);
            }

            public void AddFirst(int neighbor)
            {
                AddLast(neighbor);
                _first = _byNeighbor[neighbor];
            }

            public void InsertAfter(int neighbor, int reference)
            {
                var at = _byNeighbor[reference];
                var entry = new RotationEntry(neighbor);
                _byNeighbor.Add(neighbor, entry);
                InsertBetween(entry, at, at.Next!);
            }

            public void InsertBefore(int neighbor, int reference)
            {
                var at = _byNeighbor[reference];
                var entry = new RotationEntry(neighbor);
                _byNeighbor.Add(neighbor, entry);
                InsertBetween(entry, at.Previous!, at);
                if (_first == at)
                    _first = entry;
            }

            public IEnumerable<int> Values()
            {
                if (_first is null)
                    yield break;
                var current = _first;
                do
                {
                    yield return current.Neighbor;
                    current = current.Next!;
                }
                while (current != _first);
            }

            private static void InsertBetween(RotationEntry entry, RotationEntry previous, RotationEntry next)
            {
                entry.Previous = previous;
                entry.Next = next;
                previous.Next = entry;
                next.Previous = entry;
            }

            private sealed class RotationEntry(int neighbor)
            {
                public int Neighbor { get; } = neighbor;
                public RotationEntry? Previous { get; set; }
                public RotationEntry? Next { get; set; }
            }
        }
    }

    private sealed class StableList<T>(IEnumerable<T> values) : IReadOnlyList<T>, IEquatable<StableList<T>>
    {
        private readonly T[] _values = values.ToArray();

        public int Count => _values.Length;
        public T this[int index] => _values[index];
        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_values).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _values.GetEnumerator();
        public bool Equals(StableList<T>? other) => other is not null && _values.SequenceEqual(other._values);
        public override bool Equals(object? obj) => obj is IReadOnlyList<T> values && _values.SequenceEqual(values);
        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var value in _values)
                hash.Add(value);
            return hash.ToHashCode();
        }
    }

    private sealed class StableDictionary<TKey, TValue>
        : IReadOnlyDictionary<TKey, TValue>, IEquatable<StableDictionary<TKey, TValue>>
        where TKey : notnull
    {
        private readonly Dictionary<TKey, TValue> _values;
        private readonly TKey[] _keys;

        public StableDictionary(IEnumerable<KeyValuePair<TKey, TValue>> values)
        {
            var materialized = values.ToArray();
            _values = materialized.ToDictionary(pair => pair.Key, pair => pair.Value);
            _keys = materialized.Select(pair => pair.Key).ToArray();
        }

        public int Count => _values.Count;
        public IEnumerable<TKey> Keys => _keys;
        public IEnumerable<TValue> Values => _keys.Select(key => _values[key]);
        public TValue this[TKey key] => _values[key];
        public bool ContainsKey(TKey key) => _values.ContainsKey(key);
        public bool TryGetValue(TKey key, out TValue value) => _values.TryGetValue(key, out value!);
        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() =>
            _keys.Select(key => new KeyValuePair<TKey, TValue>(key, _values[key])).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public bool Equals(StableDictionary<TKey, TValue>? other) =>
            other is not null && this.SequenceEqual(other);
        public override bool Equals(object? obj) =>
            obj is IReadOnlyDictionary<TKey, TValue> other && this.SequenceEqual(other);
        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var pair in this)
                hash.Add(pair);
            return hash.ToHashCode();
        }
    }
}
