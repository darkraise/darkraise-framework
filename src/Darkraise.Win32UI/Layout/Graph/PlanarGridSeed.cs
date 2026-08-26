namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

internal sealed record PlanarSeedResult(
    IReadOnlyDictionary<int, GraphPoint> Positions,
    IReadOnlyList<IReadOnlyList<int>> ProtectedFaces);

/// <summary>
/// Builds a deterministic straight-line grid drawing from an accepted combinatorial embedding.
/// Biconnected blocks are augmented only in topology; virtual face vertices and edges never
/// escape into the result.
/// </summary>
internal static class PlanarGridSeed
{
    public static PlanarSeedResult Place(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation,
        IReadOnlyList<int> rank)
    {
        Validate(nodeCount, edges, rotation, rank);
        if (nodeCount == 0)
            return new PlanarSeedResult(new StableDictionary<int, GraphPoint>([]), new StableList<IReadOnlyList<int>>([]));

        var orderedEdges = edges
            .Select(edge => edge.A < edge.B ? edge : edge with { A = edge.B, B = edge.A })
            .OrderBy(edge => edge.Id)
            .ToArray();
        var blocks = FindBlocks(nodeCount, orderedEdges, rank);
        var blockDrawings = blocks
            .Select((block, index) => DrawBlock(index, block, rotation, rank))
            .ToArray();

        var components = ConnectedComponents(nodeCount, orderedEdges, rank);
        var placed = new Dictionary<int, DoublePoint>();
        var edgeById = orderedEdges.ToDictionary(edge => edge.Id);
        var protectedFaces = new List<IReadOnlyList<int>>();
        double componentX = 0;

        foreach (var component in components)
        {
            var componentSet = component.ToHashSet();
            var componentBlocks = blockDrawings
                .Where(block => block.Vertices.Any(componentSet.Contains))
                .OrderBy(block => block.MinimumRank)
                .ThenBy(block => block.Id)
                .ToArray();
            var componentPositions = new Dictionary<int, DoublePoint>();
            var componentEdges = new HashSet<int>();

            if (componentBlocks.Length == 0)
            {
                componentPositions.Add(component[0], new DoublePoint(0, 0));
            }
            else
            {
                var remaining = componentBlocks.ToDictionary(block => block.Id);
                var root = componentBlocks[0];
                AddRoot(root, componentPositions, componentEdges, edgeById, rotation);
                remaining.Remove(root.Id);

                while (remaining.Count > 0)
                {
                    var next = remaining.Values
                        .Select(block => (Block: block, Anchor: block.Vertices
                            .Where(componentPositions.ContainsKey)
                            .OrderBy(vertex => rank[vertex])
                            .ThenBy(vertex => vertex)
                            .FirstOrDefault(-1)))
                        .Where(candidate => candidate.Anchor >= 0)
                        .OrderBy(candidate => candidate.Block.MinimumRank)
                        .ThenBy(candidate => candidate.Block.Id)
                        .FirstOrDefault();
                    if (next.Block is null)
                        throw new ArgumentException("The block-cut forest is inconsistent with the supplied rotation.", nameof(rotation));

                    AddAttached(
                        next.Block,
                        next.Anchor,
                        componentPositions,
                        componentEdges,
                        edgeById,
                        rotation,
                        rank);
                    remaining.Remove(next.Block.Id);
                }
            }

            NormalizeAndPack(componentPositions, ref componentX, placed);
            foreach (var block in componentBlocks)
                protectedFaces.AddRange(block.ProtectedFaces);
        }

        var grid = Quantize(placed, orderedEdges, rotation);
        var orientedFaces = protectedFaces
            .Select(face => OrientAndNormalize(face, grid, rank))
            .OrderBy(face => face.Min(vertex => rank[vertex]))
            .ThenBy(face => string.Join(",", face))
            .ToArray();

        return new PlanarSeedResult(
            new StableDictionary<int, GraphPoint>(grid.OrderBy(pair => pair.Key)),
            new StableList<IReadOnlyList<int>>(orientedFaces.Select(face =>
                (IReadOnlyList<int>)new StableList<int>(face))));
    }

