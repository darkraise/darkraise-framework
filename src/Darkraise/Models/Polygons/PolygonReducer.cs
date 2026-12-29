using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Polygons;

/// <summary>Takes a <see cref="PolygonMesh"/> down to fewer triangles.</summary>
[Experimental("DRMODEL001")]
public static class PolygonReducer
{
    /// <summary>
    /// Pulls edges together into one point, always the one that changes the shape least. Rims and the seams between two
    /// materials or two pieces of a UV layer may be pulled along themselves; to leave them costs as much as to leave the
    /// surface. A piece that hangs together with nothing goes as a whole where others of its material lie close by. The mesh
    /// keeps its outer size, and each material a small share of the triangles, as long as the number asked for can be
    /// reached so. UVs, colours, normals and weights are taken from between the two ends, so none gets a value that was not
    /// there. Where only some faces are chosen, the others stay as they are, and so does every point they use.
    /// </summary>
    /// <param name="mesh">The mesh. One that is small enough already comes back as it is.</param>
    /// <param name="step">How many triangles it may have, and which faces may get fewer.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>
    /// The mesh, its chosen faces cut into triangles, without points that no face uses. It has more triangles than asked for where any
    /// other pull would turn a face over, close a tube, take the last piece of a material or move a line that three or more
    /// faces share.
    /// </returns>
    public static PolygonMesh Reduce(PolygonMesh mesh, ReduceStep step, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(step);
        if (step.Share is not double share)
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(step.Triangles, nameof(step));
        else if (!(share > 0 && share <= 1))
            throw new ArgumentOutOfRangeException(nameof(step), share, "A share lies over 0 and is at most 1.");
        mesh.Check();
        bool[]? chosen = step.Chosen(mesh);
        int triangles = ReduceStep.TrianglesOf(mesh, chosen);
        int wanted = step.Wanted(triangles);
        return triangles <= wanted ? mesh : new Reduction(mesh, wanted, step.Share ?? 1, chosen, cancellationToken).Run();
    }

    /// <summary>A pull of one point to another, or the end of a piece; void once either point has moved.</summary>
    private readonly record struct Move(int From, int To, int FromVersion, int ToVersion);

    private sealed class Reduction
    {
        // A face may turn no more than this (the cosine) in one pull.
        private const double LeastAgreement = 0.2;

        // What an edge's own length adds to the cost, so that on flat ground, where every pull is free, short edges go first.
        private const double ByLength = 1e-6;

        // How much the edges of a face hold against its surface, where they are a rim or a seam between materials. Taken
        // by the face's area and not by the edge's length, or the long sides of a narrow strip would hold it far too well.
        private const double Rim = 4;

        // The same for a seam in a UV layer.
        private const double UvSeam = 1;

        // How much a piece that is left out counts against the same error in a face that stays.
        private const double WholePiece = 0.5;

        // How far a side of the box round the mesh may move in, as a share of the box's size that way.
        private const double SideMoves = 1e-5;

        // One in so many of the triangles asked for is kept for each material, where it had as many.
        private const int LeastOfMaterial = 12;

        // The same for a piece that passes through one MuchLarger than itself: half of it is hidden there, and the line where
        // the two meet wanders once the large one has fewer triangles.
        private const double HalfHidden = 0.2;

        // By how much the surface of the one has to be larger than that of the other.
        private const double MuchLarger = 4;

        // So many triangles of a piece, spread over it, tell how far it is from its neighbours.
        private const int PieceSamples = 16;

        private readonly PolygonMesh _mesh;
        private readonly int _wanted;
        private readonly CancellationToken _cancellation;
        private readonly Double3 _middle;
        private readonly Double3[] _at;
        private readonly int[] _corners;
        private readonly int[] _faceOf;
        private readonly CornerValues _values;
        private readonly Double3[] _firstNormals;
        private readonly bool[] _gone;
        private readonly List<int>[] _around;
        private readonly PlaneSum[] _planes;
        private readonly double[] _areas;
        private readonly bool[] _rim;
        private readonly bool[] _torn;
        private readonly int[] _version;
        private readonly int[] _facesOf;
        private readonly HashSet<int> _aroundFrom = [];
        private readonly HashSet<int> _aroundTo = [];
        private readonly PriorityQueue<Move, (double Cost, int From, int To)> _queue = new();
        private readonly Pieces _pieces;
        private readonly int[] _leastOf;
        private readonly byte[] _sides;
        private readonly bool[]? _chosen;
        private readonly int[] _cut;
        private readonly bool[] _fixed;
        private readonly JointInfluences[]? _weights;
        private readonly SkinMix _mix = new();
        private readonly int[] _onSide = new int[6];
        private readonly Double3 _low;
        private readonly Double3 _high;
        private bool _holds = true;
        private int _alive;

