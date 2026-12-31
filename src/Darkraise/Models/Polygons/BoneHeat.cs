using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>
/// Finds how much each point of a mesh goes with which bone, after Baran and Popović, "Automatic Rigging and Animation of 3D
/// Characters" (2007): each place of the skin is kept warm by the bone nearest to it, and the warmth spreads over the skin
/// until it is still. The nearest is the one with the shortest way inside the figure, so that an arm at the side takes
/// nothing of the hip, and a skirt nothing of the legs in it.
/// </summary>
[Experimental("DRMODEL001")]
internal sealed class BoneHeat
{
    // How strong a bone warms beside what flows along the skin. The paper has 1; with 8 the bends lie nearer to those of rigs
    // made for games.
    private const double Strength = 8;
    private const int CubesHigh = 200;

    // What a way round a corner counts more than one straight ahead.
    private const double Bent = 1.15;

    // Bones that are as near as each other share a place: at a joint that is always so.
    private const double Same = 1.0001;
    private const float Least = 0.01f;

    // At angles near 0 the cotangent grows beyond all bounds.
    private const double SharpestCotangent = 20;
    private const double StillEnough = 1e-7;
    private const int MostTurns = 5_000;

    private readonly PolygonMesh _mesh;
    private readonly PolygonBone[] _bones;
    private readonly ParallelOptions _parallel;
    private readonly int[] _placeOf;
    private readonly Double3[] _places;
    private readonly Double3[] _normals;
    private readonly double[] _areas;
    private readonly SolidGrid _solid;
    private readonly (Double3 From, Double3 To)[] _lines;
    private readonly double _height;

    // The sides of the triangles, as rows of a matrix: from each place to its neighbours.
    private readonly int[] _rows;
    private readonly int[] _to;
    private readonly double[] _flow;

    private BoneHeat(PolygonMesh mesh, PolygonSkin skin, int cubes, ParallelOptions parallel)
    {
        (_mesh, _bones, _parallel) = (mesh, [.. skin.Bones], parallel);
        (_placeOf, _places) = Join(mesh);
        (Vector3 low, Vector3 high) = mesh.Bounds();
        Double3 size = new Double3(high) - new Double3(low);
        _height = Math.Max(Math.Max(size.X, size.Y), Math.Max(size.Z, 1e-6));
        _solid = SolidGrid.Of(mesh, _height / CubesHigh, cubes, parallel.CancellationToken);
        _lines = Lines(skin);
        (_normals, _areas) = (new Double3[_places.Length], new double[_places.Length]);
        (_rows, _to, _flow) = Skin();
    }

    /// <summary>The weights of each point.</summary>
    /// <param name="mesh">The mesh, with one point at least.</param>
    /// <param name="skin">Its bones; what they weigh now counts for nothing.</param>
    /// <param name="most">How many bones a point goes with at most, 1 to 4.</param>
    /// <param name="cubes">How many cubes the inside of the figure may be held as.</param>
    /// <param name="parallel">How many threads, and what stops them. The result is the same for any number.</param>
    public static JointInfluences[] Find(PolygonMesh mesh, PolygonSkin skin, int most, int cubes, ParallelOptions parallel)
    {
        var heat = new BoneHeat(mesh, skin, cubes, parallel);
        Nearest[] nearest = heat.FindNearest();
        return heat.Spread(nearest, most);
    }

    /// <summary>Up to four bones with a number each, the least number first.</summary>
    private struct Nearest
    {
        private Four _numbers;
        private FourBones _of;

        public int Count { get; private set; }

        public readonly float this[int i] => _numbers[i];

        public readonly int Bone(int i) => _of[i];

        /// <summary>Puts a bone in its place; of equal ones the first that came stays before.</summary>
        public void Add(int bone, float number)
        {
            int at = Count;
            while (at > 0 && _numbers[at - 1] > number)
                at--;
            if (at == 4)
                return;
            for (int i = Math.Min(Count, 3); i > at; i--)
                (_numbers[i], _of[i]) = (_numbers[i - 1], _of[i - 1]);
            (_numbers[at], _of[at]) = (number, (ushort)bone);
            Count = Math.Min(Count + 1, 4);
        }

        [InlineArray(4)]
        private struct Four
        {
            private float _first;
        }

        [InlineArray(4)]
        private struct FourBones
        {
            private ushort _first;
        }
    }

