using System.Numerics;

namespace Darkraise.Models.Editing;

/// <summary>Reduces a mesh's triangle count.</summary>
public static class Decimator
{
    // A collapse that would leave a vertex with more neighbours than this is refused: such fans shade badly.
    private const int MaxNeighbours = 24;

    /// <summary>
    /// Simplifies one mesh by collapsing edges, cheapest first by the quadric error of the surface. A collapse moves
    /// one vertex onto a neighbour, so every vertex left is an original one with its own normal, texture coordinates,
    /// colour, joint influences and morph deltas. Vertices on a border, on a UV seam (where the mesh is split) or on an
    /// edge more than two triangles share are never removed, which keeps seams and outlines exactly; a mesh that is
    /// mostly seams therefore stops short of the ratio.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="mesh">The mesh's index.</param>
    /// <param name="ratio">The share of each primitive's triangles to keep, above 0 and up to 1.</param>
    /// <returns>The model with the simplified mesh; the model itself when the ratio is 1.</returns>
    public static Model Simplify(Model model, int mesh, float ratio) => Simplify(model, mesh, ratio, CancellationToken.None);

    /// <summary>The same, stopped by <paramref name="cancellationToken"/>.</summary>
    internal static Model Simplify(Model model, int mesh, float ratio, CancellationToken cancellationToken)
    {
        EditTools.CheckMesh(model, mesh, nameof(mesh));
        if (!(ratio > 0 && ratio <= 1))
            throw new ArgumentOutOfRangeException(nameof(ratio), "The ratio is above 0 and up to 1.");
        if (ratio == 1)
            return model;
        ModelMesh old = model.Meshes[mesh];
        return EditTools.WithMesh(
            model,
            mesh,
            EditTools.WithPrimitives(old, [.. old.Primitives.Select(primitive => Simplify(primitive, ratio, cancellationToken))])
        );
    }

    private static MeshPrimitive Simplify(MeshPrimitive primitive, float ratio, CancellationToken cancellationToken)
    {
        ReadOnlySpan<Vector3> positions = primitive.Positions.Span;
        ReadOnlySpan<uint> indices = primitive.Indices.Span;
        int count = positions.Length;

        // The triangles worth keeping: indices in range, three different corners.
        var corners = new List<int>(indices.Length);
        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            uint a = indices[t];
            uint b = indices[t + 1];
            uint c = indices[t + 2];
            if (a >= count || b >= count || c >= count || a == b || b == c || a == c)
                continue;
            corners.Add((int)a);
            corners.Add((int)b);
            corners.Add((int)c);
        }

        int[] triangles = [.. corners];
        int alive = triangles.Length / 3;
        int wanted = Math.Max((int)MathF.Ceiling(alive * ratio), 0);
        if (alive == 0 || alive <= wanted)
            return primitive;