        public Reduction(PolygonMesh mesh, int wanted, double share, bool[]? chosen, CancellationToken cancellation)
        {
            _mesh = mesh;
            _chosen = chosen;
            _weights = mesh.Skin?.Weights.ToArray();
            _wanted = wanted;
            _cancellation = cancellation;
            ReadOnlySpan<Vector3> points = mesh.Points.Span;
            _middle = new Double3(points[mesh.Corners.Span[0]]);
            _at = new Double3[points.Length];
            for (int i = 0; i < points.Length; i++)
                _at[i] = new Double3(points[i]) - _middle;

            (List<int> cut, List<int> faceOf) = PolygonMesh.Triangles(mesh, cancellation);
            _cut = [.. cut];
            _values = new CornerValues(mesh, cut);
            _faceOf = [.. faceOf];
            _corners = [.. cut.Select(corner => mesh.Corners.Span[corner])];
            _alive = chosen is null ? _faceOf.Length : _faceOf.Count(face => chosen[face]);
            _gone = new bool[_faceOf.Length];
            _firstNormals = new Double3[_gone.Length];
            _fixed = new bool[points.Length];
            _around = new List<int>[points.Length];
            _planes = new PlaneSum[points.Length];
            _areas = new double[points.Length];
            _rim = new bool[points.Length];
            _torn = new bool[points.Length];
            _version = new int[points.Length];
            _facesOf = new int[mesh.Materials.Count];
            for (int t = 0; t < _gone.Length; t++)
            {
                Heard(t);
                bool stays = !IsChosen(t);
                if (!stays)
                    _facesOf[MaterialOf(t)]++;
                Double3 cross = Cross(t);
                double area = Math.Sqrt(Double3.Dot(cross, cross)) / 2;
                _firstNormals[t] = cross.Unit();
                for (int i = 0; i < 3; i++)
                {
                    int point = _corners[(t * 3) + i];
                    (_around[point] ??= []).Add(t);
                    _planes[point].Add(_firstNormals[t], _at[point], area / 3);
                    _areas[point] += area / 3;
                    _fixed[point] |= stays;
                }
            }

            // Where a share is asked for, no material is sure of a larger one than that.
            _leastOf = [.. _facesOf.Select(count => Math.Max(1, Math.Min((int)(count * share), wanted / LeastOfMaterial)))];
            (_low, _high) = Box();
            _sides = new byte[points.Length];
            for (int point = 0; point < _sides.Length; point++)
            {
                if (_around[point] is null)
                    continue;
                _sides[point] = SidesAt(_at[point]);
                CountSides(_sides[point], 1);
            }

            HoldSeams();
            _pieces = new Pieces(this);
        }

        public PolygonMesh Run()
        {
            // No face has an area, so there is nothing to choose by.
            if (_alive == 0)
                return _mesh;
            for (int before = int.MaxValue; _alive > _wanted; )
            {
                if (_alive == before)
                {
                    if (!_holds)
                        break;
                    // No more can go like this: the box and the shares of the materials give way.
                    _holds = false;
                    Array.Fill(_leastOf, 1);
                }

                before = _alive;
                OfferAll();
                int tried = 0;
                while (_alive > _wanted && _queue.TryDequeue(out Move move, out (double Cost, int From, int To) price))
                {
                    Heard(tried++);
                    if (move.To < 0)
                        _pieces.Drop(move.From, price.Cost);
                    else if (_version[move.From] == move.FromVersion && _version[move.To] == move.ToVersion)
                        Pull(move.From, move.To);
                }

                _queue.Clear();
            }

            return Result();
        }

        private void Heard(int turn)
        {
            if ((turn & 0x3FF) == 0)
                _cancellation.ThrowIfCancellationRequested();
        }

        private (Double3 Low, Double3 High) Box()
        {
            if (_corners.Length == 0)
                return default;
            (Double3 low, Double3 high) = (_at[_corners[0]], _at[_corners[0]]);
            foreach (int point in _corners)
            {
                Double3 at = _at[point];
                low = new Double3(Math.Min(low.X, at.X), Math.Min(low.Y, at.Y), Math.Min(low.Z, at.Z));
                high = new Double3(Math.Max(high.X, at.X), Math.Max(high.Y, at.Y), Math.Max(high.Z, at.Z));
            }

            return (low, high);
        }

