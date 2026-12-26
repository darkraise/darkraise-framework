using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Models.Building;

/// <summary>
/// The space around the pieces of a melt, cut into cells: at every corner of a cell the distance to the nearest skin,
/// below 0 inside, softly joined where two pieces meet. <see cref="Skin"/> is where the distance is 0.
/// </summary>
[Experimental("DRMODEL001")]
internal sealed class MeltField
{
    private readonly double _size;
    private readonly double _join;
    private readonly double _band;
    private readonly Spot _start;
    private readonly int _x;
    private readonly int _y;
    private readonly int _r;
    private readonly float[] _distances;

    public MeltField(IReadOnlyList<Surface> pieces, double size, double join)
    {
        (_size, _join, _band) = (size, join, BandOf(size, join));
        (_start, double x, double y, double r) = Measure(pieces, size, join);
        (_x, _y, _r) = ((int)x, (int)y, (int)r);
        _distances = new float[_x * _y * _r];
        Array.Fill(_distances, (float)_band);
    }

    /// <summary>The cells the field of these pieces has.</summary>
    public static double CellsOf(IReadOnlyList<Surface> pieces, double size, double join)
    {
        (_, double x, double y, double r) = Measure(pieces, size, join);
        return x * y * r;
    }

    /// <summary>Joins a closed piece to the field.</summary>
    public void Add(Surface piece, CancellationToken cancellationToken)
    {
        if (piece.Places.Length == 0)
            return;
        Box all = BoxOf(piece.Places);
        (int fromX, int fromY, int fromR) = (
            From(all.Least.X, _start.X),
            From(all.Least.Y, _start.Y),
            From(all.Least.R, _start.R)
        );
        int wideX = To(all.Most.X, _start.X, _x) - fromX + 1;
        int wideY = To(all.Most.Y, _start.Y, _y) - fromY + 1;
        int wideR = To(all.Most.R, _start.R, _r) - fromR + 1;
        Spot start = _start + (new Spot(fromX, fromY, fromR) * _size);

        var near = new float[wideX * wideY * wideR];
        Array.Fill(near, (float)_band);
        // Where a line along x goes through the skin: the cell behind it, twice, and 1 more where it goes out.
        var crossings = new List<long>();
        int done = 0;
        foreach ((int a, int b, int c) in piece.Triangles())
        {
            if (done++ % 256 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            Near(a, b, c);
            Cross(a, b, c);
        }

        crossings.Sort();
        int next = 0;
        for (int line = 0; line < wideY * wideR; line++)
        {
            if (line % 256 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            int own = (((((line / wideY) + fromR) * _y) + (line % wideY) + fromY) * _x) + fromX;
            int inside = 0;
            for (int x = 0; x < wideX; x++)
            {
                int cell = (line * wideX) + x;
                for (; next < crossings.Count && crossings[next] >> 1 == cell; next++)
                    inside += (crossings[next] & 1) == 0 ? 1 : -1;
                _distances[own + x] = Join(_distances[own + x], inside != 0 ? -near[cell] : near[cell]);
            }
        }

        // Writes the distance to a triangle into the cells near it, line by line, each only where the plane is near.
        void Near(int first, int second, int third)
        {
            Spot a = piece.Places[first] - start;
            Spot b = piece.Places[second] - start;
            Spot c = piece.Places[third] - start;
            Spot facing = Spot.Outward(a, b, c).Unit();
            if (facing == default)
                return;
            Box box = BoxOf([a, b, c]);
            double plane = Spot.Dot(facing, a);
            for (int r = From(box.Least.R, 0); r <= To(box.Most.R, 0, wideR); r++)
            for (int y = From(box.Least.Y, 0); y <= To(box.Most.Y, 0, wideY); y++)
            {
                double rest = plane - (facing.Y * y * _size) - (facing.R * r * _size);
                (double least, double most) = (box.Least.X - _band, box.Most.X + _band);
                if (Math.Abs(facing.X) > 1e-6)
                {
                    double reach = _band / Math.Abs(facing.X);
                    least = Math.Max(least, (rest / facing.X) - reach);
                    most = Math.Min(most, (rest / facing.X) + reach);
                }
                else if (Math.Abs(rest) > _band)
                {
                    continue;
                }

                int line = ((r * wideY) + y) * wideX;
                int last = Math.Min(wideX - 1, (int)Math.Floor(most / _size));
                for (int x = Math.Max(0, (int)Math.Ceiling(least / _size)); x <= last; x++)
                {
                    double distance = DistanceTo(a, b, c, new Spot(x, y, r) * _size);
                    if (distance < near[line + x])
                        near[line + x] = (float)distance;
                }
            }
        }

        void Cross(int a, int b, int c)
        {
            Box box = BoxOf([piece.Places[a] - start, piece.Places[b] - start, piece.Places[c] - start]);
            for (int r = Math.Max(0, (int)Math.Ceiling(box.Least.R / _size)); r <= (int)(box.Most.R / _size); r++)
            for (int y = Math.Max(0, (int)Math.Ceiling(box.Least.Y / _size)); y <= (int)(box.Most.Y / _size); y++)
            {
                (double atA, int sideA) = SideOf(b, c, y * _size, r * _size);
                (double atB, int sideB) = SideOf(c, a, y * _size, r * _size);
                (double atC, int sideC) = SideOf(a, b, y * _size, r * _size);
                double sum = atA + atB + atC;
                if (sideA != sideB || sideB != sideC || sum == 0)
                    continue;
                double x = ((atA * piece.Places[a].X) + (atB * piece.Places[b].X) + (atC * piece.Places[c].X)) / sum - start.X;
                int behind = Math.Clamp((int)Math.Floor(x / _size) + 1, 0, wideX - 1);
                crossings.Add(((((((long)r * wideY) + y) * wideX) + behind) << 1) | (sideA > 0 ? 0L : 1L));
            }
        }

        // On which side of an edge a line along x passes. Both triangles of an edge get the same answer, turned round, and
        // a line through the edge itself is taken as a little beside it, so that none slips through and none counts twice.
        (double At, int Side) SideOf(int from, int to, double y, double r)
        {
            int turn = from < to ? 1 : -1;
            Spot p = piece.Places[Math.Min(from, to)] - start;
            Spot q = piece.Places[Math.Max(from, to)] - start;
            double at = ((q.Y - p.Y) * (r - p.R)) - ((q.R - p.R) * (y - p.Y));
            double side = at != 0 ? at : (q.R != p.R ? p.R - q.R : q.Y - p.Y);
            return (at * turn, Math.Sign(side) * turn);
        }
    }

    /// <summary>The closed skin where the distance is 0, each cell cut into six tetrahedra.</summary>
    /// <exception cref="ModelLimitExceededException">It would have more than <paramref name="mostPoints"/> points.</exception>
    public MeltSkin Skin(long mostPoints, CancellationToken cancellationToken)
    {
        var places = new List<Spot>();
        var corners = new List<uint>();
        var numbers = new Dictionary<long, uint>();
        Span<float> values = stackalloc float[8];
        for (int r = 0; r + 1 < _r; r++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int y = 0; y + 1 < _y; y++)
            for (int x = 0; x + 1 < _x; x++)
            {
                int inside = 0;
                for (int corner = 0; corner < 8; corner++)
                {
                    values[corner] = _distances[CellAt(x, y, r, corner)];
                    inside |= values[corner] < 0 ? 1 << corner : 0;
                }

                if (inside is 0 or 255)
                    continue;
                foreach ((int low, int high) in MeltCell.Cuts[inside])
                    corners.Add(PointOn(x, y, r, low, high, values));
            }
        }

        return new MeltSkin([.. places], corners);

        uint PointOn(int x, int y, int r, int low, int high, ReadOnlySpan<float> at)
        {
            long key = ((long)CellAt(x, y, r, low) << 3) | (uint)(high ^ low);
            if (numbers.TryGetValue(key, out uint number))
                return number;
            if (places.Count >= mostPoints)
                throw new ModelLimitExceededException(
                    $"a melt's skin has more than {mostPoints} points before it is brought down: give it a larger size"
                );
            // A little off the corners, so that no two points fall into one.
            double share = Math.Clamp(at[low] / ((double)at[low] - at[high]), 0.02, 0.98);
            Spot from = MeltCell.CornerAt(low) + new Spot(x, y, r);
            Spot to = MeltCell.CornerAt(high) + new Spot(x, y, r);
            number = (uint)places.Count;
            numbers.Add(key, number);
            places.Add(_start + ((from + ((to - from) * share)) * _size));
            return number;
        }
    }

    private int CellAt(int x, int y, int r, int corner) =>
        ((((r + (corner >> 2)) * _y) + y + ((corner >> 1) & 1)) * _x) + x + (corner & 1);

    // How far from a skin distances are told: farther than a join reaches and a cell is wide.
    private static double BandOf(double size, double join) => (1.5 * join) + (2 * size);

    private static (Spot Start, double X, double Y, double R) Measure(IReadOnlyList<Surface> pieces, double size, double join)
    {
        double rim = BandOf(size, join) + size;
        Box box = BoxOf([
            .. pieces
                .Where(piece => piece.Places.Length > 0)
                .Select(piece => BoxOf(piece.Places))
                .SelectMany(b => new[] { b.Least, b.Most }),
        ]);
        Spot wide = box.Most - box.Least;
        // Typed measures are round numbers: a little aside, hardly a corner of a cell lies straight on an edge.
        return (
            box.Least - new Spot(rim, rim, rim) + (new Spot(0.0137, 0.0271, 0.0419) * size),
            Math.Ceiling((wide.X + (2 * rim)) / size) + 1,
            Math.Ceiling((wide.Y + (2 * rim)) / size) + 1,
            Math.Ceiling((wide.R + (2 * rim)) / size) + 1
        );
    }

    /// <summary>The first cell within the band of a measure.</summary>
    private int From(double least, double start) => Math.Max(0, (int)Math.Ceiling((least - start - _band) / _size));

    /// <summary>The last cell within the band of a measure.</summary>
    private int To(double most, double start, int count) => Math.Min(count - 1, (int)Math.Floor((most - start + _band) / _size));

    /// <summary>The nearer of two distances, less where both are near.</summary>
    private float Join(float a, float b)
    {
        double both = _join - Math.Abs(a - b);
        double least = Math.Min(a, b);
        return (float)(both > 0 ? least - (both * both / (4 * _join)) : least);
    }

    private static Box BoxOf(ReadOnlySpan<Spot> places)
    {
        if (places.IsEmpty)
            return default;
        (Spot least, Spot most) = (places[0], places[0]);
        foreach (Spot p in places)
        {
            least = new Spot(Math.Min(least.X, p.X), Math.Min(least.Y, p.Y), Math.Min(least.R, p.R));
            most = new Spot(Math.Max(most.X, p.X), Math.Max(most.Y, p.Y), Math.Max(most.R, p.R));
        }

        return new Box(least, most);
    }

    /// <summary>How far a point lies from a triangle.</summary>
    private static double DistanceTo(Spot a, Spot b, Spot c, Spot p)
    {
        Spot ab = b - a;
        Spot ac = c - a;
        Spot ap = p - a;
        double d1 = Spot.Dot(ab, ap);
        double d2 = Spot.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0)
            return ap.Length;
        Spot bp = p - b;
        double d3 = Spot.Dot(ab, bp);
        double d4 = Spot.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3)
            return bp.Length;
        double vc = (d1 * d4) - (d3 * d2);
        if (vc <= 0 && d1 >= 0 && d3 <= 0)
            return (ap - (ab * (d1 / (d1 - d3)))).Length;
        Spot cp = p - c;
        double d5 = Spot.Dot(ab, cp);
        double d6 = Spot.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6)
            return cp.Length;
        double vb = (d5 * d2) - (d1 * d6);
        if (vb <= 0 && d2 >= 0 && d6 <= 0)
            return (ap - (ac * (d2 / (d2 - d6)))).Length;
        double va = (d3 * d6) - (d5 * d4);
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
            return (bp - ((c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6))))).Length;
        double all = 1 / (va + vb + vc);
        return (ap - (ab * (vb * all)) - (ac * (vc * all))).Length;
    }

    private readonly record struct Box(Spot Least, Spot Most);
}