        Vector3[] at = positions.ToArray();
        var trianglesOf = new List<int>[count];
        var quadrics = new Quadric[count];
        // Keyed by a pair, not by two indices packed into one long: that one hashes to their XOR, which is the same few
        // numbers for all neighbours of a fine mesh.
        var edgeUses = new Dictionary<(int Low, int High), int>();
        for (int t = 0; t < alive; t++)
        {
            if (t % 4096 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            int a = triangles[t * 3];
            int b = triangles[(t * 3) + 1];
            int c = triangles[(t * 3) + 2];
            (trianglesOf[a] ??= []).Add(t);
            (trianglesOf[b] ??= []).Add(t);
            (trianglesOf[c] ??= []).Add(t);
            Quadric plane = Quadric.OfTriangle(at[a], at[b], at[c]);
            quadrics[a].Add(plane);
            quadrics[b].Add(plane);
            quadrics[c].Add(plane);
            CountEdge(edgeUses, a, b);
            CountEdge(edgeUses, b, c);
            CountEdge(edgeUses, c, a);
        }

        // Locked: the ends of every edge that is not shared by exactly two triangles, and every vertex that shares its
        // position with another (a seam that meets at a point).
        bool[] locked = new bool[count];
        foreach (((int low, int high), int uses) in edgeUses)
        {
            if (uses == 2)
                continue;
            locked[low] = true;
            locked[high] = true;
        }

        var firstAt = new Dictionary<Vector3, int>();
        for (int v = 0; v < count; v++)
        {
            if (trianglesOf[v] is null)
                continue;
            if (!EditTools.IsFinite(at[v]))
            {
                locked[v] = true;
            }
            else if (firstAt.TryGetValue(at[v], out int other))
            {
                locked[v] = true;
                locked[other] = true;
            }
            else
            {
                firstAt[at[v]] = v;
            }
        }

        int[] version = new int[count];
        bool[] gone = new bool[count];
        bool[] dead = new bool[alive];
        var queue = new PriorityQueue<(int From, int To, int FromVersion, int ToVersion), double>();
        int offered = 0;
        foreach ((int a, int b) in edgeUses.Keys)
        {
            if (offered++ % 4096 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            Offer(a, b);
            Offer(b, a);
        }

        var neighbours = new HashSet<int>();
        var aroundFrom = new HashSet<int>();
        var aroundTo = new HashSet<int>();
        int tried = 0;
        while (alive > wanted && queue.TryDequeue(out (int From, int To, int FromVersion, int ToVersion) move, out _))
        {
            if (++tried % 1024 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            (int from, int to, int fromVersion, int toVersion) = move;
            if (gone[from] || gone[to] || version[from] != fromVersion || version[to] != toVersion)
                continue;
            if (!CanCollapse(from, to))
                continue;

            foreach (int t in trianglesOf[from])
            {
                if (dead[t])
                    continue;
                int offset = t * 3;
                if (triangles[offset] == to || triangles[offset + 1] == to || triangles[offset + 2] == to)
                {
                    dead[t] = true;
                    alive--;
                    continue;
                }

                for (int corner = 0; corner < 3; corner++)
                    if (triangles[offset + corner] == from)
                        triangles[offset + corner] = to;
                trianglesOf[to].Add(t);
            }

            trianglesOf[to].RemoveAll(t => dead[t]);
            trianglesOf[from].Clear();
            quadrics[to].Add(quadrics[from]);
            gone[from] = true;
            version[to]++;

            neighbours.Clear();
            foreach (int t in trianglesOf[to])
                for (int corner = 0; corner < 3; corner++)
                    neighbours.Add(triangles[(t * 3) + corner]);
            neighbours.Remove(to);
            foreach (int neighbour in neighbours)
            {
                Offer(to, neighbour);
                Offer(neighbour, to);
            }
        }

        var kept = new List<uint>(alive * 3);
        for (int t = 0; t < dead.Length; t++)
        {
            if (dead[t])
                continue;
            kept.Add((uint)triangles[t * 3]);
            kept.Add((uint)triangles[(t * 3) + 1]);
            kept.Add((uint)triangles[(t * 3) + 2]);
        }

        return EditTools.Compact(primitive, kept);

        void Offer(int from, int to)
        {
            if (locked[from] || gone[from] || gone[to])
                return;
            Quadric sum = quadrics[from];
            sum.Add(quadrics[to]);
            // The edge's length breaks ties on flat ground, where every collapse is free: short edges go first, so
            // that no vertex gathers a fan of long thin triangles.
            double length = Vector3.DistanceSquared(at[from], at[to]);
            double cost = sum.ErrorAt(at[to]) + (1e-3 * length * length);
            if (double.IsFinite(cost))
                queue.Enqueue((from, to, version[from], version[to]), cost);
        }

        // A collapse is allowed when it keeps the surface a surface (the two ends share exactly the corners of the
        // triangles on their edge) and turns no triangle over or flat.
        bool CanCollapse(int from, int to)
        {
            int shared = 0;
            aroundFrom.Clear();
            foreach (int t in trianglesOf[from])
            {
                if (dead[t])
                    continue;
                bool onEdge = false;
                for (int corner = 0; corner < 3; corner++)
                {
                    int vertex = triangles[(t * 3) + corner];
                    if (vertex == to)
                        onEdge = true;
                    else if (vertex != from)
                        aroundFrom.Add(vertex);
                }

                if (onEdge)
                    shared++;
            }

            if (shared == 0 || shared > 2)
                return false;
            int common = 0;
            aroundTo.Clear();
            foreach (int t in trianglesOf[to])
            {
                if (dead[t])
                    continue;
                for (int corner = 0; corner < 3; corner++)
                {
                    int vertex = triangles[(t * 3) + corner];
                    if (vertex != to && vertex != from && aroundTo.Add(vertex) && aroundFrom.Contains(vertex))
                        common++;
                }
            }

            if (common != shared || aroundFrom.Count + aroundTo.Count > MaxNeighbours)
                return false;

            foreach (int t in trianglesOf[from])
            {
                if (dead[t])
                    continue;
                int a = triangles[t * 3];
                int b = triangles[(t * 3) + 1];
                int c = triangles[(t * 3) + 2];
                if (a == to || b == to || c == to)
                    continue;
                Vector3 before = Vector3.Cross(at[b] - at[a], at[c] - at[a]);
                Vector3 pa = a == from ? at[to] : at[a];
                Vector3 pb = b == from ? at[to] : at[b];
                Vector3 pc = c == from ? at[to] : at[c];
                Vector3 after = Vector3.Cross(pb - pa, pc - pa);
                float lengths = before.Length() * after.Length();
                if (!(lengths > 0) || Vector3.Dot(before, after) < 0.2f * lengths)
                    return false;
            }

            return true;
        }
    }

    private static void CountEdge(Dictionary<(int, int), int> uses, int a, int b)
    {
        (int, int) key = a < b ? (a, b) : (b, a);
        uses[key] = uses.GetValueOrDefault(key) + 1;
    }

    /// <summary>The sum of squared distances to a set of planes, as the ten coefficients of a symmetric 4 by 4 matrix.</summary>
    private struct Quadric
    {
        private double _xx;
        private double _xy;
        private double _xz;
        private double _xw;
        private double _yy;
        private double _yz;
        private double _yw;
        private double _zz;
        private double _zw;
        private double _ww;

        // The triangle's plane, weighted by its area so that large faces count for more.
        public static Quadric OfTriangle(Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 cross = Vector3.Cross(b - a, c - a);
            float length = cross.Length();
            if (!(length > 0) || !float.IsFinite(length))
                return default;
            Vector3 normal = cross / length;
            double x = normal.X;
            double y = normal.Y;
            double z = normal.Z;
            double w = -Vector3.Dot(normal, a);
            double area = length / 2;
            return new Quadric
            {
                _xx = x * x * area,
                _xy = x * y * area,
                _xz = x * z * area,
                _xw = x * w * area,
                _yy = y * y * area,
                _yz = y * z * area,
                _yw = y * w * area,
                _zz = z * z * area,
                _zw = z * w * area,
                _ww = w * w * area,
            };
        }

        public void Add(in Quadric other)
        {
            _xx += other._xx;
            _xy += other._xy;
            _xz += other._xz;
            _xw += other._xw;
            _yy += other._yy;
            _yz += other._yz;
            _yw += other._yw;
            _zz += other._zz;
            _zw += other._zw;
            _ww += other._ww;
        }

        public readonly double ErrorAt(Vector3 point)
        {
            double x = point.X;
            double y = point.Y;
            double z = point.Z;
            return (_xx * x * x)
                + (2 * _xy * x * y)
                + (2 * _xz * x * z)
                + (2 * _xw * x)
                + (_yy * y * y)
                + (2 * _yz * y * z)
                + (2 * _yw * y)
                + (_zz * z * z)
                + (2 * _zw * z)
                + _ww;
        }
    }
}