        /// <summary>The sides of the first box a place lies at, a bit for each.</summary>
        private byte SidesAt(Double3 place)
        {
            int sides = 0;
            Double3 near = (_high - _low) * SideMoves;
            sides |= place.X <= _low.X + near.X ? 1 : 0;
            sides |= place.Y <= _low.Y + near.Y ? 2 : 0;
            sides |= place.Z <= _low.Z + near.Z ? 4 : 0;
            sides |= place.X >= _high.X - near.X ? 8 : 0;
            sides |= place.Y >= _high.Y - near.Y ? 16 : 0;
            sides |= place.Z >= _high.Z - near.Z ? 32 : 0;
            return (byte)sides;
        }

        private void CountSides(byte sides, int by)
        {
            for (int side = 0; side < _onSide.Length; side++)
                if ((sides >> side & 1) != 0)
                    _onSide[side] += by;
        }

        /// <summary>Whether the two points may become one there: no side of the box loses its last point or moves out.</summary>
        private bool KeepsBox(int from, int to, Double3 place)
        {
            if (!_holds)
                return true;
            Double3 near = (_high - _low) * SideMoves;
            if (
                !(place.X >= _low.X - near.X && place.Y >= _low.Y - near.Y && place.Z >= _low.Z - near.Z)
                || !(place.X <= _high.X + near.X && place.Y <= _high.Y + near.Y && place.Z <= _high.Z + near.Z)
            )
                return false;
            byte sides = SidesAt(place);
            for (int side = 0; side < _onSide.Length; side++)
            {
                int left = _onSide[side] - (_sides[from] >> side & 1) - (_sides[to] >> side & 1);
                if (left == 0 && (sides >> side & 1) == 0)
                    return false;
            }

            return true;
        }

        private Double3 Cross(int triangle)
        {
            Double3 a = _at[_corners[triangle * 3]];
            return Double3.Cross(_at[_corners[(triangle * 3) + 1]] - a, _at[_corners[(triangle * 3) + 2]] - a);
        }

        /// <summary>The corner of a triangle that lies on a point, or -1.</summary>
        private int CornerAt(int triangle, int point)
        {
            for (int corner = triangle * 3; corner < (triangle * 3) + 3; corner++)
                if (_corners[corner] == point)
                    return corner;
            return -1;
        }

        /// <summary>Stands a plane on every edge that is a rim or a seam, which holds its points to it.</summary>
        private void HoldSeams()
        {
            var edges = new Dictionary<(int Low, int High), (int First, int Second, int Count)>();
            for (int corner = 0; corner < _corners.Length; corner++)
            {
                Heard(corner);
                (int a, int b) = (_corners[corner], _corners[Next(corner)]);
                (int, int) key = a < b ? (a, b) : (b, a);
                edges[key] = edges.TryGetValue(key, out (int First, int Second, int Count) known)
                    ? (known.First, corner, known.Count + 1)
                    : (corner, -1, 1);
            }

            foreach (((int low, int high), (int first, int second, int count)) in edges)
            {
                if (count == 2)
                {
                    bool turned = _corners[first] == _corners[second];
                    double held =
                        MaterialOf(first / 3) != MaterialOf(second / 3) ? Rim
                        : IsUvSeam(first, second, turned) ? UvSeam
                        : 0;
                    if (held == 0)
                        continue;
                    Hold(first, held);
                    Hold(second, held);
                    continue;
                }

                _rim[low] = _rim[high] = true;
                Hold(first, Rim);
                if (count > 2)
                    _torn[low] = _torn[high] = true;
            }
        }

        private bool IsUvSeam(int first, int second, bool turned)
        {
            (int start, int end) = turned ? (second, Next(second)) : (Next(second), second);
            return !_values.SameUvs(first, start) || !_values.SameUvs(Next(first), end);
        }

        private void Hold(int corner, double weight)
        {
            (int a, int b) = (_corners[corner], _corners[Next(corner)]);
            Double3 way = _at[b] - _at[a];
            Double3 normal = Double3.Cross(way, _firstNormals[corner / 3]).Unit();
            Double3 cross = Cross(corner / 3);
            weight *= Math.Sqrt(Double3.Dot(cross, cross)) / 2;
            _planes[a].Add(normal, _at[a], weight);
            _planes[b].Add(normal, _at[a], weight);
        }