    private static void Validate(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation,
        IReadOnlyList<int> rank)
    {
        if (nodeCount < 0)
            throw new ArgumentOutOfRangeException(nameof(nodeCount), nodeCount, "Node count cannot be negative.");
        ArgumentNullException.ThrowIfNull(edges);
        ArgumentNullException.ThrowIfNull(rotation);
        ArgumentNullException.ThrowIfNull(rank);
        if (rank.Count != nodeCount)
            throw new ArgumentException($"Rank must contain exactly {nodeCount} entries.", nameof(rank));

        var duplicateIds = edges.GroupBy(edge => edge.Id).Where(group => group.Count() > 1)
            .Select(group => group.Key).OrderBy(id => id).ToArray();
        if (duplicateIds.Length > 0)
            throw new ArgumentException($"Edge ids must be unique. Duplicate ids: {string.Join(", ", duplicateIds)}.", nameof(edges));

        var pairs = new HashSet<(int A, int B)>();
        foreach (var edge in edges.OrderBy(edge => edge.Id))
        {
            if ((uint)edge.A >= (uint)nodeCount || (uint)edge.B >= (uint)nodeCount)
                throw new ArgumentOutOfRangeException(nameof(edges),
                    $"Edge {edge.Id} has endpoint ({edge.A}, {edge.B}) outside [0, {nodeCount}).");
            if (edge.A == edge.B)
                throw new ArgumentException($"Accepted planar edges cannot contain self-loop {edge.Id}.", nameof(edges));
            if (!pairs.Add((Math.Min(edge.A, edge.B), Math.Max(edge.A, edge.B))))
                throw new ArgumentException("Accepted planar edges must be a simple graph.", nameof(edges));
        }

        var expected = Enumerable.Range(0, nodeCount).ToDictionary(
            node => node,
            node => edges.Where(edge => edge.A == node || edge.B == node).Select(edge => edge.Id).OrderBy(id => id).ToArray());
        if (rotation.Count != nodeCount || !Enumerable.Range(0, nodeCount).All(rotation.ContainsKey))
            throw new ArgumentException("Rotation must contain exactly one entry for every node.", nameof(rotation));
        for (int node = 0; node < nodeCount; node++)
        {
            var around = rotation[node] ?? throw new ArgumentException($"Rotation at node {node} is null.", nameof(rotation));
            if (!around.OrderBy(id => id).SequenceEqual(expected[node]) || around.Distinct().Count() != around.Count)
                throw new ArgumentException($"Rotation at node {node} does not contain every incident edge exactly once.", nameof(rotation));
        }
    }

