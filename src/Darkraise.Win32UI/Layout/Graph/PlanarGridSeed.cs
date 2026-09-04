namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

internal sealed record PlanarSeedResult(
    IReadOnlyDictionary<int, GraphPoint> Positions,
    IReadOnlyList<IReadOnlyList<int>> ProtectedFaces
);

/// <summary>
/// Constructs a deterministic straight-line integer-grid drawing from a planar rotation system.
/// Virtual chords close articulation slots and triangulate faces; canonical order drives every
/// coordinate through the Chrobak-Payne shift construction. Virtual edges never escape.
/// </summary>
internal static class PlanarGridSeed
{
    public static PlanarSeedResult Place(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation,
        IReadOnlyList<int> rank
    )
    {
        Validate(nodeCount, edges, rotation, rank);
        if (nodeCount == 0)
            return new(new StableDictionary<int, GraphPoint>([]), new StableList<IReadOnlyList<int>>([]));

        var orderedEdges = edges
            .Select(edge => edge.A < edge.B ? edge : edge with { A = edge.B, B = edge.A })
            .OrderBy(edge => edge.Id)
            .ToArray();
        var edgeById = orderedEdges.ToDictionary(edge => edge.Id);
        var positioned = new SortedDictionary<int, GridPoint>();
        long componentX = 0;

        foreach (var component in ConnectedComponents(nodeCount, orderedEdges, rank))
        {
            var member = component.ToHashSet();
            var componentEdges = orderedEdges.Where(edge => member.Contains(edge.A) && member.Contains(edge.B)).ToArray();
            Dictionary<int, GridPoint> local;
            if (component.Length == 1)
            {
                local = new() { [component[0]] = new(0, 0) };
            }
            else if (component.Length == 2)
            {
                local = new() { [component[0]] = new(0, 0), [component[1]] = new(1, 0) };
            }
            else
            {
                var embedding = MutableEmbedding.From(component, componentEdges, edgeById, rotation);
                var ordering = CanonicalOrdering(embedding, Triangulate(embedding, rank), rank);
                local = DrawCanonical(ordering);

                if (!RotationMatches(local, componentEdges, rotation, component))
                {
                    long reflectedMaxX = local.Values.Max(point => point.X);
                    foreach (int vertex in component)
                        local[vertex] = new GridPoint(reflectedMaxX - local[vertex].X, local[vertex].Y);
                }
                if (!RotationMatches(local, componentEdges, rotation, component))
                    throw new ArgumentException(
                        "The supplied rotation is not compatible with its planar edge set.",
                        nameof(rotation)
                    );
            }

            long minX = local.Values.Min(point => point.X);
            long maxX = local.Values.Max(point => point.X);
            long minY = local.Values.Min(point => point.Y);
            foreach (int vertex in component)
            {
                var point = local[vertex];
                positioned.Add(vertex, new GridPoint(checked(componentX + point.X - minX), checked(point.Y - minY)));
            }
            componentX = checked(componentX + maxX - minX + 2);
        }

        var result = positioned.ToDictionary(pair => pair.Key, pair => ToGraphPoint(pair.Value));
        if (result.Values.Distinct().Count() != nodeCount || HasInvalidIntersection(result, orderedEdges))
            throw new InvalidOperationException("Canonical grid construction produced invalid straight-line geometry.");

        var protectedFaces = ProtectedFaces(nodeCount, orderedEdges, rotation, rank)
            .Select(face => OrientAndNormalize(face, result, rank))
            .OrderBy(face => face.Min(vertex => rank[vertex]))
            .ThenBy(face => string.Join(",", face))
            .Select(face => (IReadOnlyList<int>)new StableList<int>(face))
            .ToArray();
        return new(
            new StableDictionary<int, GraphPoint>(result.OrderBy(pair => pair.Key)),
            new StableList<IReadOnlyList<int>>(protectedFaces)
        );
    }