    /// <summary>Points on one place are one, however many the file's pieces of paint have made of it.</summary>
    private static (int[] PlaceOf, Double3[] Places) Join(PolygonMesh mesh)
    {
        ReadOnlySpan<Vector3> points = mesh.Points.Span;
        var known = new Dictionary<Vector3, int>(points.Length);
        int[] placeOf = new int[points.Length];
        var places = new List<Double3>();
        for (int i = 0; i < points.Length; i++)
        {
            if (!known.TryGetValue(points[i], out placeOf[i]))
            {
                known.Add(points[i], placeOf[i] = places.Count);
                places.Add(new Double3(points[i]));
            }
        }

        return (placeOf, [.. places]);
    }

    /// <summary>
    /// The line each bone lies on: to the joint of the bone after it. Of several that is the one it looks at along its Y, and
    /// a bone at an end goes along its Y as far as the figure does.
    /// </summary>
    private (Double3 From, Double3 To)[] Lines(PolygonSkin skin)
    {
        DoubleTurn[] turns = skin.Turns();
        ILookup<int, int> after = Enumerable.Range(0, _bones.Length).ToLookup(bone => _bones[bone].Parent);
        return
        [
            .. _bones.Select(
                (bone, number) =>
                {
                    var from = new Double3(bone.Place);
                    Double3 way = turns[number].Turned(new Double3(0, 1, 0));
                    Double3[] next = [.. after[number].Select(other => new Double3(_bones[other].Place))];
                    if (next.Length == 0)
                        return (from, from + (way * Inside(from, way)));
                    if (next.Length == 1)
                        return (from, next[0]);
                    Double3 best = next.MaxBy(to => Double3.Dot((to - from).Unit(), way));
                    return Double3.Dot((best - from).Unit(), way) > 0.5
                        ? (from, best)
                        : (from, next.Aggregate((a, b) => a + b) * (1.0 / next.Length));
                }
            ),
        ];

        double Inside(Double3 from, Double3 way)
        {
            double step = _solid.Side / 2;
            double at = 0;
            while (at < 2 * _height && _solid.Holds(from + (way * (at + step))))
                at += step;
            return Math.Max(at, _solid.Side);
        }
    }

    /// <summary>The normals and areas at the places, and what flows between them: the cotangents of the angles across.</summary>
    private (int[] Rows, int[] To, double[] Flow) Skin()
    {
        ReadOnlySpan<int> corners = _mesh.Corners.Span;
        int[] rows = new int[_places.Length + 1];
        var sides = new (int From, int To, double Flow)[3 * _mesh.TriangleCount];
        int count = 0;
        int first = 0;
        foreach (int size in _mesh.Sizes.Span)
        {
            for (int i = 1; i + 1 < size; i++)
            {
                (int a, int b, int c) = (
                    _placeOf[corners[first]],
                    _placeOf[corners[first + i]],
                    _placeOf[corners[first + i + 1]]
                );
                Double3 across = Double3.Cross(_places[b] - _places[a], _places[c] - _places[a]);
                double twice = across.Length();
                foreach (int place in (ReadOnlySpan<int>)[a, b, c])
                {
                    _normals[place] += across;
                    _areas[place] += twice / 6;
                }

                Side(b, c, a);
                Side(c, a, b);
                Side(a, b, c);

                void Side(int from, int to, int at)
                {
                    double angle = Double3.Dot(_places[from] - _places[at], _places[to] - _places[at]);
                    double flow = Math.Clamp(angle / Math.Max(twice, 1e-300), 0, SharpestCotangent) / 2;
                    if (from == to || flow == 0)
                        return;
                    sides[count++] = (from, to, flow);
                    rows[from + 1]++;
                    rows[to + 1]++;
                }
            }

            first += size;
        }

        _parallel.CancellationToken.ThrowIfCancellationRequested();
        for (int i = 0; i < _normals.Length; i++)
            _normals[i] = _normals[i].Unit();
        for (int i = 0; i < _places.Length; i++)
            rows[i + 1] += rows[i];
        int[] next = rows[..^1];
        (int[] tos, double[] flows) = (new int[2 * count], new double[2 * count]);
        foreach ((int from, int to, double flow) in sides.AsSpan(0, count))
        {
            (tos[next[from]], flows[next[from]++]) = (to, flow);
            (tos[next[to]], flows[next[to]++]) = (from, flow);
        }

        return (rows, tos, flows);
    }