        private static int Next(int corner) => corner % 3 == 2 ? corner - 2 : corner + 1;

        private int MaterialOf(int triangle) => _mesh.MaterialOf(_faceOf[triangle]);

        private bool IsChosen(int triangle) => _chosen is null || _chosen[_faceOf[triangle]];

        private void OfferAll()
        {
            for (int point = 0; point < _around.Length; point++)
            {
                Heard(point);
                foreach (int other in Neighbours(point, _aroundFrom))
                    if (other > point)
                        Offer(point, other);
            }

            _pieces.OfferAll();
        }

        private HashSet<int> Neighbours(int point, HashSet<int> found)
        {
            found.Clear();
            foreach (int t in _around[point] ?? [])
                for (int corner = t * 3; corner < (t * 3) + 3; corner++)
                    found.Add(_corners[corner]);
            found.Remove(point);
            return found;
        }

        private void Offer(int from, int to)
        {
            if (_torn[from] || _torn[to] || (_fixed[from] && _fixed[to]))
                return;
            (_, _, double cost) = Target(from, to);
            int freed = _around[from].Count(t => CornerAt(t, to) >= 0);
            if (double.IsFinite(cost))
                _queue.Enqueue(new Move(from, to, _version[from], _version[to]), (cost / freed, from, to));
        }

        /// <summary>Where the two points go best, how far that is on the way from the one to the other, and what it costs.</summary>
        private (Double3 Place, double Share, double Cost) Target(int from, int to)
        {
            PlaneSum planes = _planes[from] + _planes[to];
            (Double3 a, Double3 b) = (_at[from], _at[to]);
            Double3 way = b - a;
            double length = Double3.Dot(way, way);
            // A point that has to stay is where both go.
            if (_fixed[from] || _fixed[to])
            {
                Double3 stays = _fixed[from] ? a : b;
                double price = KeepsBox(from, to, stays) ? planes.At(stays) : double.PositiveInfinity;
                return (stays, _fixed[from] ? 0 : 1, price + (ByLength * length * Math.Min(_areas[from], _areas[to])));
            }

            (Double3 place, double share, double cost) = (a, 0, KeepsBox(from, to, a) ? planes.At(a) : double.PositiveInfinity);
            Try(b, 1);
            if (planes.LeastBetween(a, b) is double least)
                Try(a + (way * least), least);
            else
                Try(a + (way * 0.5), 0.5);
            if (planes.Least() is Double3 best)
            {
                double along = Math.Clamp(Double3.Dot(best - a, way) / length, 0, 1);
                Double3 off = best - (a + (way * along));
                if (Double3.Dot(off, off) <= length / 4)
                    Try(best, along);
            }

            return (place, share, cost + (ByLength * length * Math.Min(_areas[from], _areas[to])));

            // The ends come first and stay unless another place is truly better, so that points stay where they were.
            void Try(Double3 there, double along)
            {
                double price = planes.At(there);
                if (!KeepsBox(from, to, there))
                    return;
                if (price < cost - (1e-9 * length * (_areas[from] + _areas[to])))
                    (place, share, cost) = (there, along, price);
            }
        }

        private void Pull(int from, int to)
        {
            // The point that has to stay is the one that is left.
            if (_fixed[from])
                (from, to) = (to, from);
            (Double3 place, double share, double cost) = Target(from, to);
            if (!double.IsFinite(cost))
                return;
            List<int> shared = [.. _around[from].Where(t => CornerAt(t, to) >= 0)];
            if (!StaysASurface(from, to, shared) || TurnsOver(from, to, place) || TurnsOver(to, from, place))
                return;

            Blend(from, to, shared, share);
            if (_weights is not null && _weights[from] != _weights[to] && !_fixed[to])
            {
                _mix.Add(_weights[from], 1 - share);
                _mix.Add(_weights[to], share);
                _weights[to] = _mix.Take();
            }

            foreach (int t in shared)
            {
                _gone[t] = true;
                _facesOf[MaterialOf(t)]--;
                _pieces.Lost(t);
                for (int corner = t * 3; corner < (t * 3) + 3; corner++)
                    if (_corners[corner] != from)
                        _around[_corners[corner]].Remove(t);
            }

            _alive -= shared.Count;
            foreach (int t in _around[from])
            {
                if (_gone[t])
                    continue;
                _corners[CornerAt(t, from)] = to;
                _around[to].Add(t);
            }

            _around[from] = [];
            _at[to] = place;
            CountSides(_sides[from], -1);
            CountSides(_sides[to], -1);
            (_sides[from], _sides[to]) = (0, SidesAt(place));
            CountSides(_sides[to], 1);
            _planes[to] += _planes[from];
            _areas[to] += _areas[from];
            _rim[to] |= _rim[from];
            _version[from]++;
            _version[to]++;
            foreach (int other in Neighbours(to, _aroundTo))
                Offer(Math.Min(to, other), Math.Max(to, other));
        }