/// <summary>How a skin goes through a cell, for every choice of corners that lie inside.</summary>
[Experimental("DRMODEL001")]
internal static class MeltCell
{
    // A corner's number has a bit each for x, y and r. The six tetrahedra all hold the way from corner 0 to corner 7 and
    // go round it, so that neighbouring cells cut the side they share alike.
    private static readonly int[][] Tetrahedra =
    [
        [0, 1, 3, 7],
        [0, 1, 5, 7],
        [0, 2, 3, 7],
        [0, 2, 6, 7],
        [0, 4, 5, 7],
        [0, 4, 6, 7],
    ];

    /// <summary>
    /// For a set of corners inside, as bits, the triangles of the skin: three points each, every one on the way between
    /// two corners, the one with the lower number first.
    /// </summary>
    public static (int Low, int High)[][] Cuts { get; } = [.. Enumerable.Range(0, 256).Select(CutsOf)];

    public static Spot CornerAt(int corner) => new(corner & 1, (corner >> 1) & 1, corner >> 2);

    private static (int Low, int High)[] CutsOf(int inside)
    {
        var cuts = new List<(int, int)>();
        foreach (int[] tetrahedron in Tetrahedra)
        {
            int[] within = [.. tetrahedron.Where(corner => (inside >> corner & 1) != 0)];
            int[] beyond = [.. tetrahedron.Where(corner => (inside >> corner & 1) == 0)];
            if (within.Length == 0 || beyond.Length == 0)
                continue;
            (int, int)[] points = (within.Length, beyond.Length) switch
            {
                (1, _) => [.. beyond.Select(corner => (within[0], corner))],
                (_, 1) => [.. within.Select(corner => (corner, beyond[0]))],
                _ => [(within[0], beyond[0]), (within[0], beyond[1]), (within[1], beyond[1]), (within[1], beyond[0])],
            };
            Spot outwards = MiddleOf(beyond) - MiddleOf(within);
            Spot[] at = [.. points.Select(point => MiddleOf([point.Item1, point.Item2]))];
            if (Spot.Dot(Spot.Outward(at[0], at[1], at[2]), outwards) < 0)
                Array.Reverse(points);
            for (int i = 2; i < points.Length; i++)
                foreach ((int a, int b) in new[] { points[0], points[i - 1], points[i] })
                    cuts.Add((Math.Min(a, b), Math.Max(a, b)));
        }

        return [.. cuts];
    }