    private double Distance(int place, int bone, out Double3 nearest)
    {
        (Double3 from, Double3 to) = _lines[bone];
        Double3 along = to - from;
        double length = Double3.Dot(along, along);
        double at = length > 0 ? Math.Clamp(Double3.Dot(_places[place] - from, along) / length, 0, 1) : 0;
        nearest = from + (along * at);
        return (nearest - _places[place]).Length();
    }

    private Nearest[] FindNearest()
    {
        var nearest = new Nearest[_places.Length];
        Parallel.For(
            0,
            _places.Length,
            _parallel,
            () => new (double Far, int Bone)[_bones.Length],
            (place, _, order) =>
            {
                for (int bone = 0; bone < order.Length; bone++)
                    order[bone] = (Distance(place, bone, out Double3 _), bone);
                Array.Sort(order);
                foreach ((double far, int bone) in order)
                {
                    if (nearest[place].Count > 0 && far > nearest[place][0] * Same)
                        break;
                    if (Sees(place, bone))
                        nearest[place].Add(bone, (float)far);
                }

                return order;
            },
            _ => { }
        );
        // Then the ways round corners, for the bones that would be nearer and are not seen.
        InTurns(
            bone => WaysTo(bone, nearest),
            (bone, ways) =>
            {
                for (int place = 0; place < ways.Length; place++)
                {
                    if (float.IsFinite(ways[place]))
                        nearest[place].Add(bone, ways[place]);
                }
            }
        );
        // What hangs together with no bone, such as a button that floats, goes by the straight distance.
        for (int place = 0; place < nearest.Length; place++)
        {
            if (nearest[place].Count > 0)
                continue;
            _parallel.CancellationToken.ThrowIfCancellationRequested();
            for (int bone = 0; bone < _bones.Length; bone++)
                nearest[place].Add(bone, (float)Distance(place, bone, out Double3 _));
        }

        return nearest;
    }

    /// <summary>Whether the straight line from under the skin to a bone stays inside the figure.</summary>
    private bool Sees(int place, int bone)
    {
        double far = Distance(place, bone, out Double3 to);
        if (Double3.Dot(to - _places[place], _normals[place]) > 1e-9 * _height)
            return false;
        Double3 from = _places[place] - (_normals[place] * (_solid.Side * 0.6));
        int steps = (int)Math.Ceiling(far / _solid.Side * 2);
        for (int i = 1; i < steps; i++)
        {
            if (!_solid.Holds(from + ((to - from) * ((double)i / steps))))
                return false;
        }

        return true;
    }

    /// <summary>For each place that a bone does not see, though none that it sees is nearer, the way to it through the inside.</summary>
    private float[] WaysTo(int bone, Nearest[] nearest)
    {
        float[] ways = new float[_places.Length];
        Array.Fill(ways, float.PositiveInfinity);
        var wanted = new List<int>();
        for (int place = 0; place < ways.Length; place++)
        {
            Nearest seen = nearest[place];
            bool known = seen.Count > 0 && Distance(place, bone, out Double3 _) * Bent > seen[0] * Same;
            for (int i = 0; i < seen.Count; i++)
                known |= seen.Bone(i) == bone;
            if (!known)
                wanted.Add(place);
        }

        if (wanted.Count == 0)
            return ways;
        float[]? inside = _solid.Ways(_lines[bone].From, _lines[bone].To, _parallel.CancellationToken);
        if (inside is null)
            return ways;
        foreach (int place in wanted)
        {
            if (_solid.Inner(_places[place]) is int cube and >= 0 && float.IsFinite(inside[cube]))
                ways[place] = (float)(Math.Max(inside[cube], Distance(place, bone, out Double3 _)) * Bent);
        }

        return ways;
    }

    /// <summary>
    /// Does something large for each bone, some at once, and takes the results in the bones' order, so that neither the number
    /// of threads nor that of bones shows in the result or in the memory.
    /// </summary>
    private void InTurns(Func<int, float[]?> work, Action<int, float[]> take)
    {
        const int AtOnce = 8;
        for (int first = 0; first < _bones.Length; first += AtOnce)
        {
            float[]?[] made = new float[Math.Min(AtOnce, _bones.Length - first)][];
            Parallel.For(0, made.Length, _parallel, i => made[i] = work(first + i));
            for (int i = 0; i < made.Length; i++)
            {
                if (made[i] is float[] one)
                    take(first + i, one);
            }
        }
    }