        /// <summary>
        /// Whether what is left is a surface as before: both ends share the third points of the faces on their edge and no
        /// others, no strip between two rims shrinks to a point, no piece loses its last face and no material more than it may.
        /// </summary>
        private bool StaysASurface(int from, int to, List<int> faces)
        {
            int shared = faces.Count;
            if (shared == 0 || (shared > 1 && _rim[from] && _rim[to]))
                return false;
            if (_around[from].Count == shared && _around[to].Count == shared)
                return false;
            if (
                faces.Any(t =>
                    _facesOf[MaterialOf(t)] - faces.Count(other => MaterialOf(other) == MaterialOf(t)) < _leastOf[MaterialOf(t)]
                )
            )
                return false;
            HashSet<int> others = Neighbours(to, _aroundTo);
            HashSet<int> own = Neighbours(from, _aroundFrom);
            int common = own.Count(others.Contains);
            // The last four faces of a closed piece would fall onto each other.
            return common == shared && !(shared == 2 && own.Count == 3 && others.Count == 3);
        }

        private bool TurnsOver(int point, int other, Double3 place)
        {
            Double3 old = _at[point];
            foreach (int t in _around[point])
            {
                if (CornerAt(t, other) >= 0)
                    continue;
                Double3 before = Cross(t);
                _at[point] = place;
                Double3 after = Cross(t);
                _at[point] = old;
                double sizes = Math.Sqrt(Double3.Dot(before, before) * Double3.Dot(after, after));
                if (Double3.Dot(after, _firstNormals[t]) < 0 || !(Double3.Dot(before, after) > LeastAgreement * sizes))
                    return true;
            }

            return false;
        }

        /// <summary>Gives the corners round both points what lies between the two ends, layer by layer.</summary>
        private void Blend(int from, int to, List<int> shared, double share)
        {
            Span<float> mixed = stackalloc float[4];
            foreach ((int Start, int Width) layer in _values.Layers)
            {
                // What the ends had before the first corner was changed.
                var ends = new List<(float[] From, float[] To, float[] Mixed)>();
                foreach (int t in shared)
                {
                    float[] a = _values.Of(CornerAt(t, from), layer).ToArray();
                    float[] b = _values.Of(CornerAt(t, to), layer).ToArray();
                    for (int i = 0; i < layer.Width; i++)
                        mixed[i] = Math.Clamp(
                            (float)(a[i] + (((double)b[i] - a[i]) * share)),
                            Math.Min(a[i], b[i]),
                            Math.Max(a[i], b[i])
                        );
                    ends.Add((a, b, _fixed[to] ? b : mixed[..layer.Width].ToArray()));
                }

                Dictionary<int, int>? fromSides = SidesOf(from, to, shared, layer, [.. ends.Select(e => (e.From, e.Mixed))]);
                Dictionary<int, int>? toSides = SidesOf(to, from, shared, layer, [.. ends.Select(e => (e.To, e.Mixed))]);
                foreach (int t in _around[from])
                    Give(t, from, fromSides, end => end.From);
                foreach (int t in _around[to])
                    Give(t, to, toSides, end => end.To);

                void Give(
                    int t,
                    int point,
                    Dictionary<int, int>? sides,
                    Func<(float[] From, float[] To, float[] Mixed), float[]> side
                )
                {
                    Span<float> value = _values.Of(CornerAt(t, point), layer);
                    if (sides is not null && sides.TryGetValue(t, out int nearest))
                    {
                        ends[nearest].Mixed.CopyTo(value);
                        return;
                    }

                    foreach ((float[] From, float[] To, float[] Mixed) end in ends)
                    {
                        if (!value.SequenceEqual(side(end)))
                            continue;
                        end.Mixed.CopyTo(value);
                        return;
                    }
                }
            }
        }

