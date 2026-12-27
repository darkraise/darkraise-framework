using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Rigging;

/// <summary>The search behind <see cref="MotionFaults"/>.</summary>
/// <remarks>Every moment is looked at by itself and all are put together in their order, so the threads change nothing.</remarks>
[Experimental("DRMODEL001")]
internal sealed class MotionSearch
{
    /// <summary>A place is hidden when no more of the ways off its skin than these lead out of the figure.</summary>
    private const int HiddenRays = 4;

    private const int Rays = 48;

    // Lengths in dots.
    private const double OffTheSkin = 0.04;
    private const double PokingReach = 25;
    private const double LeastDepth = 0.4;

    private const double TornFactor = 3;

    /// <summary>A torn edge is at least so long, as a share of the figure's height.</summary>
    private const double TornLength = 0.01;

    /// <summary>An edge shorter than this share of the height counts as this long, or a point split in two would stretch without end.</summary>
    private const double ShortestEdge = 0.002;

    private const double MostStretch = 1e6;

    /// <summary>After so many triangles a loop over them looks at the stop.</summary>
    private const int TrianglesAStop = 10_000;

    /// <summary>The triangles that are looked at at one time, in all moments together, so that a huge model does not take the memory.</summary>
    private const int TrianglesAtOnce = 2_000_000;

    /// <summary>The neighbours of parts that a moment writes down; many parts in one place would take the memory.</summary>
    private const int MostNear = 1_000_000;

    private static readonly Vector3[] Spread = EvenRays.Of(Rays);

    /// <summary>A way along no axis, on which it is told whether a place is inside a part.</summary>
    private static readonly Vector3 Askew = Vector3.Normalize(new Vector3(0.317f, 0.871f, 0.375f));

    private readonly MovingSkin _skin;
    private readonly double _dot;
    private readonly CancellationToken _stop;
    private readonly double[] _area;
    private readonly double _surface;
    private readonly double _height;
    private readonly (int A, int B)[] _edges;

    /// <summary>The parts whose surface has no border, so that a place can be inside.</summary>
    private readonly bool[] _isClosed;

    /// <summary>For every point the part that hides it at rest, or -1.</summary>
    private readonly int[] _cover;

    /// <summary>For every point whether it is inside no closed part at rest.</summary>
    private readonly bool[] _isOutside;

    public MotionSearch(MovingSkin skin, double metresPerDot, CancellationToken stop)
    {
        _skin = skin;
        _dot = metresPerDot;
        _stop = stop;
        Vector3[] rest = skin.Rest.Positions;
        _area = AreaOfPoints(skin);
        _surface = _area.Sum();
        (float low, float high) = (float.PositiveInfinity, float.NegativeInfinity);
        for (int i = 0; i < rest.Length; i++)
        {
            if (skin.IsDrawn[i] && float.IsFinite(rest[i].Y))
                (low, high) = (Math.Min(low, rest[i].Y), Math.Max(high, rest[i].Y));
        }

        _height = high > low ? high - low : 0;
        (_edges, _isClosed) = EdgesOf(skin, stop);
        _cover = new int[rest.Length];
        _isOutside = new bool[rest.Length];
        Array.Fill(_cover, -1);
        if (skin.Names.Count < 2)
            return;
        var figure = new Posed(this, skin.Rest);
        Each(
            rest.Length,
            i =>
            {
                _cover[i] = CoverOf(figure, i);
                _isOutside[i] = figure.Around(i, 0) is null;
            }
        );
    }