    private static void Validate(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation,
        IReadOnlyList<int> rank
    )
    {
        if (nodeCount < 0)
            throw new ArgumentOutOfRangeException(nameof(nodeCount), nodeCount, "Node count cannot be negative.");
        ArgumentNullException.ThrowIfNull(edges);
        ArgumentNullException.ThrowIfNull(rotation);
        ArgumentNullException.ThrowIfNull(rank);
        if (rank.Count != nodeCount)
            throw new ArgumentException($"Rank must contain exactly {nodeCount} entries.", nameof(rank));

        var duplicateIds = edges
            .GroupBy(edge => edge.Id)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .OrderBy(id => id)
            .ToArray();
        if (duplicateIds.Length > 0)
            throw new ArgumentException(
                $"Edge ids must be unique. Duplicate ids: {string.Join(", ", duplicateIds)}.",
                nameof(edges)
            );

        var pairs = new HashSet<(int A, int B)>();
        foreach (var edge in edges.OrderBy(edge => edge.Id))
        {
            if ((uint)edge.A >= (uint)nodeCount || (uint)edge.B >= (uint)nodeCount)
                throw new ArgumentOutOfRangeException(
                    nameof(edges),
                    $"Edge {edge.Id} has endpoint ({edge.A}, {edge.B}) outside [0, {nodeCount})."
                );
            if (edge.A == edge.B)
                throw new ArgumentException($"Accepted planar edges cannot contain self-loop {edge.Id}.", nameof(edges));
            if (!pairs.Add((Math.Min(edge.A, edge.B), Math.Max(edge.A, edge.B))))
                throw new ArgumentException("Accepted planar edges must be a simple graph.", nameof(edges));
        }

        var expected = Enumerable
            .Range(0, nodeCount)
            .ToDictionary(
                node => node,
                node => edges.Where(edge => edge.A == node || edge.B == node).Select(edge => edge.Id).OrderBy(id => id).ToArray()
            );
        if (rotation.Count != nodeCount || !Enumerable.Range(0, nodeCount).All(rotation.ContainsKey))
            throw new ArgumentException("Rotation must contain exactly one entry for every node.", nameof(rotation));
        for (int node = 0; node < nodeCount; node++)
        {
            var around = rotation[node] ?? throw new ArgumentException($"Rotation at node {node} is null.", nameof(rotation));
            if (!around.OrderBy(id => id).SequenceEqual(expected[node]) || around.Distinct().Count() != around.Count)
                throw new ArgumentException(
                    $"Rotation at node {node} does not contain every incident edge exactly once.",
                    nameof(rotation)
                );
        }
        if (edges.Count > 0)
            ValidateCellularRotation(nodeCount, edges, rotation);
    }

    private static void ValidateCellularRotation(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation
    )
    {
        var faces = EnumerateFaces(
            Enumerable.Range(0, nodeCount),
            edges.ToDictionary(edge => edge.Id),
            rotation.ToDictionary(pair => pair.Key, pair => pair.Value.ToList())
        );
        var components = ConnectedComponents(nodeCount, edges, Enumerable.Range(0, nodeCount).ToArray());
        int isolates = components.Count(component =>
            component.Length == 1 && !edges.Any(edge => edge.A == component[0] || edge.B == component[0])
        );
        if (nodeCount - edges.Count + faces.Count != (2 * components.Count) - isolates)
            throw new ArgumentException("Rotation is not a cellular planar embedding.", nameof(rotation));
    }

    private static IReadOnlyList<int> Triangulate(MutableEmbedding embedding, IReadOnlyList<int> rank)
    {
        var counted = new HashSet<(int From, int To)>();
        var faces = new List<List<int>>();
        foreach (int vertex in embedding.Vertices.OrderBy(vertex => rank[vertex]).ThenBy(vertex => vertex))
        {
            foreach (int neighbor in embedding.Rotation[vertex].ToArray())
            {
                var face = MakeBiconnectedFace(embedding, vertex, neighbor, counted);
                if (face.Count > 0)
                    faces.Add(face);
            }
        }
        if (faces.Count == 0)
            throw new ArgumentException("Embedding has no edge-bearing face.", nameof(embedding));

        var outer = faces.OrderByDescending(face => face.Count).ThenBy(face => CycleKey(face, rank)).First();
        foreach (var face in faces.OrderBy(face => CycleKey(face, rank)))
            TriangulateFace(embedding, face[0], face[1]);
        int v1 = outer[0];
        int v2 = outer[1];
        return [v1, v2, embedding.NextFace(v1, v2).Next];
    }