        /// <summary>
        /// Where the two faces on the edge hold the same at one of its ends and other things at the other, a seam ends in
        /// that point or two pieces of the layer touch there. For each face round it then: which of the two it hangs together
        /// with, by the fewest faces between. Null where what a corner holds tells the sides apart.
        /// </summary>
        private Dictionary<int, int>? SidesOf(
            int point,
            int other,
            List<int> shared,
            (int Start, int Width) layer,
            (float[] Old, float[] Mixed)[] ends
        )
        {
            if (
                ends.Length != 2
                || !ends[0].Old.AsSpan().SequenceEqual(ends[1].Old)
                || ends[0].Mixed.AsSpan().SequenceEqual(ends[1].Mixed)
            )
                return null;
            var sides = new Dictionary<int, int> { [shared[0]] = 0, [shared[1]] = 1 };
            var next = new Queue<int>(shared);
            while (next.TryDequeue(out int t))
            {
                for (int corner = t * 3; corner < (t * 3) + 3; corner++)
                {
                    int beside = _corners[corner];
                    if (beside == point || beside == other)
                        continue;
                    foreach (int across in _around[point])
                    {
                        if (
                            !sides.ContainsKey(across)
                            && CornerAt(across, beside) is >= 0 and int there
                            && _values.Of(there, layer).SequenceEqual(_values.Of(corner, layer))
                            && _values.Of(CornerAt(across, point), layer).SequenceEqual(ends[0].Old)
                        )
                        {
                            sides.Add(across, sides[t]);
                            next.Enqueue(across);
                        }
                    }
                }
            }

            return sides;
        }

        private PolygonMesh Result()
        {
            int[] number = new int[_at.Length];
            Array.Fill(number, -1);
            var corners = new List<int>(_alive * 3);
            var faces = new List<int>(_alive);
            var sizes = new List<int>(_alive);
            for (int t = 0; t < _gone.Length; t++)
            {
                if (_gone[t])
                    continue;
                int size = 3;
                if (!IsChosen(t) && Whole(t) is int[] whole)
                {
                    size = whole.Length;
                    corners.AddRange(whole);
                    while (t + 1 < _gone.Length && _faceOf[t + 1] == _faceOf[t])
                        t++;
                }
                else
                {
                    corners.AddRange([t * 3, (t * 3) + 1, (t * 3) + 2]);
                }

                faces.Add(_faceOf[t]);
                sizes.Add(size);
            }

            foreach (int corner in corners)
                number[_corners[corner]] = 0;
            var points = new List<Vector3>();
            var weights = new List<JointInfluences>();
            for (int i = 0; i < number.Length; i++)
            {
                if (number[i] < 0)
                    continue;
                number[i] = points.Count;
                points.Add(_fixed[i] ? _mesh.Points.Span[i] : (_at[i] + _middle).ToSingle());
                if (_weights is not null)
                    weights.Add(_weights[i]);
            }

            (PolygonLayer<Vector2>[] uvs, PolygonLayer<Vector4>[] colours, Vector3[] normals) = _values.Pick(corners);
            return new PolygonMesh
            {
                Name = _mesh.Name,
                Points = points.ToArray(),
                Sizes = sizes.ToArray(),
                Corners = corners.Select(corner => number[_corners[corner]]).ToArray(),
                Materials = _mesh.Materials,
                FaceMaterials = _mesh.FaceMaterials.Length == 0 ? default : faces.Select(_mesh.MaterialOf).ToArray(),
                Uvs = uvs,
                Colours = colours,
                Normals = normals,
                Marks = [.. _mesh.Marks.Select(m => m with { Faces = faces.Select(face => m.Faces.Span[face]).ToArray() })],
                Nodes = _mesh.Nodes,
                Skin = _mesh.Skin?.With(weights.ToArray()),
                Clips = _mesh.Clips,
            };
        }

        /// <summary>
        /// The corners of a face that stays, from its first triangle on, in their first order; null when the cut left one out.
        /// </summary>
        private int[]? Whole(int triangle)
        {
            var at = new SortedDictionary<int, int>();
            for (int t = triangle; t < _gone.Length && _faceOf[t] == _faceOf[triangle]; t++)
            {
                for (int corner = t * 3; corner < (t * 3) + 3; corner++)
                    at[_cut[corner]] = corner;
            }

            return at.Count == _mesh.Sizes.Span[_faceOf[triangle]] ? [.. at.Values] : null;
        }