    public MotionFaults Look(ModelAnimation clip)
    {
        (float start, float length) = MovingSkin.SpanOf(clip);
        const int Steps = MotionFaults.GroundMoments;
        const int Between = Steps / MotionFaults.Moments;
        var moments = new Moment[length > 0 ? Steps + 1 : 1];
        int atOnce = Math.Clamp(TrianglesAtOnce / Math.Max(_skin.Indices.Length / 3, 1), 1, Environment.ProcessorCount);
        Parallel.For(
            0,
            moments.Length,
            new ParallelOptions { CancellationToken = _stop, MaxDegreeOfParallelism = atOnce },
            m => moments[m] = LookAt(clip, start + (length * m / Steps), isWhole: m % Between == 0)
        );

        Vector3[] rest = _skin.Rest.Positions;
        IReadOnlyList<string> names = _skin.Names;
        (int Part, Torn Worst, double Time)[] torn =
        [
            .. moments
                .SelectMany(moment => moment.Torn.Select(part => (Part: part.Key, Worst: part.Value, moment.Time)))
                .GroupBy(part => part.Part)
                .Select(same => same.MaxBy(part => (part.Worst.Edges, part.Worst.Stretch)))
                .OrderByDescending(part => part.Worst.Edges)
                .ThenBy(part => part.Part),
        ];
        Moment[] grounded = [.. moments.Where(moment => float.IsFinite(moment.Lowest))];
        return new MotionFaults
        {
            Parts = names.Count,
            Surface = _surface,
            TornEdges = moments.Max(moment => moment.Torn.Values.Sum(part => part.Edges)),
            Torn =
            [
                .. torn.Select(part => new TornPart(
                    names[part.Part],
                    part.Worst.Edges,
                    part.Worst.Stretch,
                    (rest[_edges[part.Worst.Edge].A] + rest[_edges[part.Worst.Edge].B]) / 2,
                    part.Time
                )),
            ],
            LongestStretch = moments.Max(moment => moment.Longest),
            Lowest = grounded.Length == 0 ? default : HeightAt(grounded.MinBy(moment => moment.Lowest)!),
            Highest = grounded.Length == 0 ? default : HeightAt(grounded.MaxBy(moment => moment.Lowest)!),
            PokingShare = ShareOf(moments.Max(moment => moment.Poking.Values.Sum(met => met.Area))),
            Poking = MeetingsOf(moments, moment => moment.Poking),
            SinkingShare = ShareOf(moments.Max(moment => moment.Sinking.Values.Sum(met => met.Area))),
            Sinking = MeetingsOf(moments, moment => moment.Sinking),
        };

        static MotionHeight HeightAt(Moment moment) => new(moment.Lowest, moment.Time);
    }

    private double ShareOf(double area) => _surface > 0 ? area / _surface : 0;

    private PartMeeting[] MeetingsOf(Moment[] moments, Func<Moment, SortedDictionary<(int, int), Met>> of) =>
        [
            .. moments
                .SelectMany(moment => of(moment).Select(met => (Pair: met.Key, Met: met.Value, moment.Time)))
                .GroupBy(met => met.Pair)
                .Select(same =>
                {
                    (_, Met deepest, double time) = same.MaxBy(met => met.Met.Depth);
                    (int part, int other) = same.Key;
                    return new PartMeeting(
                        _skin.Names[part],
                        _skin.Names[other],
                        ShareOf(same.Max(met => met.Met.Area)),
                        deepest.Depth,
                        _skin.Rest.Positions[deepest.Point],
                        time
                    );
                })
                .OrderByDescending(met => met.Share),
        ];

    private Moment LookAt(ModelAnimation clip, float time, bool isWhole)
    {
        SkinPose pose = _skin.At(clip, time);
        var moment = new Moment { Time = time, Lowest = LowestOf(pose.Positions) };
        if (!isWhole)
            return moment;
        AddTorn(moment, pose.Positions);
        if (_skin.Names.Count < 2)
            return moment;

        var figure = new Posed(this, pose);
        var met = new (int Other, float Depth)[pose.Positions.Length];
        Each(met.Length, i => met[i] = _cover[i] >= 0 ? (_cover[i], PokesOut(figure, i, _cover[i])) : default);
        Add(moment.Poking, met);
        Each(met.Length, i => met[i] = _isOutside[i] ? figure.Around(i, (float)(LeastDepth * _dot)) ?? default : default);
        Add(moment.Sinking, met);
        return moment;
    }

    /// <summary>Adds the points that met another part by some depth.</summary>
    private void Add(SortedDictionary<(int, int), Met> to, (int Other, float Depth)[] met)
    {
        for (int i = 0; i < met.Length; i++)
        {
            if (!(met[i].Depth > 0))
                continue;
            (int, int) pair = (_skin.PartOf[i], met[i].Other);
            Met before = to.GetValueOrDefault(pair);
            to[pair] =
                met[i].Depth > before.Depth
                    ? new Met(before.Area + _area[i], met[i].Depth, i)
                    : before with
                    {
                        Area = before.Area + _area[i],
                    };
        }
    }

    private float LowestOf(Vector3[] positions)
    {
        float lowest = float.PositiveInfinity;
        for (int i = 0; i < positions.Length; i++)
        {
            if (_skin.IsDrawn[i] && positions[i].Y < lowest)
                lowest = positions[i].Y;
        }

        return lowest;
    }