    private static List<int> MakeBiconnectedFace(
        MutableEmbedding embedding,
        int startingVertex,
        int outgoingVertex,
        HashSet<(int From, int To)> counted
    )
    {
        if (!counted.Add((startingVertex, outgoingVertex)))
            return [];
        int v1 = startingVertex;
        int v2 = outgoingVertex;
        var face = new List<int> { startingVertex };
        var faceSet = new HashSet<int> { startingVertex };
        int v3 = embedding.NextFace(v1, v2).Next;
        int guard = 0;
        while (v2 != startingVertex || v3 != outgoingVertex)
        {
            if (++guard > (embedding.Vertices.Length * 8) + (embedding.EdgeCount * 4))
                throw new ArgumentException("Rotation contains a non-closing articulation face walk.", nameof(embedding));
            if (v1 == v2)
                throw new ArgumentException("Rotation contains an invalid half-edge.", nameof(embedding));
            if (!faceSet.Add(v2))
            {
                embedding.AddChord(v1, v3, v2);
                counted.Add((v2, v3));
                counted.Add((v3, v1));
                v2 = v1;
            }
            else
            {
                face.Add(v2);
            }
            v1 = v2;
            (v2, v3) = embedding.NextFace(v2, v3);
            counted.Add((v1, v2));
        }
        return face;
    }

    private static void TriangulateFace(MutableEmbedding embedding, int first, int second)
    {
        int v1 = first;
        int v2 = second;
        int v3 = embedding.NextFace(v1, v2).Next;
        int v4 = embedding.NextFace(v2, v3).Next;
        int guard = 0;
        while (v1 != v4)
        {
            if (++guard > embedding.Vertices.Length * 4)
                throw new ArgumentException("Face triangulation did not converge.", nameof(embedding));
            if (embedding.HasEdge(v1, v3))
            {
                v1 = v2;
                v2 = v3;
                v3 = v4;
            }
            else
            {
                embedding.AddChord(v1, v3, v2);
                v2 = v3;
                v3 = v4;
            }
            v4 = embedding.NextFace(v2, v3).Next;
        }
    }

    private static CanonicalEntry[] CanonicalOrdering(
        MutableEmbedding embedding,
        IReadOnlyList<int> outerFace,
        IReadOnlyList<int> rank
    )
    {
        int v1 = outerFace[0];
        int v2 = outerFace[1];
        var active = embedding.Vertices.ToHashSet();
        // The face walk starts with the protected base half-edge v1 -> v2.
        // Canonical contours use the other boundary path, from v1 to v2.
        var outer = new List<int>(outerFace.Count) { v1 };
        for (int index = outerFace.Count - 1; index >= 2; index--)
            outer.Add(outerFace[index]);
        outer.Add(v2);
        var ordering = new CanonicalEntry[embedding.Vertices.Length];
        ordering[0] = new(v1, []);
        ordering[1] = new(v2, []);

        for (int k = embedding.Vertices.Length - 1; k >= 2; k--)
        {
            var outerSet = outer.ToHashSet();
            int candidate = outer
                .Where(vertex => vertex != v1 && vertex != v2)
                .Where(vertex => embedding.Rotation[vertex].Count(outerSet.Contains) == 2)
                .OrderBy(vertex => rank[vertex])
                .ThenBy(vertex => vertex)
                .FirstOrDefault(-1);
            if (candidate < 0)
                throw new InvalidOperationException("Triangulated embedding has no canonical-order candidate.");

            int at = outer.IndexOf(candidate);
            int previous = outer[at - 1];
            int next = outer[at + 1];
            var around = embedding.Rotation[candidate].Where(active.Contains).ToList();
            var forward = CyclicBetween(around, previous, next);
            var backward = CyclicBetween(around, next, previous);
            List<int> exposed;
            if (forward.Count == 0)
                exposed = backward.AsEnumerable().Reverse().ToList();
            else if (backward.Count == 0)
                exposed = forward;
            else
                throw new InvalidOperationException("Canonical candidate has chords on both contour sides.");

            var contour = new List<int>(exposed.Count + 2) { previous };
            contour.AddRange(exposed);
            contour.Add(next);
            ordering[k] = new(candidate, contour);
            outer.RemoveAt(at);
            outer.InsertRange(at, exposed);
            active.Remove(candidate);
        }
        return ordering;
    }