        /// <summary>The parts of the mesh that hang together, and what it costs to leave one out.</summary>
        private sealed class Pieces
        {
            private readonly Reduction _of;
            private readonly int[] _pieceOf;
            private readonly List<int>[] _triangles;
            private readonly int[] _left;
            private readonly int[] _material;
            private readonly float[] _size;
            private readonly double[] _area;
            private readonly double[] _weight;
            private readonly ReadOnlyMemory<Vector3> _points;
            private readonly int[] _corners;
            private readonly MeshSurfaceIndex?[] _faces;
            private readonly int[][] _numbers;

            public Pieces(Reduction of)
            {
                _of = of;
                _points = of._mesh.Points;
                _corners = [.. of._corners];
                _pieceOf = new int[of._faceOf.Length];
                Array.Fill(_pieceOf, -1);
                var found = new List<List<int>>();
                var next = new Stack<int>();
                for (int t = 0; t < _pieceOf.Length; t++)
                {
                    if (_pieceOf[t] >= 0)
                        continue;
                    var piece = new List<int>();
                    _pieceOf[t] = found.Count;
                    next.Push(t);
                    while (next.TryPop(out int one))
                    {
                        of.Heard(piece.Count);
                        piece.Add(one);
                        for (int corner = one * 3; corner < (one * 3) + 3; corner++)
                        {
                            foreach (int other in of._around[of._corners[corner]])
                            {
                                if (_pieceOf[other] >= 0)
                                    continue;
                                _pieceOf[other] = found.Count;
                                next.Push(other);
                            }
                        }
                    }

                    piece.Sort();
                    found.Add(piece);
                }

                _triangles = [.. found];
                _left = [.. found.Select(piece => piece.Count)];
                // A piece of several materials, or with a face that stays, counts as none of them: it is never left out.
                _material =
                [
                    .. found.Select(p =>
                        p.Any(t => of.MaterialOf(t) != of.MaterialOf(p[0]) || !of.IsChosen(t)) ? -1 : of.MaterialOf(p[0])
                    ),
                ];
                _size = [.. found.Select(SizeOf)];
                _area = [.. found.Select(piece => piece.Sum(AreaOf))];
                _weight = new double[_area.Length];
                _faces = new MeshSurfaceIndex?[of._mesh.Materials.Count];
                _numbers = new int[_faces.Length][];
            }

            public void Lost(int triangle) => _left[_pieceOf[triangle]]--;

            public void OfferAll()
            {
                for (int piece = 0; piece < _left.Length; piece++)
                {
                    _of.Heard(piece);
                    Offer(piece);
                }
            }

            /// <summary>Leaves the piece out, or offers it again when it costs more by now.</summary>
            public void Drop(int piece, double offered)
            {
                if (!MayGo(piece))
                    return;
                if (CostOf(piece) > offered)
                {
                    Offer(piece);
                    return;
                }

                foreach (int t in _triangles[piece])
                {
                    if (_of._gone[t])
                        continue;
                    _of._gone[t] = true;
                    for (int corner = t * 3; corner < (t * 3) + 3; corner++)
                    {
                        int point = _of._corners[corner];
                        _of._around[point].Clear();
                        _of._version[point]++;
                        _of.CountSides(_of._sides[point], -1);
                        _of._sides[point] = 0;
                    }
                }

                _of._alive -= _left[piece];
                _of._facesOf[_material[piece]] -= _left[piece];
                _left[piece] = 0;
            }

            private bool MayGo(int piece) =>
                _left[piece] > 0
                && _material[piece] >= 0
                && _of._facesOf[_material[piece]] - _left[piece] >= _of._leastOf[_material[piece]]
                && (!_of._holds || KeepsBox(piece));

            private bool KeepsBox(int piece)
            {
                Span<int> onSide = stackalloc int[6];
                _of._onSide.CopyTo(onSide);
                var seen = new HashSet<int>();
                foreach (int t in _triangles[piece])
                {
                    for (int corner = t * 3; !_of._gone[t] && corner < (t * 3) + 3; corner++)
                    {
                        int point = _of._corners[corner];
                        if (_of._sides[point] == 0 || !seen.Add(point))
                            continue;
                        for (int side = 0; side < onSide.Length; side++)
                            onSide[side] -= _of._sides[point] >> side & 1;
                    }
                }

                return !onSide.Contains(0);
            }