    private void AddTorn(Moment moment, Vector3[] positions)
    {
        Vector3[] rest = _skin.Rest.Positions;
        for (int e = 0; e < _edges.Length; e++)
        {
            (int a, int b) = _edges[e];
            double now = Vector3.Distance(positions[a], positions[b]);
            if (now <= TornLength * _height)
                continue;
            double before = Vector3.Distance(rest[a], rest[b]);
            double stretch = now / Math.Max(before, ShortestEdge * _height);
            // A place that is no number is torn off for good.
            stretch = stretch < MostStretch ? stretch : MostStretch;
            moment.Longest = Math.Max(moment.Longest, stretch);
            if (now <= TornFactor * before)
                continue;
            int part = _skin.PartOf[a];
            Torn torn = moment.Torn.GetValueOrDefault(part);
            moment.Torn[part] =
                stretch > torn.Stretch ? new Torn(torn.Edges + 1, stretch, e) : torn with { Edges = torn.Edges + 1 };
        }
    }

    /// <summary>The part a point's normal meets first, however far off, when it hides the point from almost everybody, else -1.</summary>
    private int CoverOf(Posed rest, int point)
    {
        if (!_skin.IsDrawn[point])
            return -1;
        (Vector3 from, Vector3 normal) = rest.OffSkin(point, OffTheSkin);
        if (rest.Whole.Raycast(from, Beside(normal)) is not SurfaceHit hit)
            return -1;
        int part = _skin.PartOf[_skin.Indices[hit.Triangle * 3]];
        return part != _skin.PartOf[point] && !rest.IsSeen(point, HiddenRays) ? part : -1;
    }

    /// <summary>How far a point stands outside the part that hid it at rest, or 0 when it does not or cannot be seen.</summary>
    private float PokesOut(Posed now, int point, int cover)
    {
        MeshSurfaceIndex over = now.Part(cover);
        (Vector3 from, Vector3 normal) = now.OffSkin(point, OffTheSkin);
        if (over.Raycast(from, Beside(normal)) is not null)
            return 0;
        (from, _) = now.OffSkin(point, -OffTheSkin);
        if (over.Raycast(from, -Beside(normal), (float)(PokingReach * _dot)) is not SurfaceHit hit)
            return 0;
        if (!(hit.Distance > LeastDepth * _dot) || !now.IsSeen(point, 0))
            return 0;
        // Straight in may be a long way through the other part; what is told is how far the point is off it.
        return over.Closest(from)?.Distance ?? hit.Distance;
    }

    /// <summary>
    /// A hair's breadth beside a normal: two round parts about one axis have their edges in line, and a ray that runs
    /// along such a line can slip between two triangles.
    /// </summary>
    private static Vector3 Beside(Vector3 normal) => normal + (Askew * 0.01f);

    private void Each(int count, Action<int> look) =>
        Parallel.For(0, count, new ParallelOptions { CancellationToken = _stop }, look);

    /// <summary>For every point a third of the triangles round it, in square metres.</summary>
    private static double[] AreaOfPoints(MovingSkin skin)
    {
        var area = new double[skin.PartOf.Length];
        Vector3[] at = skin.Rest.Positions;
        uint[] indices = skin.Indices;
        for (int t = 0; t < indices.Length; t += 3)
        {
            (uint a, uint b, uint c) = (indices[t], indices[t + 1], indices[t + 2]);
            double third = Vector3.Cross(at[b] - at[a], at[c] - at[a]).Length() / 6;
            if (!double.IsFinite(third))
                continue;
            area[a] += third;
            area[b] += third;
            area[c] += third;
        }

        return area;
    }