    private static Dictionary<int, GridPoint> DrawCanonical(IReadOnlyList<CanonicalEntry> ordering)
    {
        int arraySize = ordering.Max(entry => entry.Vertex) + 1;
        var deltaX = new long[arraySize];
        var y = new long[arraySize];
        var leftChild = Enumerable.Repeat(-1, arraySize).ToArray();
        var rightChild = Enumerable.Repeat(-1, arraySize).ToArray();
        int v1 = ordering[0].Vertex;
        int v2 = ordering[1].Vertex;
        int v3 = ordering[2].Vertex;
        rightChild[v1] = v3;
        deltaX[v2] = 1;
        deltaX[v3] = 1;
        y[v3] = 1;
        rightChild[v3] = v2;

        for (int k = 3; k < ordering.Count; k++)
        {
            int vertex = ordering[k].Vertex;
            var contour = ordering[k].Contour;
            if (contour.Count < 2)
                throw new InvalidOperationException("Canonical insertion has fewer than two contour neighbors.");
            int wp = contour[0];
            int wp1 = contour[1];
            int wq = contour[^1];
            int wq1 = contour[^2];
            bool multipleTriangles = contour.Count > 2;
            deltaX[wp1] = checked(deltaX[wp1] + 1);
            deltaX[wq] = checked(deltaX[wq] + 1);
            long span = 0;
            for (int index = 1; index < contour.Count; index++)
                span = checked(span + deltaX[contour[index]]);
            deltaX[vertex] = checked((-y[wp] + span + y[wq]) / 2);
            y[vertex] = checked((y[wp] + span + y[wq]) / 2);
            deltaX[wq] = checked(span - deltaX[vertex]);
            if (multipleTriangles)
                deltaX[wp1] = checked(deltaX[wp1] - deltaX[vertex]);
            rightChild[wp] = vertex;
            rightChild[vertex] = wq;
            if (multipleTriangles)
            {
                leftChild[vertex] = wp1;
                rightChild[wq1] = -1;
            }
        }

        var positions = new Dictionary<int, GridPoint> { [v1] = new(0, y[v1]) };
        var stack = new Stack<int>();
        stack.Push(v1);
        while (stack.Count > 0)
        {
            int parent = stack.Pop();
            SetChild(leftChild[parent]);
            SetChild(rightChild[parent]);
            void SetChild(int child)
            {
                if (child < 0)
                    return;
                positions[child] = new(checked(positions[parent].X + deltaX[child]), y[child]);
                stack.Push(child);
            }
        }
        if (positions.Count != ordering.Count)
            throw new InvalidOperationException("Canonical shift trees did not reach every vertex.");
        return positions;
    }

    private static IReadOnlyList<IReadOnlyList<int>> ProtectedFaces(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation,
        IReadOnlyList<int> rank
    )
    {
        var result = new List<int[]>();
        foreach (var block in FindBlocks(nodeCount, edges, rank).Where(block => block.Edges.Length >= 3))
        {
            var ids = block.Edges.Select(edge => edge.Id).ToHashSet();
            var blockRotation = block.Vertices.ToDictionary(
                vertex => vertex,
                vertex => rotation[vertex].Where(ids.Contains).ToList()
            );
            foreach (var face in EnumerateFaces(block.Vertices, block.Edges.ToDictionary(edge => edge.Id), blockRotation))
            {
                if (face.Vertices.Count < 3 || face.Vertices.Count != face.Vertices.Distinct().Count())
                    throw new ArgumentException("Biconnected block has a repeated face vertex.", nameof(rotation));
                result.Add(CanonicalUndirectedCycle(face.Vertices, rank));
            }
        }
        return result.Distinct(CycleComparer.Instance).OrderBy(face => CycleKey(face, rank)).Cast<IReadOnlyList<int>>().ToArray();
    }