    private static IReadOnlyList<EdgeBlock> FindBlocks(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyList<int> rank)
    {
        var adjacency = Enumerable.Range(0, nodeCount).Select(_ => new List<int>()).ToArray();
        for (int edge = 0; edge < edges.Count; edge++)
        {
            adjacency[edges[edge].A].Add(edge);
            adjacency[edges[edge].B].Add(edge);
        }
        for (int node = 0; node < nodeCount; node++)
            adjacency[node].Sort((left, right) =>
            {
                int leftOther = Other(edges[left], node);
                int rightOther = Other(edges[right], node);
                int byRank = rank[leftOther].CompareTo(rank[rightOther]);
                if (byRank != 0)
                    return byRank;
                int byNode = leftOther.CompareTo(rightOther);
                return byNode != 0 ? byNode : edges[left].Id.CompareTo(edges[right].Id);
            });

        int time = 0;
        var discovery = Enumerable.Repeat(-1, nodeCount).ToArray();
        var low = new int[nodeCount];
        var stack = new Stack<int>();
        var found = new List<PlanarEdge[]>();
        foreach (int root in Enumerable.Range(0, nodeCount).OrderBy(node => rank[node]).ThenBy(node => node))
        {
            if (discovery[root] >= 0 || adjacency[root].Count == 0)
                continue;
            Visit(root, -1);
            if (stack.Count > 0)
                found.Add(PopThrough(stack.Last()));
        }

        return found
            .Select(block => new EdgeBlock(
                block,
                block.SelectMany(edge => new[] { edge.A, edge.B }).Distinct()
                    .OrderBy(vertex => rank[vertex]).ThenBy(vertex => vertex).ToArray()))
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
            }
            while (edgeIndex != stop);
            return block.OrderBy(edge => edge.Id).ToArray();
        }
    }

    private static BlockDrawing DrawBlock(
        int id,
        EdgeBlock block,
        IReadOnlyDictionary<int, IReadOnlyList<int>> sourceRotation,
        IReadOnlyList<int> rank,
        int? preferredOuterVertex = null)
    {
        if (block.Edges.Length == 1)
        {
            int first = CompareVertex(block.Edges[0].A, block.Edges[0].B, rank) <= 0
                ? block.Edges[0].A : block.Edges[0].B;
            int second = Other(block.Edges[0], first);
            return new BlockDrawing(
                id,
                block.Vertices,
                block.Edges,
                new Dictionary<int, DoublePoint>
                {
                    [first] = new(0, 0),
                    [second] = new(1, 0),
                },
                new Dictionary<int, DoublePoint>
                {
                    [first] = new(0, 0),
                    [second] = new(1, 0),
                },
                [first, second],
                [],
                block.Vertices.Min(vertex => rank[vertex]));
        }

        var realById = block.Edges.ToDictionary(edge => edge.Id, edge => new AugEdge(edge.Id, edge.A, edge.B));
        var blockIds = realById.Keys.ToHashSet();
        var localRotation = block.Vertices.ToDictionary(
            vertex => vertex,
            vertex => sourceRotation[vertex].Where(blockIds.Contains).ToList());
        var realFaces = EnumerateFaces(block.Vertices, realById, localRotation);
        if (realFaces.Any(face => face.Vertices.Count != face.Vertices.Distinct().Count()))
            throw new ArgumentException("A biconnected block has a repeated vertex on a face walk.", nameof(sourceRotation));

        var augmented = Augment(block, localRotation, realFaces, rank);
        var outer = augmented.Faces
            .OrderBy(face => preferredOuterVertex.HasValue && face.Vertices.Contains(preferredOuterVertex.Value) ? 0 : 1)
            .ThenBy(face => face.Vertices.Min(VertexKey))
            .ThenBy(face => string.Join(",", face.Vertices.Select(vertex =>
                vertex < rank.Count ? $"{rank[vertex]}:{vertex}" : $"~:{vertex}")))
            .First();
        if (preferredOuterVertex.HasValue && !outer.Vertices.Contains(preferredOuterVertex.Value))
            throw new InvalidOperationException("No augmented outer triangle contains the requested articulation.");
        int[] canonicalOrder = CanonicalOrder(augmented, outer.Vertices, rank);
        var positions = BarycentricDraw(augmented, outer.Vertices, canonicalOrder);
        var realPositions = block.Vertices.ToDictionary(vertex => vertex, vertex => positions[vertex]);
        if (!RotationMatches(realPositions, block.Edges, sourceRotation, block.Vertices))
        {
            foreach (int vertex in block.Vertices)
            {
                var point = realPositions[vertex];
                realPositions[vertex] = new DoublePoint(point.Y, point.X);
            }
        }
        if (!RotationMatches(realPositions, block.Edges, sourceRotation, block.Vertices))
            throw new InvalidOperationException("The block drawing did not preserve its combinatorial rotation.");

        var protectedFaces = realFaces
            .Select(face => CanonicalUndirectedCycle(face.Vertices, rank))
            .Distinct(CycleComparer.Instance)
            .Select(face => (IReadOnlyList<int>)face)
            .OrderBy(face => FaceKey(face, rank))
            .ToArray();
        return new BlockDrawing(
            id,
            block.Vertices,
            block.Edges,
            realPositions,
            positions,
            outer.Vertices.ToArray(),
            protectedFaces,
            block.Vertices.Min(vertex => rank[vertex]));

        int VertexKey(int vertex) => vertex < rank.Count ? rank[vertex] : int.MaxValue;
    }

    private static AugmentedBlock Augment(
        EdgeBlock block,
        Dictionary<int, List<int>> localRotation,
        IReadOnlyList<FaceWalk> realFaces,
        IReadOnlyList<int> rank)
    {
        var edges = block.Edges.Select(edge => new AugEdge(edge.Id, edge.A, edge.B)).ToList();
        var byId = edges.ToDictionary(edge => edge.Id);
        var rotation = localRotation.ToDictionary(pair => pair.Key, pair => pair.Value.ToList());
        int nextVertex = rank.Count;
        int nextEdge = edges.Count == 0 ? 0 : Math.Max(0, edges.Max(edge => edge.Id) + 1);

        foreach (var face in realFaces.Where(face => face.Vertices.Count > 3)
                     .OrderBy(face => FaceKey(face.Vertices, rank)))
        {
            int hub = nextVertex++;
            rotation.Add(hub, []);
            var spokes = new int[face.Vertices.Count];
            for (int index = 0; index < face.Vertices.Count; index++)
            {
                int edgeId = nextEdge++;
                spokes[index] = edgeId;
                var edge = new AugEdge(edgeId, face.Vertices[index], hub);
                edges.Add(edge);
                byId.Add(edgeId, edge);
            }

            for (int index = 0; index < face.Vertices.Count; index++)
            {
                int vertex = face.Vertices[index];
                int incoming = face.Edges[(index - 1 + face.Edges.Count) % face.Edges.Count];
                int at = rotation[vertex].IndexOf(incoming);
                rotation[vertex].Insert(at + 1, spokes[index]);
            }
            for (int index = face.Vertices.Count - 1; index >= 0; index--)
                rotation[hub].Add(spokes[index]);
        }

        var vertices = Enumerable.Range(0, nextVertex).Where(rotation.ContainsKey).ToArray();
        var faces = EnumerateFaces(vertices, byId, rotation);
        if (faces.Any(face => face.Vertices.Count != 3))
            throw new InvalidOperationException("Virtual augmentation did not triangulate every block face.");
        return new AugmentedBlock(vertices, edges, rotation, faces);
    }

    private static int[] CanonicalOrder(
        AugmentedBlock block,
        IReadOnlyList<int> outerFace,
        IReadOnlyList<int> rank)
    {
        int v1 = outerFace[0];
        int v2 = outerFace[1];
        var active = block.Vertices.ToHashSet();
        var outer = outerFace.ToList();
        var removed = new List<int>();
        var neighborByEdge = block.Edges.ToDictionary(edge => edge.Id);
        var adjacency = block.Vertices.ToDictionary(vertex => vertex, _ => new HashSet<int>());
        foreach (var edge in block.Edges)
        {
            adjacency[edge.A].Add(edge.B);
            adjacency[edge.B].Add(edge.A);
        }

        while (active.Count > 2)
        {
            var outerSet = outer.ToHashSet();
            int candidate = outer
                .Where(vertex => vertex != v1 && vertex != v2)
                .Where(vertex => adjacency[vertex].Count(outerSet.Contains) == 2)
                .OrderBy(vertex => vertex < rank.Count ? rank[vertex] : int.MaxValue)
                .ThenBy(vertex => vertex)
                .FirstOrDefault(-1);
            if (candidate < 0)
                throw new InvalidOperationException("Triangulated block has no canonical-order candidate.");

            int atOuter = outer.IndexOf(candidate);
            int previous = outer[(atOuter - 1 + outer.Count) % outer.Count];
            int next = outer[(atOuter + 1) % outer.Count];
            var around = block.Rotation[candidate]
                .Select(edgeId => Other(neighborByEdge[edgeId], candidate))
                .Where(active.Contains)
                .ToList();
            var forward = CyclicBetween(around, previous, next);
            var backward = CyclicBetween(around, next, previous);
            List<int> exposed;
            if (forward.Count == 0)
                exposed = backward.AsEnumerable().Reverse().ToList();
            else if (backward.Count == 0)
                exposed = forward;
            else
                exposed = forward.Count > backward.Count ? forward : backward.AsEnumerable().Reverse().ToList();

            outer.RemoveAt(atOuter);
            outer.InsertRange(atOuter, exposed);
            active.Remove(candidate);
            removed.Add(candidate);
        }

        removed.Reverse();
        return new[] { v1, v2 }.Concat(removed).ToArray();
    }

    private static Dictionary<int, DoublePoint> BarycentricDraw(
        AugmentedBlock block,
        IReadOnlyList<int> outer,
        IReadOnlyList<int> canonicalOrder)
    {
        int[] boundary = [outer[0], outer[1], outer[2]];
        var boundarySet = boundary.ToHashSet();
        var interior = canonicalOrder.Where(vertex => !boundarySet.Contains(vertex)).ToArray();
        var adjacency = block.Vertices.ToDictionary(vertex => vertex, _ => new List<int>());
        foreach (var edge in block.Edges)
        {
            adjacency[edge.A].Add(edge.B);
            adjacency[edge.B].Add(edge.A);
        }

        var positions = new Dictionary<int, DoublePoint>
        {
            [boundary[0]] = new(0, 0),
            [boundary[1]] = new(1, 0),
            [boundary[2]] = new(0, 1),
        };
        if (interior.Length == 0)
            return positions;

        var index = interior.Select((vertex, at) => (vertex, at)).ToDictionary(item => item.vertex, item => item.at);
        int count = interior.Length;
        var bx = new double[count];
        var by = new double[count];
        for (int row = 0; row < count; row++)
        {
            int vertex = interior[row];
            foreach (int neighbor in adjacency[vertex])
            {
                if (!index.ContainsKey(neighbor))
                {
                    bx[row] += positions[neighbor].X;
                    by[row] += positions[neighbor].Y;
                }
            }
        }

        double[] x;
        double[] y;
        if (count <= 96)
        {
            var matrix = new double[count, count];
            for (int row = 0; row < count; row++)
            {
                int vertex = interior[row];
                matrix[row, row] = adjacency[vertex].Count;
                foreach (int neighbor in adjacency[vertex])
                    if (index.TryGetValue(neighbor, out int column))
                        matrix[row, column] -= 1;
            }
            x = SolveDense(matrix, bx);
            y = SolveDense(matrix, by);
        }
        else
        {
            x = SolveSparse(interior, index, adjacency, bx);
            y = SolveSparse(interior, index, adjacency, by);
        }
        for (int row = 0; row < count; row++)
            positions[interior[row]] = new DoublePoint(x[row], y[row]);
        return positions;
    }

    private static double[] SolveDense(double[,] matrix, double[] right)
    {
        int count = right.Length;
        var a = (double[,])matrix.Clone();
        var b = (double[])right.Clone();
        for (int pivot = 0; pivot < count; pivot++)
        {
            int best = pivot;
            for (int row = pivot + 1; row < count; row++)
                if (Math.Abs(a[row, pivot]) > Math.Abs(a[best, pivot]))
                    best = row;
            if (Math.Abs(a[best, pivot]) < 1e-12)
                throw new InvalidOperationException("The augmented block Laplacian is singular.");
            if (best != pivot)
            {
                for (int column = pivot; column < count; column++)
                    (a[pivot, column], a[best, column]) = (a[best, column], a[pivot, column]);
                (b[pivot], b[best]) = (b[best], b[pivot]);
            }

            for (int row = pivot + 1; row < count; row++)
            {
                double factor = a[row, pivot] / a[pivot, pivot];
                if (factor == 0)
                    continue;
                for (int column = pivot; column < count; column++)
                    a[row, column] -= factor * a[pivot, column];
                b[row] -= factor * b[pivot];
            }
        }

        var result = new double[count];
        for (int row = count - 1; row >= 0; row--)
        {
            double value = b[row];
            for (int column = row + 1; column < count; column++)
                value -= a[row, column] * result[column];
            result[row] = value / a[row, row];
        }
        return result;
    }

    private static double[] SolveSparse(
        IReadOnlyList<int> interior,
        IReadOnlyDictionary<int, int> index,
        IReadOnlyDictionary<int, List<int>> adjacency,
        IReadOnlyList<double> right)
    {
        int count = interior.Count;
        var result = new double[count];
        var residual = right.ToArray();
        var direction = residual.ToArray();
        var applied = new double[count];
        double initialSquared = Dot(residual, residual);
        double residualSquared = initialSquared;
        if (initialSquared == 0)
            return result;

        double toleranceSquared = Math.Max(1e-24, initialSquared * 1e-22);
        int iterationLimit = Math.Max(128, count * 8);
        for (int iteration = 0; iteration < iterationLimit; iteration++)
        {
            Apply(direction, applied);
            double denominator = Dot(direction, applied);
            if (denominator <= 1e-24)
                break;
            double alpha = residualSquared / denominator;
            for (int row = 0; row < count; row++)
            {
                result[row] += alpha * direction[row];
                residual[row] -= alpha * applied[row];
            }

            double nextSquared = Dot(residual, residual);
            if (nextSquared <= toleranceSquared)
                return result;
            double beta = nextSquared / residualSquared;
            for (int row = 0; row < count; row++)
                direction[row] = residual[row] + (beta * direction[row]);
            residualSquared = nextSquared;
        }

        throw new InvalidOperationException("The sparse augmented-block solve did not converge deterministically.");

        void Apply(IReadOnlyList<double> input, double[] output)
        {
            for (int row = 0; row < count; row++)
            {
                int vertex = interior[row];
                double value = adjacency[vertex].Count * input[row];
                foreach (int neighbor in adjacency[vertex])
                    if (index.TryGetValue(neighbor, out int column))
                        value -= input[column];
                output[row] = value;
            }
        }

        static double Dot(IReadOnlyList<double> first, IReadOnlyList<double> second)
        {
            double value = 0;
            for (int index = 0; index < first.Count; index++)
                value += first[index] * second[index];
            return value;
        }
    }

    private static void AddRoot(
        BlockDrawing block,
        Dictionary<int, DoublePoint> positions,
        HashSet<int> edgeIds,
        IReadOnlyDictionary<int, PlanarEdge> edgeById,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation)
    {
        foreach (var pair in block.Positions)
            positions.Add(pair.Key, pair.Value);
        foreach (var edge in block.Edges)
            edgeIds.Add(edge.Id);
        if (!RotationMatches(positions, edgeIds.Select(id => edgeById[id]).ToArray(), rotation, block.Vertices))
            throw new InvalidOperationException("Root block rotation changed during placement.");
    }

    private static void AddAttached(
        BlockDrawing block,
        int anchor,
        Dictionary<int, DoublePoint> positions,
        HashSet<int> edgeIds,
        IReadOnlyDictionary<int, PlanarEdge> edgeById,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation,
        IReadOnlyList<int> rank)
    {
        var anchored = DrawBlock(
            block.Id,
            new EdgeBlock(block.Edges, block.Vertices),
            rotation,
            rank,
            anchor);
        var local = AnchorAt(anchored, anchor);
        var origin = positions[anchor];
        double diameter = Math.Max(1, Diameter(positions.Values));
        var existingEdges = edgeIds.Select(id => edgeById[id]).ToArray();
        double clearance = ClearanceAt(anchor, positions, existingEdges, diameter);
        double[] radii =
        [
            clearance / 4, clearance / 8, clearance / 16, clearance / 32,
            diameter / 2, diameter, diameter * 2, diameter * 4,
        ];
        var angularWedges = IncidentWedges(anchor, positions, existingEdges);
        foreach (double radius in radii.Where(value => value > 1e-10).Distinct())
        {
            foreach (var wedge in angularWedges)
            {
                var u = new DoublePoint(Math.Cos(wedge.First) * radius, Math.Sin(wedge.First) * radius);
                var v = new DoublePoint(
                    Math.Cos(wedge.Second) * radius,
                    Math.Sin(wedge.Second) * radius);
                for (int handedness = 0; handedness < 2; handedness++)
                {
                    var firstBasis = handedness == 0 ? u : v;
                    var secondBasis = handedness == 0 ? v : u;
                    var candidate = new Dictionary<int, DoublePoint> { [anchor] = origin };
                    foreach (int vertex in block.Vertices)
                    {
                        if (vertex == anchor)
                            continue;
                        var point = local[vertex];
                        candidate.Add(vertex, origin + (firstBasis * point.X) + (secondBasis * point.Y));
                    }

                    if (IntersectsExisting(candidate, block.Edges, positions, existingEdges))
                        continue;
                    var trial = new Dictionary<int, DoublePoint>(positions);
                    foreach (var pair in candidate)
                        trial[pair.Key] = pair.Value;
                    var trialEdges = existingEdges.Concat(block.Edges).ToArray();
                    var touched = block.Vertices.Where(vertex => positions.ContainsKey(vertex)).Append(anchor).Distinct().ToArray();
                    if (!RotationMatches(trial, trialEdges, rotation, touched))
                        continue;

                    foreach (var pair in candidate)
                        positions[pair.Key] = pair.Value;
                    foreach (var edge in block.Edges)
                        edgeIds.Add(edge.Id);
                    return;
                }
            }
        }

        throw new InvalidOperationException(
            $"Could not place articulation block {block.Id} at body {anchor} without changing the embedding.");
    }

    private static double ClearanceAt(
        int anchor,
        IReadOnlyDictionary<int, DoublePoint> existing,
        IReadOnlyList<PlanarEdge> edges,
        double fallback)
    {
        var point = existing[anchor];
        double clearance = fallback;
        foreach (var edge in edges)
        {
            if (edge.A == anchor || edge.B == anchor)
                continue;
            clearance = Math.Min(clearance, DistanceToSegment(point, existing[edge.A], existing[edge.B]));
        }
        foreach (var pair in existing)
            if (pair.Key != anchor)
                clearance = Math.Min(clearance, Distance(point, pair.Value));
        return clearance;
    }

    private static double DistanceToSegment(DoublePoint point, DoublePoint a, DoublePoint b)
    {
        var delta = b - a;
        double lengthSquared = (delta.X * delta.X) + (delta.Y * delta.Y);
        if (lengthSquared <= 1e-20)
            return Distance(point, a);
        double t = (((point.X - a.X) * delta.X) + ((point.Y - a.Y) * delta.Y)) / lengthSquared;
        t = Math.Clamp(t, 0, 1);
        return Distance(point, a + (delta * t));
    }

    private static IReadOnlyList<(double First, double Second)> IncidentWedges(
        int anchor,
        IReadOnlyDictionary<int, DoublePoint> positions,
        IReadOnlyList<PlanarEdge> edges)
    {
        var angles = edges
            .Where(edge => edge.A == anchor || edge.B == anchor)
            .Select(edge => positions[Other(edge, anchor)] - positions[anchor])
            .Select(ray => NormalizeAngle(Math.Atan2(ray.Y, ray.X)))
            .OrderBy(angle => angle)
            .ToArray();
        if (angles.Length == 0)
            return [(0, Math.PI / 2)];

        var wedges = new List<(double First, double Second)>(angles.Length);
        for (int index = 0; index < angles.Length; index++)
        {
            double firstBoundary = angles[index];
            double secondBoundary = index + 1 < angles.Length ? angles[index + 1] : angles[0] + (2 * Math.PI);
            double gap = secondBoundary - firstBoundary;
            wedges.Add((firstBoundary + (gap / 3), firstBoundary + ((2 * gap) / 3)));
        }
        return wedges;
    }

    private static Dictionary<int, DoublePoint> AnchorAt(
        BlockDrawing block,
        int anchor)
    {
        if (block.Edges.Length == 1)
        {
            int other = Other(block.Edges[0], anchor);
            return new Dictionary<int, DoublePoint> { [anchor] = new(0, 0), [other] = new(1, 0) };
        }

        var outerOthers = block.OuterFace.Where(vertex => vertex != anchor).ToArray();
        if (outerOthers.Length != 2)
            throw new InvalidOperationException("The attached articulation is not a corner of the outer triangle.");
        var source = block.AugmentedPositions;
        var at = source[anchor];
        var first = source[outerOthers[0]] - at;
        var second = source[outerOthers[1]] - at;
        double determinant = (first.X * second.Y) - (first.Y * second.X);
        if (Math.Abs(determinant) < 1e-12)
            throw new InvalidOperationException("The augmented outer triangle collapsed.");

        var result = new Dictionary<int, DoublePoint>();
        foreach (int vertex in block.Vertices)
        {
            var point = source[vertex] - at;
            double x = ((point.X * second.Y) - (point.Y * second.X)) / determinant;
            double y = ((first.X * point.Y) - (first.Y * point.X)) / determinant;
            result.Add(vertex, new DoublePoint(x, y));
        }
        return result;
    }

    private static bool IntersectsExisting(
        IReadOnlyDictionary<int, DoublePoint> candidate,
        IReadOnlyList<PlanarEdge> candidateEdges,
        IReadOnlyDictionary<int, DoublePoint> existing,
        IReadOnlyList<PlanarEdge> existingEdges)
    {
        foreach (int vertex in candidate.Keys)
            if (vertex != candidateEdges[0].A && existing.Any(pair => pair.Key != vertex && Distance(candidate[vertex], pair.Value) < 1e-8))
                return true;

        foreach (var added in candidateEdges)
        {
            foreach (var current in existingEdges)
            {
                bool shared = added.A == current.A || added.A == current.B || added.B == current.A || added.B == current.B;
                Intersection kind = Intersect(candidate[added.A], candidate[added.B], existing[current.A], existing[current.B]);
                if (kind != Intersection.None && !(shared && kind == Intersection.SharedEndpoint))
                    return true;
            }
        }
        return false;
    }

    private static void NormalizeAndPack(
        IReadOnlyDictionary<int, DoublePoint> component,
        ref double componentX,
        Dictionary<int, DoublePoint> destination)
    {
        double minX = component.Values.Min(point => point.X);
        double maxX = component.Values.Max(point => point.X);
        double minY = component.Values.Min(point => point.Y);
        double maxY = component.Values.Max(point => point.Y);
        double scale = 100 / Math.Max(1, Math.Max(maxX - minX, maxY - minY));
        foreach (var pair in component.OrderBy(pair => pair.Key))
            destination.Add(pair.Key, new DoublePoint(
                componentX + ((pair.Value.X - minX) * scale),
                (pair.Value.Y - minY) * scale));
        componentX += ((maxX - minX) * scale) + 25;
    }

    private static Dictionary<int, GraphPoint> Quantize(
        IReadOnlyDictionary<int, DoublePoint> positions,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation)
    {
        double minX = positions.Values.Min(point => point.X);
        double minY = positions.Values.Min(point => point.Y);
        for (double scale = 1024; scale <= 65536; scale *= 4)
        {
            var result = positions.ToDictionary(
                pair => pair.Key,
                pair => new GraphPoint(
                    (float)Math.Round((pair.Value.X - minX) * scale),
                    (float)Math.Round((pair.Value.Y - minY) * scale)));
            if (result.Values.Distinct().Count() != result.Count)
                continue;
            if (HasInvalidIntersection(result, edges))
                continue;
            if (!RotationMatches(result.ToDictionary(pair => pair.Key,
                    pair => new DoublePoint(pair.Value.X, pair.Value.Y)), edges, rotation, result.Keys))
                continue;
            return result;
        }
        throw new InvalidOperationException("The planar seed could not be projected onto a stable integer grid.");
    }

    private static bool HasInvalidIntersection(
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> edges)
    {
        for (int first = 0; first < edges.Count; first++)
        {
            for (int second = first + 1; second < edges.Count; second++)
            {
                var a = edges[first];
                var b = edges[second];
                bool shared = a.A == b.A || a.A == b.B || a.B == b.A || a.B == b.B;
                var kind = GraphGeometry.IntersectSegments(
                    positions[a.A], positions[a.B], positions[b.A], positions[b.B]);
                if (kind != SegmentIntersectionKind.None
                    && !(shared && kind == SegmentIntersectionKind.SharedEndpoint))
                    return true;
            }
        }
        return false;
    }

    private static IReadOnlyList<int> OrientAndNormalize(
        IReadOnlyList<int> face,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<int> rank)
    {
        var result = face.ToList();
        double area = 0;
        for (int index = 0; index < result.Count; index++)
        {
            var a = positions[result[index]];
            var b = positions[result[(index + 1) % result.Count]];
            area += ((double)a.X * b.Y) - ((double)a.Y * b.X);
        }
        if (area < 0)
            result.Reverse();
        int start = Enumerable.Range(0, result.Count)
            .OrderBy(index => rank[result[index]])
            .ThenBy(index => result[index])
            .First();
        return result.Skip(start).Concat(result.Take(start)).ToArray();
    }

    private static IReadOnlyList<int[]> ConnectedComponents(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyList<int> rank)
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
                    if (!seen[next])
                    {
                        seen[next] = true;
                        stack.Push(next);
                    }
            }
            result.Add(component.OrderBy(node => rank[node]).ThenBy(node => node).ToArray());
        }
        return result;
    }

    private static IReadOnlyList<FaceWalk> EnumerateFaces<TEdge>(
        IEnumerable<int> vertices,
        IReadOnlyDictionary<int, TEdge> edges,
        IReadOnlyDictionary<int, List<int>> rotation)
        where TEdge : IUndirectedEdge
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
                }
                while (vertex != startVertex || edgeId != startEdge);
                faces.Add(new FaceWalk(faceVertices, faceEdges));
            }
        }
        return faces;
    }

    private static bool RotationMatches(
        IReadOnlyDictionary<int, DoublePoint> positions,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation,
        IEnumerable<int> vertices)
    {
        var available = edges.Select(edge => edge.Id).ToHashSet();
        var byId = edges.ToDictionary(edge => edge.Id);
        foreach (int vertex in vertices.Distinct())
        {
            var expected = rotation[vertex].Where(available.Contains).ToArray();
            if (expected.Length < 3)
                continue;
            var actual = expected.OrderBy(edgeId =>
            {
                var point = positions[Other(byId[edgeId], vertex)] - positions[vertex];
                return NormalizeAngle(Math.Atan2(point.Y, point.X));
            }).ThenBy(edgeId => edgeId).ToArray();
            if (!CyclicEqual(expected, actual))
                return false;
        }
        return true;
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
                break;
            result.Add(value);
        }
        return result;
    }

    private static int[] CanonicalUndirectedCycle(IReadOnlyList<int> face, IReadOnlyList<int> rank)
    {
        var forward = CanonicalDirected(face, rank);
        var reverse = CanonicalDirected(face.Reverse().ToArray(), rank);
        return CompareSequences(forward, reverse, rank) <= 0 ? forward : reverse;
    }

    private static int[] CanonicalDirected(IReadOnlyList<int> face, IReadOnlyList<int> rank)
    {
        int start = Enumerable.Range(0, face.Count)
            .OrderBy(index => rank[face[index]]).ThenBy(index => face[index]).First();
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

    private static string FaceKey(IReadOnlyList<int> face, IReadOnlyList<int> rank) =>
        string.Join(",", CanonicalUndirectedCycle(face, rank).Select(vertex => $"{rank[vertex]}:{vertex}"));

    private static int Other(PlanarEdge edge, int vertex) => edge.A == vertex ? edge.B : edge.A;
    private static int Other(IUndirectedEdge edge, int vertex) => edge.A == vertex ? edge.B : edge.A;
    private static double NormalizeAngle(double angle) => angle < 0 ? angle + (2 * Math.PI) : angle;
    private static double Distance(DoublePoint first, DoublePoint second) =>
        Math.Sqrt(((first.X - second.X) * (first.X - second.X)) + ((first.Y - second.Y) * (first.Y - second.Y)));
    private static double Diameter(IEnumerable<DoublePoint> points)
    {
        var values = points.ToArray();
        return Math.Max(values.Max(point => point.X) - values.Min(point => point.X),
            values.Max(point => point.Y) - values.Min(point => point.Y));
    }

    private static Intersection Intersect(DoublePoint a, DoublePoint b, DoublePoint c, DoublePoint d)
    {
        const double epsilon = 1e-9;
        double abc = Cross(a, b, c);
        double abd = Cross(a, b, d);
        double cda = Cross(c, d, a);
        double cdb = Cross(c, d, b);
        bool collinear = Math.Abs(abc) <= epsilon && Math.Abs(abd) <= epsilon
            && Math.Abs(cda) <= epsilon && Math.Abs(cdb) <= epsilon;
        if (collinear)
        {
            bool useX = Math.Abs(b.X - a.X) >= Math.Abs(b.Y - a.Y);
            double start = Math.Max(Math.Min(useX ? a.X : a.Y, useX ? b.X : b.Y),
                Math.Min(useX ? c.X : c.Y, useX ? d.X : d.Y));
            double end = Math.Min(Math.Max(useX ? a.X : a.Y, useX ? b.X : b.Y),
                Math.Max(useX ? c.X : c.Y, useX ? d.X : d.Y));
            if (end < start - epsilon)
                return Intersection.None;
            return end <= start + epsilon ? Intersection.SharedEndpoint : Intersection.Other;
        }
        if (((abc > epsilon && abd < -epsilon) || (abc < -epsilon && abd > epsilon))
            && ((cda > epsilon && cdb < -epsilon) || (cda < -epsilon && cdb > epsilon)))
            return Intersection.Other;
        bool touches = OnSegment(a, b, c) || OnSegment(a, b, d) || OnSegment(c, d, a) || OnSegment(c, d, b);
        if (!touches)
            return Intersection.None;
        bool shared = Distance(a, c) <= epsilon || Distance(a, d) <= epsilon
            || Distance(b, c) <= epsilon || Distance(b, d) <= epsilon;
        return shared ? Intersection.SharedEndpoint : Intersection.Other;
    }

    private static bool OnSegment(DoublePoint a, DoublePoint b, DoublePoint point) =>
        Math.Abs(Cross(a, b, point)) <= 1e-9
        && point.X >= Math.Min(a.X, b.X) - 1e-9 && point.X <= Math.Max(a.X, b.X) + 1e-9
        && point.Y >= Math.Min(a.Y, b.Y) - 1e-9 && point.Y <= Math.Max(a.Y, b.Y) + 1e-9;
    private static double Cross(DoublePoint a, DoublePoint b, DoublePoint c) =>
        ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));

    private interface IUndirectedEdge
    {
        int A { get; }
        int B { get; }
    }

    private sealed record EdgeBlock(PlanarEdge[] Edges, int[] Vertices);
    private sealed record BlockDrawing(
        int Id,
        int[] Vertices,
        PlanarEdge[] Edges,
        Dictionary<int, DoublePoint> Positions,
        Dictionary<int, DoublePoint> AugmentedPositions,
        int[] OuterFace,
        IReadOnlyList<IReadOnlyList<int>> ProtectedFaces,
        int MinimumRank);
    private sealed record FaceWalk(List<int> Vertices, List<int> Edges);
    private sealed record AugmentedBlock(
        int[] Vertices,
        List<AugEdge> Edges,
        Dictionary<int, List<int>> Rotation,
        IReadOnlyList<FaceWalk> Faces);
    private sealed record AugEdge(int Id, int A, int B) : IUndirectedEdge;
    private readonly record struct DoublePoint(double X, double Y)
    {
        public static DoublePoint operator +(DoublePoint first, DoublePoint second) => new(first.X + second.X, first.Y + second.Y);
        public static DoublePoint operator -(DoublePoint first, DoublePoint second) => new(first.X - second.X, first.Y - second.Y);
        public static DoublePoint operator *(DoublePoint point, double scale) => new(point.X * scale, point.Y * scale);
    }
    private enum Intersection { None, SharedEndpoint, Other }

    private sealed class CycleComparer : IEqualityComparer<int[]>
    {
        public static CycleComparer Instance { get; } = new();
        public bool Equals(int[]? first, int[]? second) =>
            first is not null && second is not null && first.SequenceEqual(second);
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
        : IReadOnlyDictionary<TKey, TValue> where TKey : notnull
    {
        private readonly KeyValuePair<TKey, TValue>[] _ordered = values.ToArray();
        private readonly Dictionary<TKey, TValue> _values = values.ToDictionary(pair => pair.Key, pair => pair.Value);
        public int Count => _values.Count;
        public IEnumerable<TKey> Keys => _ordered.Select(pair => pair.Key);
        public IEnumerable<TValue> Values => _ordered.Select(pair => pair.Value);
        public TValue this[TKey key] => _values[key];
        public bool ContainsKey(TKey key) => _values.ContainsKey(key);
        public bool TryGetValue(TKey key, out TValue value) => _values.TryGetValue(key, out value!);
        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => ((IEnumerable<KeyValuePair<TKey, TValue>>)_ordered).GetEnumerator();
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