            private void Offer(int piece)
            {
                if (MayGo(piece))
                    _of._queue.Enqueue(new Move(piece, -1, 0, 0), (CostOf(piece), piece, -1));
            }

            /// <summary>
            /// The piece's surface times the square of how far its farthest point is from others of its material, for each
            /// triangle it frees.
            /// </summary>
            private double CostOf(int piece)
            {
                List<int> all = _triangles[piece];
                int step = Math.Max(1, all.Count / PieceSamples);
                float farthest = 0;
                MeshSurfaceIndex faces = FacesOf(_material[piece]);
                int[] numbers = _numbers[_material[piece]];
                for (int i = 0; i < all.Count; i += step)
                {
                    (Vector3 a, Vector3 b, Vector3 c) = CornersOf(all[i]);
                    foreach (Vector3 point in (ReadOnlySpan<Vector3>)[a, b, c])
                    {
                        SurfaceHit? hit = faces.Closest(point, _size[piece], IsOther);
                        farthest = Math.Max(farthest, hit?.Distance ?? _size[piece]);
                    }
                }

                if (_weight[piece] == 0)
                    _weight[piece] = PassesThroughAMuchLarger(piece, step) ? HalfHidden : WholePiece;
                return _weight[piece] * _area[piece] * farthest * farthest / _left[piece];

                bool IsOther(int triangle)
                {
                    int other = _pieceOf[numbers[triangle]];
                    return other != piece && _left[other] > 0;
                }
            }

            private bool PassesThroughAMuchLarger(int piece, int step)
            {
                List<int> all = _triangles[piece];
                MeshSurfaceIndex faces = FacesOf(_material[piece]);
                int[] numbers = _numbers[_material[piece]];
                for (int i = 0; i < all.Count; i += step)
                {
                    (Vector3 a, Vector3 b, Vector3 c) = CornersOf(all[i]);
                    if (Meets(a, b) || Meets(b, c) || Meets(c, a))
                        return true;
                }

                return false;

                // Pieces that only touch at the end of an edge do not pass through each other.
                bool Meets(Vector3 from, Vector3 to)
                {
                    float length = Vector3.Distance(from, to);
                    if (length == 0)
                        return false;
                    Vector3 way = (to - from) / length;
                    float at = 0.05f * length;
                    for (int hits = 0; hits < 8 && at < 0.95f * length; hits++)
                    {
                        if (faces.Raycast(from + (way * at), way, (0.95f * length) - at) is not SurfaceHit hit)
                            return false;
                        int other = _pieceOf[numbers[hit.Triangle]];
                        if (other != piece && _area[other] > MuchLarger * _area[piece])
                            return true;
                        at += hit.Distance + (0.001f * length);
                    }

                    return false;
                }
            }

            private double AreaOf(int triangle)
            {
                (Vector3 a, Vector3 b, Vector3 c) = CornersOf(triangle);
                return Vector3.Cross(b - a, c - a).Length() / 2;
            }

            /// <summary>The faces of a material as they were at first; near enough to tell how far a neighbour is.</summary>
            private MeshSurfaceIndex FacesOf(int material)
            {
                if (_faces[material] is MeshSurfaceIndex known)
                    return known;
                _numbers[material] = [.. Enumerable.Range(0, _pieceOf.Length).Where(t => _material[_pieceOf[t]] == material)];
                uint[] corners = new uint[_numbers[material].Length * 3];
                for (int i = 0; i < corners.Length; i++)
                    corners[i] = (uint)_corners[(_numbers[material][i / 3] * 3) + (i % 3)];
                return _faces[material] = MeshSurfaceIndex.Build(_points, corners);
            }

            private (Vector3 A, Vector3 B, Vector3 C) CornersOf(int triangle) =>
                (
                    _points.Span[_corners[triangle * 3]],
                    _points.Span[_corners[(triangle * 3) + 1]],
                    _points.Span[_corners[(triangle * 3) + 2]]
                );

            private float SizeOf(List<int> piece)
            {
                (Vector3 low, Vector3 high) = (new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));
                foreach (int t in piece)
                {
                    (Vector3 a, Vector3 b, Vector3 c) = CornersOf(t);
                    low = Vector3.Min(low, Vector3.Min(a, Vector3.Min(b, c)));
                    high = Vector3.Max(high, Vector3.Max(a, Vector3.Max(b, c)));
                }

                return Vector3.Distance(low, high);
            }
        }
    }
}