    private static IReadOnlyList<EdgeBlock> FindBlocks(int nodeCount, IReadOnlyList<PlanarEdge> edges, IReadOnlyList<int> rank)
    {
        var adjacency = Enumerable.Range(0, nodeCount).Select(_ => new List<int>()).ToArray();
        for (int edge = 0; edge < edges.Count; edge++)
        {
            adjacency[edges[edge].A].Add(edge);
            adjacency[edges[edge].B].Add(edge);
        }
        for (int node = 0; node < nodeCount; node++)
            adjacency[node]
                .Sort(
                    (left, right) =>
                    {
                        int compared = CompareVertex(Other(edges[left], node), Other(edges[right], node), rank);
                        return compared != 0 ? compared : edges[left].Id.CompareTo(edges[right].Id);
                    }
                );

        int time = 0;
        var discovery = Enumerable.Repeat(-1, nodeCount).ToArray();
        var low = new int[nodeCount];
        var stack = new Stack<int>();
        var found = new List<PlanarEdge[]>();
        foreach (int root in Enumerable.Range(0, nodeCount).OrderBy(node => rank[node]).ThenBy(node => node))
            if (discovery[root] < 0 && adjacency[root].Count > 0)
                Visit(root, -1);

        return found
            .Select(block => new EdgeBlock(
                block,
                block
                    .SelectMany(edge => new[] { edge.A, edge.B })
                    .Distinct()
                    .OrderBy(vertex => rank[vertex])
                    .ThenBy(vertex => vertex)
                    .ToArray()
            ))
            .OrderBy(block => block.Vertices.Min(vertex => rank[vertex]))
            .ThenBy(block => block.Edges.Min(edge => edge.Id))
            .ToArray();

        void Visit(int node, int parentEdge)
        {
            discovery[node] = low[node] = time++;
            foreach (int edgeIndex in adjacency[node])
            {
                if (edgeIndex == parentEdge)
                    continue;
                int next = Other(edges[edgeIndex], node);
                if (discovery[next] < 0)
                {
                    stack.Push(edgeIndex);
                    Visit(next, edgeIndex);
                    low[node] = Math.Min(low[node], low[next]);
                    if (low[next] >= discovery[node])
                        found.Add(PopThrough(edgeIndex));
                }
                else if (discovery[next] < discovery[node])
                {
                    stack.Push(edgeIndex);
                    low[node] = Math.Min(low[node], discovery[next]);
                }
            }
        }

        PlanarEdge[] PopThrough(int stop)
        {
            var block = new List<PlanarEdge>();
            int edgeIndex;
            do
            {
                edgeIndex = stack.Pop();
                block.Add(edges[edgeIndex]);
            } while (edgeIndex != stop);
            return block.OrderBy(edge => edge.Id).ToArray();
        }
    }

    private static IReadOnlyList<FaceWalk> EnumerateFaces(
        IEnumerable<int> vertices,
        IReadOnlyDictionary<int, PlanarEdge> edges,
        IReadOnlyDictionary<int, List<int>> rotation
    )
    {
        var visited = new HashSet<(int Vertex, int Edge)>();
        var faces = new List<FaceWalk>();
        foreach (int startVertex in vertices.OrderBy(vertex => vertex))
        {
            foreach (int startEdge in rotation[startVertex])
            {
                if (!visited.Add((startVertex, startEdge)))
                    continue;
                var faceVertices = new List<int>();
                var faceEdges = new List<int>();
                int vertex = startVertex;
                int edgeId = startEdge;
                do
                {
                    faceVertices.Add(vertex);
                    faceEdges.Add(edgeId);
                    int next = Other(edges[edgeId], vertex);
                    var around = rotation[next];
                    int incoming = around.IndexOf(edgeId);
                    if (incoming < 0)
                        throw new ArgumentException("Rotation refers to an edge at the wrong endpoint.", nameof(rotation));
                    vertex = next;
                    edgeId = around[(incoming + 1) % around.Count];
                    if (!visited.Add((vertex, edgeId)) && (vertex != startVertex || edgeId != startEdge))
                        throw new ArgumentException("Rotation closes a face walk at the wrong half-edge.", nameof(rotation));
                } while (vertex != startVertex || edgeId != startEdge);
                faces.Add(new(faceVertices, faceEdges));
            }
        }
        return faces;
    }