    /// <summary>
    /// Every edge once, and one between each two points of a body that lie at the same place, since the seam of a texture
    /// tears too; and which parts are closed: each edge used as often one way as the other.
    /// </summary>
    private static ((int A, int B)[] Edges, bool[] IsClosed) EdgesOf(MovingSkin skin, CancellationToken stop)
    {
        var isClosed = new bool[skin.Names.Count];
        var edges = new List<long>(skin.Indices.Length);
        var places = new Dictionary<Vector3, uint>();
        // By pairs and not by the edges' own numbers: a long's hash is that of its halves laid over each other, which is the
        // same for most edges, since neighbours have numbers next to each other.
        var ways = new Dictionary<(uint Low, uint High), Way>();
        var first = new Dictionary<(uint Place, uint Body), uint>();
        // The body each point belongs to, as a chain that ends at the body's first point.
        uint[] next = [.. Enumerable.Range(0, skin.PartOf.Length).Select(point => (uint)point)];
        for (int part = 0; part < isClosed.Length; part++)
        {
            places.Clear();
            ways.Clear();
            first.Clear();
            ReadOnlySpan<uint> its = skin.IndicesOf(part).Span;
            for (int t = 0; t < its.Length; t += 3)
            {
                if (t % (3 * TrianglesAStop) == 0)
                    stop.ThrowIfCancellationRequested();
                for (int side = 0; side < 3; side++)
                {
                    (uint a, uint b) = (its[t + side], its[t + ((side + 1) % 3)]);
                    Join(a, b);
                    (uint placeA, uint placeB) = (PlaceOf(a), PlaceOf(b));
                    if (placeA == placeB)
                        continue;
                    edges.Add(KeyOf(a, b));
                    (uint, uint) key = (Math.Min(placeA, placeB), Math.Max(placeA, placeB));
                    ways[key] = ways.GetValueOrDefault(key).With(a, b, isUp: placeA < placeB);
                }
            }

            // Two skins that meet along an edge are one body when no third is there: two bodies that touch there have four.
            foreach (Way way in ways.Values)
            {
                if (way.Uses != 2)
                    continue;
                Join(way.Low, way.OtherLow);
                Join(way.High, way.OtherHigh);
            }

            for (int i = 0; i < its.Length; i++)
            {
                if (i % (3 * TrianglesAStop) == 0)
                    stop.ThrowIfCancellationRequested();
                (uint, uint) place = (PlaceOf(its[i]), BodyOf(its[i]));
                if (!first.TryAdd(place, its[i]) && first[place] != its[i])
                    edges.Add(KeyOf(first[place], its[i]));
            }

            isClosed[part] = its.Length > 0 && ways.Values.All(way => way.Ups * 2 == way.Uses);
        }

        edges.Sort();
        var once = new List<(int, int)>(edges.Count / 2);
        for (int e = 0; e < edges.Count; e++)
        {
            if (e == 0 || edges[e] != edges[e - 1])
                once.Add(((int)(edges[e] >> 32), (int)(edges[e] & 0xFFFFFFFF)));
        }

        return ([.. once], isClosed);

        uint PlaceOf(uint point)
        {
            places.TryAdd(skin.Unposed[point], point);
            return places[skin.Unposed[point]];
        }

        uint BodyOf(uint point)
        {
            while (next[point] != point)
                point = next[point] = next[next[point]];
            return point;
        }

        void Join(uint a, uint b)
        {
            (a, b) = (BodyOf(a), BodyOf(b));
            next[Math.Max(a, b)] = Math.Min(a, b);
        }

        static long KeyOf(uint a, uint b) => ((long)Math.Min(a, b) << 32) | Math.Max(a, b);
    }

    /// <summary>
    /// An edge between two places: how many triangles use it, how many of them from its lower place up, and the points the
    /// first two of them have at its lower and its higher place.
    /// </summary>
    private readonly record struct Way(int Uses, int Ups, uint Low, uint High, uint OtherLow, uint OtherHigh)
    {
        public Way With(uint a, uint b, bool isUp)
        {
            (uint low, uint high) = isUp ? (a, b) : (b, a);
            Way more = this with { Uses = Uses + 1, Ups = Ups + (isUp ? 1 : 0) };
            return Uses switch
            {
                0 => more with { Low = low, High = high },
                1 => more with { OtherLow = low, OtherHigh = high },
                _ => more,
            };
        }
    }

    /// <summary>The figure at one moment, ready to be asked for what is where. An index is made when it is first needed.</summary>
    private sealed class Posed
    {
        private readonly MotionSearch _search;
        private readonly SkinPose _pose;
        private readonly Lazy<MeshSurfaceIndex> _whole;
        private readonly Lazy<MeshSurfaceIndex>[] _parts;

        /// <summary>
        /// For every part the closed ones whose box meets its own; all closed ones, itself too, once <see cref="MostNear"/>
        /// are written down, which only takes longer.
        /// </summary>
        private readonly int[][] _near;
        private readonly (Vector3 Low, Vector3 High)[] _boxes;