    private static Spot MiddleOf(int[] corners) =>
        corners.Aggregate(default(Spot), (sum, corner) => sum + CornerAt(corner)) * (1.0 / corners.Length);
}

/// <summary>A closed skin of triangles.</summary>
/// <param name="places">Its points.</param>
/// <param name="corners">Three points for each triangle, wound outwards.</param>
[Experimental("DRMODEL001")]
internal sealed class MeltSkin(Spot[] places, List<uint> corners)
{
    public Spot[] Places { get; private set; } = places;

    public List<uint> Corners => corners;

    /// <summary>
    /// Moves every point towards the middle of its neighbours and then, a little farther, away from it: the steps of the
    /// cells go, and thin fingers do not get thinner.
    /// </summary>
    public void Smooth(int times, CancellationToken cancellationToken)
    {
        for (int i = 0; i < times; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Move(0.5);
            Move(-0.53);
        }
    }

    private void Move(double by)
    {
        var sums = new Spot[Places.Length];
        var counts = new int[Places.Length];
        for (int i = 0; i < corners.Count; i++)
        {
            // Closed: each way between two neighbours is walked once in each direction.
            uint next = corners[i - (i % 3) + ((i + 1) % 3)];
            sums[corners[i]] += Places[next];
            counts[corners[i]]++;
        }

        var moved = new Spot[Places.Length];
        for (int i = 0; i < moved.Length; i++)
            moved[i] = Places[i] + (((sums[i] * (1.0 / counts[i])) - Places[i]) * by);
        Places = moved;
    }
}