    private static IReadOnlyList<int[]> ConnectedComponents(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyList<int> rank
    )
    {
        var adjacency = Enumerable.Range(0, nodeCount).Select(_ => new List<int>()).ToArray();
        foreach (var edge in edges)
        {
            adjacency[edge.A].Add(edge.B);
            adjacency[edge.B].Add(edge.A);
        }
        var seen = new bool[nodeCount];
        var result = new List<int[]>();
        foreach (int root in Enumerable.Range(0, nodeCount).OrderBy(node => rank[node]).ThenBy(node => node))
        {
            if (seen[root])
                continue;
            var component = new List<int>();
            var stack = new Stack<int>();
            stack.Push(root);
            seen[root] = true;
            while (stack.Count > 0)
            {
                int node = stack.Pop();
                component.Add(node);
                foreach (int next in adjacency[node].OrderByDescending(vertex => rank[vertex]).ThenByDescending(vertex => vertex))
                {
                    if (seen[next])
                        continue;
                    seen[next] = true;
                    stack.Push(next);
                }
            }
            result.Add(component.OrderBy(node => rank[node]).ThenBy(node => node).ToArray());
        }
        return result;
    }

    private static bool RotationMatches(
        IReadOnlyDictionary<int, GridPoint> positions,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation,
        IEnumerable<int> vertices
    )
    {
        var byId = edges.ToDictionary(edge => edge.Id);
        var available = byId.Keys.ToHashSet();
        foreach (int vertex in vertices)
        {
            var expected = rotation[vertex].Where(available.Contains).ToArray();
            if (expected.Length < 3)
                continue;
            var actual = expected.OrderBy(edgeId => edgeId, Comparer<int>.Create(CompareRays)).ToArray();
            if (!CyclicEqual(expected, actual))
                return false;

            int CompareRays(int leftEdge, int rightEdge)
            {
                var at = positions[vertex];
                var left = positions[Other(byId[leftEdge], vertex)];
                var right = positions[Other(byId[rightEdge], vertex)];
                long leftX = left.X - at.X;
                long leftY = left.Y - at.Y;
                long rightX = right.X - at.X;
                long rightY = right.Y - at.Y;
                int half = HalfPlane(leftX, leftY).CompareTo(HalfPlane(rightX, rightY));
                if (half != 0)
                    return half;
                Int128 cross = ((Int128)leftX * rightY) - ((Int128)leftY * rightX);
                return cross != 0 ? (cross > 0 ? -1 : 1) : leftEdge.CompareTo(rightEdge);
            }
        }
        return true;
    }

    private static bool HasInvalidIntersection(IReadOnlyDictionary<int, GraphPoint> positions, IReadOnlyList<PlanarEdge> edges)
    {
        for (int first = 0; first < edges.Count; first++)
        {
            for (int second = first + 1; second < edges.Count; second++)
            {
                var a = edges[first];
                var b = edges[second];
                bool shared = a.A == b.A || a.A == b.B || a.B == b.A || a.B == b.B;
                var kind = GraphGeometry.IntersectSegments(positions[a.A], positions[a.B], positions[b.A], positions[b.B]);
                if (
                    (!shared && kind != SegmentIntersectionKind.None)
                    || (shared && kind != SegmentIntersectionKind.SharedEndpoint)
                )
                    return true;
            }
        }
        return false;
    }

    private static IReadOnlyList<int> OrientAndNormalize(
        IReadOnlyList<int> face,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<int> rank
    )
    {
        var result = face.ToList();
        double area = 0;
        for (int index = 0; index < result.Count; index++)
        {
            var a = positions[result[index]];
            var b = positions[result[(index + 1) % result.Count]];
            area += ((double)a.X * b.Y) - ((double)a.Y * b.X);
        }
        if (area == 0)
            throw new InvalidOperationException("Protected face collapsed in the canonical grid drawing.");
        if (area < 0)
            result.Reverse();
        int start = Enumerable
            .Range(0, result.Count)
            .OrderBy(index => rank[result[index]])
            .ThenBy(index => result[index])
            .First();
        return result.Skip(start).Concat(result.Take(start)).ToArray();
    }