    private JointInfluences[] Spread(Nearest[] nearest, int most)
    {
        double[] warmth = new double[_places.Length];
        double[] all = new double[_places.Length];
        for (int place = 0; place < all.Length; place++)
        {
            double near = Math.Max(nearest[place][0], 1e-3 * _height);
            // A place without a face, or with none that has an area, keeps the bones that are nearest.
            warmth[place] = Math.Max(_areas[place] * Strength / (near * near), 1e-12);
            all[place] = warmth[place];
            for (int i = _rows[place]; i < _rows[place + 1]; i++)
                all[place] += _flow[i];
        }

        var weights = new Nearest[_places.Length];
        InTurns(
            bone => Warm(bone, nearest, warmth, all),
            (bone, warm) =>
            {
                for (int place = 0; place < warm.Length; place++)
                {
                    // The largest first, as the list has the least first.
                    if (warm[place] >= Least)
                        weights[place].Add(bone, -warm[place]);
                }
            }
        );
        var influences = new JointInfluences[_places.Length];
        for (int place = 0; place < influences.Length; place++)
            influences[place] = Whole(weights[place], most);
        return [.. _placeOf.Select(place => influences[place])];
    }

    private static JointInfluences Whole(Nearest weights, int most)
    {
        int count = Math.Min(weights.Count, most);
        float sum = 0;
        for (int i = 0; i < count; i++)
            sum -= weights[i];
        return new JointInfluences(Bone(0), Bone(1), Bone(2), Bone(3), new Vector4(Share(0), Share(1), Share(2), Share(3)));

        ushort Bone(int i) => i < count ? (ushort)weights.Bone(i) : (ushort)0;
        float Share(int i) => i < count ? -weights[i] / sum : 0;
    }

    /// <summary>How warm each place is by one bone, or null when it is nowhere the nearest.</summary>
    private float[]? Warm(int bone, Nearest[] nearest, double[] warmth, double[] all)
    {
        int count = _places.Length;
        double[] heat = new double[count];
        double[] warm = new double[count];
        bool any = false;
        for (int place = 0; place < count; place++)
        {
            Nearest near = nearest[place];
            int sharing = 0;
            bool own = false;
            for (int i = 0; i < near.Count && near[i] <= near[0] * (float)Same; i++)
            {
                sharing++;
                own |= near.Bone(i) == bone;
            }

            if (!own)
                continue;
            any = true;
            heat[place] = warmth[place] / sharing;
            warm[place] = 1.0 / sharing;
        }

        if (!any)
            return null;
        // Conjugate gradients, each place measured by its own number: every row of the matrix has more on its diagonal than
        // beside it, so this always comes to rest.
        (double[] left, double[] way, double[] pushed) = (new double[count], new double[count], new double[count]);
        Push(warm, pushed, all);
        double begun = 0;
        for (int i = 0; i < count; i++)
        {
            left[i] = heat[i] - pushed[i];
            way[i] = left[i] / all[i];
            begun += heat[i] * heat[i] / all[i];
        }

        double off = Off();
        for (int turn = 0; turn < MostTurns && off > StillEnough * StillEnough * begun; turn++)
        {
            _parallel.CancellationToken.ThrowIfCancellationRequested();
            Push(way, pushed, all);
            double along = 0;
            for (int i = 0; i < count; i++)
                along += way[i] * pushed[i];
            double step = off / along;
            for (int i = 0; i < count; i++)
            {
                warm[i] += way[i] * step;
                left[i] -= pushed[i] * step;
            }

            double before = off;
            off = Off();
            for (int i = 0; i < count; i++)
                way[i] = (left[i] / all[i]) + (way[i] * (off / before));
        }

        return [.. warm.Select(value => (float)value)];

        double Off()
        {
            double sum = 0;
            for (int i = 0; i < count; i++)
                sum += left[i] * left[i] / all[i];
            return sum;
        }
    }

    private void Push(double[] values, double[] pushed, double[] all)
    {
        for (int place = 0; place < values.Length; place++)
        {
            double sum = all[place] * values[place];
            for (int i = _rows[place]; i < _rows[place + 1]; i++)
                sum -= _flow[i] * values[_to[i]];
            pushed[place] = sum;
        }
    }
}