        public Posed(MotionSearch search, SkinPose pose)
        {
            _search = search;
            _pose = pose;
            MovingSkin skin = search._skin;
            _whole = new(() => MeshSurfaceIndex.Build(pose.Positions, skin.Indices));
            _parts =
            [
                .. Enumerable
                    .Range(0, skin.Names.Count)
                    .Select(part => new Lazy<MeshSurfaceIndex>(() =>
                        MeshSurfaceIndex.Build(pose.Positions, skin.IndicesOf(part))
                    )),
            ];
            _boxes = new (Vector3, Vector3)[_parts.Length];
            Array.Fill(_boxes, (new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity)));
            foreach (uint index in skin.Indices)
            {
                ref (Vector3 Low, Vector3 High) box = ref _boxes[skin.PartOf[index]];
                Vector3 at = pose.Positions[index];
                box = (Vector3.Min(box.Low, at), Vector3.Max(box.High, at));
            }

            int[] closed = [.. Enumerable.Range(0, _parts.Length).Where(part => search._isClosed[part])];
            _near = new int[_parts.Length][];
            int written = 0;
            for (int part = 0; part < _near.Length; part++)
            {
                search._stop.ThrowIfCancellationRequested();
                (Vector3 Low, Vector3 High) own = _boxes[part];
                _near[part] = written < MostNear ? [.. closed.Where(other => other != part && Meet(own, _boxes[other]))] : closed;
                written += written < MostNear ? _near[part].Length : 0;
            }
        }

        public MeshSurfaceIndex Whole => _whole.Value;

        public MeshSurfaceIndex Part(int part) => _parts[part].Value;

        /// <summary>A place so many dots off a point's skin, and the way off it.</summary>
        public (Vector3 From, Vector3 Normal) OffSkin(int point, double dots)
        {
            Vector3 normal = _pose.Normals[point];
            return (_pose.Positions[point] + (normal * (float)(dots * _search._dot)), normal);
        }

        /// <summary>Whether more than <paramref name="most"/> of the ways off a point's skin lead out of the figure.</summary>
        public bool IsSeen(int point, int most)
        {
            (Vector3 from, Vector3 normal) = OffSkin(point, OffTheSkin);
            if (normal == default || !EditTools.IsFinite(from))
                return false;
            (Vector3 side, Vector3 other) = EvenRays.Across(normal);
            int free = 0;
            foreach (Vector3 ray in Spread)
            {
                Vector3 way = (side * ray.X) + (other * ray.Y) + (normal * ray.Z);
                if (Whole.Meets(from, way, float.MaxValue, float.MaxValue) == 0 && ++free > most)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// The closed part a point is inside of, at least <paramref name="least"/> metres deep, and how deep; the one it is
        /// deepest in when there are several, null when there is none.
        /// </summary>
        public (int Other, float Depth)? Around(int point, float least)
        {
            if (!_search._skin.IsDrawn[point])
                return null;
            Vector3 at = _pose.Positions[point];
            (int Other, float Depth)? found = null;
            int own = _search._skin.PartOf[point];
            foreach (int other in _near[own])
            {
                (Vector3 low, Vector3 high) = _boxes[other];
                if (other == own || Vector3.Clamp(at, low, high) != at)
                    continue;
                // What is met from behind first was not entered.
                if (Part(other).Raycast(at, Askew) is not SurfaceHit hit || Vector3.Dot(hit.Normal, Askew) <= 0)
                    continue;
                if (Part(other).Closest(at) is SurfaceHit skin && skin.Distance > least && skin.Distance > (found?.Depth ?? -1))
                    found = (other, skin.Distance);
            }

            return found;
        }

        private static bool Meet((Vector3 Low, Vector3 High) a, (Vector3 Low, Vector3 High) b) =>
            a.Low.X <= b.High.X
            && b.Low.X <= a.High.X
            && a.Low.Y <= b.High.Y
            && b.Low.Y <= a.High.Y
            && a.Low.Z <= b.High.Z
            && b.Low.Z <= a.High.Z;
    }

    private sealed class Moment
    {
        public required float Time { get; init; }

        /// <summary>The height of the lowest point.</summary>
        public required float Lowest { get; init; }

        public double Longest { get; set; } = 1;

        /// <summary>By part.</summary>
        public Dictionary<int, Torn> Torn { get; } = [];

        /// <summary>By the part that comes through and the one it comes through.</summary>
        public SortedDictionary<(int, int), Met> Poking { get; } = [];

        /// <summary>By the part that sinks and the one it sinks into.</summary>
        public SortedDictionary<(int, int), Met> Sinking { get; } = [];
    }

    private readonly record struct Torn(int Edges, double Stretch, int Edge);

    private readonly record struct Met(double Area, double Depth, int Point);
}