    private static GraphPoint ToGraphPoint(GridPoint point)
    {
        const long MaxExactFloatInteger = 16_777_216;
        if (Math.Abs(point.X) > MaxExactFloatInteger || Math.Abs(point.Y) > MaxExactFloatInteger)
            throw new OverflowException("Canonical grid coordinate exceeds exact GraphPoint integer range.");
        return new GraphPoint((float)point.X, (float)point.Y);
    }

    private static List<int> CyclicBetween(IReadOnlyList<int> values, int first, int last)
    {
        int at = -1;
        for (int index = 0; index < values.Count; index++)
            if (values[index] == first)
            {
                at = index;
                break;
            }
        if (at < 0)
            throw new InvalidOperationException("Canonical contour endpoint is absent from the rotation.");
        var result = new List<int>();
        for (int step = 1; step < values.Count; step++)
        {
            int value = values[(at + step) % values.Count];
            if (value == last)
                return result;
            result.Add(value);
        }
        throw new InvalidOperationException("Canonical contour did not reach its second endpoint.");
    }

    private static bool CyclicEqual(IReadOnlyList<int> first, IReadOnlyList<int> second)
    {
        if (first.Count != second.Count)
            return false;
        for (int offset = 0; offset < first.Count; offset++)
        {
            bool equal = true;
            for (int index = 0; index < first.Count; index++)
                if (first[index] != second[(index + offset) % second.Count])
                {
                    equal = false;
                    break;
                }
            if (equal)
                return true;
        }
        return false;
    }

    private static int[] CanonicalUndirectedCycle(IReadOnlyList<int> face, IReadOnlyList<int> rank)
    {
        var forward = CanonicalDirected(face, rank);
        var reverse = CanonicalDirected(face.Reverse().ToArray(), rank);
        return CompareSequences(forward, reverse, rank) <= 0 ? forward : reverse;
    }

    private static int[] CanonicalDirected(IReadOnlyList<int> face, IReadOnlyList<int> rank)
    {
        int start = Enumerable.Range(0, face.Count).OrderBy(index => rank[face[index]]).ThenBy(index => face[index]).First();
        return face.Skip(start).Concat(face.Take(start)).ToArray();
    }

    private static int CompareSequences(IReadOnlyList<int> first, IReadOnlyList<int> second, IReadOnlyList<int> rank)
    {
        for (int index = 0; index < first.Count; index++)
        {
            int compared = CompareVertex(first[index], second[index], rank);
            if (compared != 0)
                return compared;
        }
        return 0;
    }

    private static int CompareVertex(int first, int second, IReadOnlyList<int> rank)
    {
        int compared = rank[first].CompareTo(rank[second]);
        return compared != 0 ? compared : first.CompareTo(second);
    }

    private static string CycleKey(IReadOnlyList<int> face, IReadOnlyList<int> rank) =>
        string.Join(",", CanonicalUndirectedCycle(face, rank).Select(vertex => $"{rank[vertex]}:{vertex}"));

    private static int HalfPlane(long x, long y) => y > 0 || (y == 0 && x >= 0) ? 0 : 1;

    private static int Other(PlanarEdge edge, int vertex) => edge.A == vertex ? edge.B : edge.A;

    private sealed class MutableEmbedding
    {
        private readonly HashSet<(int A, int B)> _edges;

        private MutableEmbedding(int[] vertices, Dictionary<int, List<int>> rotation, HashSet<(int A, int B)> edges)
        {
            Vertices = vertices;
            Rotation = rotation;
            _edges = edges;
        }

        public int[] Vertices { get; }
        public Dictionary<int, List<int>> Rotation { get; }
        public int EdgeCount => _edges.Count;

        public static MutableEmbedding From(
            IReadOnlyList<int> vertices,
            IReadOnlyList<PlanarEdge> edges,
            IReadOnlyDictionary<int, PlanarEdge> edgeById,
            IReadOnlyDictionary<int, IReadOnlyList<int>> sourceRotation
        )
        {
            var ids = edges.Select(edge => edge.Id).ToHashSet();
            var rotation = vertices.ToDictionary(
                vertex => vertex,
                vertex => sourceRotation[vertex].Where(ids.Contains).Select(edgeId => Other(edgeById[edgeId], vertex)).ToList()
            );
            var pairs = edges.Select(edge => (Math.Min(edge.A, edge.B), Math.Max(edge.A, edge.B))).ToHashSet();
            return new MutableEmbedding(vertices.ToArray(), rotation, pairs);
        }

        public bool HasEdge(int first, int second) => _edges.Contains((Math.Min(first, second), Math.Max(first, second)));

        public (int Previous, int Next) NextFace(int previous, int current)
        {
            var around = Rotation[current];
            int at = around.IndexOf(previous);
            if (at < 0)
                throw new ArgumentException("Embedding half-edge is absent from its endpoint rotation.");
            return (current, around[(at + 1) % around.Count]);
        }

        public void AddChord(int first, int second, int between)
        {
            if (first == second || HasEdge(first, second))
                throw new ArgumentException("Virtual chord would not preserve a simple planar embedding.");
            int atFirst = Rotation[first].IndexOf(between);
            int atSecond = Rotation[second].IndexOf(between);
            if (atFirst < 0 || atSecond < 0)
                throw new ArgumentException("Virtual chord endpoints do not share the expected face corner.");
            Rotation[first].Insert(atFirst, second);
            Rotation[second].Insert(atSecond + 1, first);
            _edges.Add((Math.Min(first, second), Math.Max(first, second)));
        }
    }

    private sealed record EdgeBlock(PlanarEdge[] Edges, int[] Vertices);

    private sealed record FaceWalk(List<int> Vertices, List<int> Edges);

    private sealed record CanonicalEntry(int Vertex, List<int> Contour);

    private readonly record struct GridPoint(long X, long Y);

    private sealed class CycleComparer : IEqualityComparer<int[]>
    {
        public static CycleComparer Instance { get; } = new();

        public bool Equals(int[]? first, int[]? second) => first is not null && second is not null && first.SequenceEqual(second);

        public int GetHashCode(int[] values)
        {
            var hash = new HashCode();
            foreach (int value in values)
                hash.Add(value);
            return hash.ToHashCode();
        }
    }

    private sealed class StableList<T>(IEnumerable<T> values) : IReadOnlyList<T>
    {
        private readonly T[] _values = values.ToArray();
        public int Count => _values.Length;
        public T this[int index] => _values[index];

        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_values).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _values.GetEnumerator();

        public override bool Equals(object? obj) => obj is IReadOnlyList<T> other && _values.SequenceEqual(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var value in _values)
                hash.Add(value);
            return hash.ToHashCode();
        }
    }

    private sealed class StableDictionary<TKey, TValue>(IEnumerable<KeyValuePair<TKey, TValue>> values)
        : IReadOnlyDictionary<TKey, TValue>
        where TKey : notnull
    {
        private readonly KeyValuePair<TKey, TValue>[] _ordered = values.ToArray();
        private readonly Dictionary<TKey, TValue> _values = values.ToDictionary(pair => pair.Key, pair => pair.Value);
        public int Count => _values.Count;
        public IEnumerable<TKey> Keys => _ordered.Select(pair => pair.Key);
        public IEnumerable<TValue> Values => _ordered.Select(pair => pair.Value);
        public TValue this[TKey key] => _values[key];

        public bool ContainsKey(TKey key) => _values.ContainsKey(key);

        public bool TryGetValue(TKey key, out TValue value) => _values.TryGetValue(key, out value!);

        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() =>
            ((IEnumerable<KeyValuePair<TKey, TValue>>)_ordered).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _ordered.GetEnumerator();

        public override bool Equals(object? obj) => obj is IReadOnlyDictionary<TKey, TValue> other && this.SequenceEqual(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var pair in _ordered)
                hash.Add(pair);
            return hash.ToHashCode();
        }
    }
}
