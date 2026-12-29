using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>
/// The room a mesh takes up, in cubes of one size: its shell, and all that no way from outside reaches without crossing the
/// shell. It holds for a mesh in many pieces, with faces turned about or holes smaller than a cube.
/// </summary>
[Experimental("DRMODEL001")]
internal sealed class SolidGrid
{
    // The free cubes round the mesh, so that what is outside hangs together.
    private const int Rim = 2;

    // One cube with its rim, and a few more, so that cubes that grow come to an end.
    private const int LeastCubes = 1_000;

    // Any place of the shell is then less than half a cube from one that is marked, so that no way of neighbours by their
    // sides gets through.
    private const double Step = 0.55;

    private readonly byte[] _is;
    private readonly Double3 _low;
    private int[]? _numbers;
    private int[] _inner = [];

    private SolidGrid(double side, Double3 low, int wide, int deep, int high) =>
        (Side, _low, Wide, Deep, High, _is) = (side, low, wide, deep, high, new byte[(long)wide * deep * high]);

    public double Side { get; }

    public int Wide { get; }

    public int Deep { get; }

    public int High { get; }

    /// <summary>The cubes of a mesh.</summary>
    /// <param name="mesh">The mesh; one point at least.</param>
    /// <param name="side">The side of a cube in metres; larger when there would be too many.</param>
    /// <param name="most">How many there may be; never fewer than hold the rim.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public static SolidGrid Of(PolygonMesh mesh, double side, int most, CancellationToken cancellationToken)
    {
        (Vector3 from, Vector3 to) = mesh.Bounds();
        (Double3 low, Double3 size) = (new Double3(from), new Double3(to) - new Double3(from));
        while (Along(size.X) * Along(size.Y) * Along(size.Z) > Math.Max(most, LeastCubes))
            side *= 1.1;
        var grid = new SolidGrid(
            side,
            low - (new Double3(Rim, Rim, Rim) * side),
            (int)Along(size.X),
            (int)Along(size.Y),
            (int)Along(size.Z)
        );
        grid.Shell(mesh, cancellationToken);
        grid.Flood(cancellationToken);
        return grid;

        double Along(double length) => Math.Floor(length / side) + 1 + (2 * Rim);
    }

    /// <summary>Whether a place lies in the mesh or on its shell.</summary>
    public bool Holds(Double3 at) => Cube(at) is int cube and >= 0 && _is[cube] != Outside;

    /// <summary>The number of the cube of the mesh that a place lies in, among those alone, or -1.</summary>
    public int Inner(Double3 at) => Cube(at) is int cube and >= 0 ? Numbers()[cube] : -1;

    /// <summary>
    /// For each cube of the mesh the shortest way to a line that does not leave the mesh, in metres; without end where there is
    /// none. Null when the line is nowhere in the mesh.
    /// </summary>
    /// <param name="from">Where the line begins.</param>
    /// <param name="to">Where it ends.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public float[]? Ways(Double3 from, Double3 to, CancellationToken cancellationToken)
    {
        int[] numbers = Numbers();
        float[] ways = new float[_inner.Length];
        Array.Fill(ways, float.PositiveInfinity);
        var next = new PriorityQueue<int, float>();
        // A bone may lie very far out, and only what of its line is near the cubes is of interest.
        double steps = Math.Max(1, Math.Ceiling((to - from).Length() / Side * 2));
        (double begin, double end) = Near(from, to - from);
        (double first, double last) = (Math.Floor(begin * steps), Math.Ceiling(end * steps));
        for (int i = 0; first + i <= last; i++)
        {
            if ((i & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            Double3 at = from + ((to - from) * ((first + i) / steps));
            for (int near = 0; near < 27; near++)
            {
                var beside = new Double3((near % 3) - 1, (near / 3 % 3) - 1, (near / 9) - 1);
                if (Cube(at + (beside * Side)) is int cube and >= 0 && numbers[cube] is int inner and >= 0 && ways[inner] > 0)
                {
                    ways[inner] = 0;
                    next.Enqueue(inner, 0);
                }
            }
        }

        if (next.Count == 0)
            return null;
        // The rim is free of the mesh, so a cube of it has all its neighbours.
        Span<(int Off, float Far)> neighbours = stackalloc (int, float)[26];
        int count = 0;
        for (int near = 0; near < 27; near++)
        {
            (int x, int y, int z) = ((near % 3) - 1, (near / 3 % 3) - 1, (near / 9) - 1);
            if ((x, y, z) != (0, 0, 0))
                neighbours[count++] = (Number(x, y, z), (float)(Side * Math.Sqrt((x * x) + (y * y) + (z * z))));
        }

        int done = 0;
        while (next.TryDequeue(out int at, out float far))
        {
            if ((++done & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (far > ways[at])
                continue;
            int cube = _inner[at];
            foreach ((int off, float more) in neighbours)
            {
                if (numbers[cube + off] is int other and >= 0 && far + more < ways[other])
                {
                    ways[other] = far + more;
                    next.Enqueue(other, far + more);
                }
            }
        }

        return ways;
    }

    /// <summary>The part of a line that lies in the cubes or less than two beside them, in shares of the line; an end before
    /// its beginning when none does.</summary>
    private (double Begin, double End) Near(Double3 from, Double3 way)
    {
        (double begin, double end) = (0, 1);
        Hold(from.X - _low.X, way.X, Wide);
        Hold(from.Y - _low.Y, way.Y, Deep);
        Hold(from.Z - _low.Z, way.Z, High);
        return (begin, end);

        void Hold(double at, double along, int cubes)
        {
            (double low, double high) = (-2 * Side, (cubes + 2) * Side);
            if (along == 0)
            {
                if (at < low || at > high)
                    end = -1;
                return;
            }

            (double one, double other) = ((low - at) / along, (high - at) / along);
            (begin, end) = (Math.Max(begin, Math.Min(one, other)), Math.Min(end, Math.Max(one, other)));
        }
    }

    /// <summary>The numbers of the cubes of the mesh, counted once; -1 for one that is outside.</summary>
    private int[] Numbers()
    {
        lock (_is)
        {
            if (_numbers is int[] known)
                return known;
            int[] numbers = new int[_is.Length];
            var inner = new List<int>();
            for (int cube = 0; cube < numbers.Length; cube++)
            {
                numbers[cube] = _is[cube] != Outside ? inner.Count : -1;
                if (numbers[cube] >= 0)
                    inner.Add(cube);
            }

            _inner = [.. inner];
            return _numbers = numbers;
        }
    }

    private int Cube(Double3 at)
    {
        Double3 cube = (at - _low) * (1 / Side);
        return cube.X >= 0 && cube.Y >= 0 && cube.Z >= 0 && cube.X < Wide && cube.Y < Deep && cube.Z < High
            ? Number((int)cube.X, (int)cube.Y, (int)cube.Z)
            : -1;
    }

    private const byte Inside = 0,
        OnShell = 1,
        Outside = 2;

    private int Number(int x, int y, int z) => (((z * Deep) + y) * Wide) + x;

    private void Mark(Double3 at) => _is[Cube(at)] = OnShell;

    private void Shell(PolygonMesh mesh, CancellationToken cancellationToken)
    {
        ReadOnlySpan<Vector3> points = mesh.Points.Span;
        ReadOnlySpan<int> corners = mesh.Corners.Span;
        int first = 0;
        foreach (int size in mesh.Sizes.Span)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int i = 1; i + 1 < size; i++)
            {
                (Double3 a, Double3 b, Double3 c) = (
                    new(points[corners[first]]),
                    new(points[corners[first + i]]),
                    new(points[corners[first + i + 1]])
                );
                (double ab, double bc, double ca) = ((b - a).Length(), (c - b).Length(), (a - c).Length());
                // From the corner across the shortest side, so that a long thin triangle takes no more than its area.
                if (ab <= bc && ab <= ca)
                    Triangle(c, a, b, Math.Max(bc, ca), ab, cancellationToken);
                else if (bc <= ca)
                    Triangle(a, b, c, Math.Max(ab, ca), bc, cancellationToken);
                else
                    Triangle(b, c, a, Math.Max(ab, bc), ca, cancellationToken);
            }

            first += size;
        }
    }

    private void Triangle(
        Double3 top,
        Double3 left,
        Double3 right,
        double tall,
        double broad,
        CancellationToken cancellationToken
    )
    {
        int rows = Math.Max(1, (int)Math.Ceiling(tall / (Side * Step)));
        for (int row = 0; row <= rows; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double down = (double)row / rows;
            (Double3 from, Double3 to) = (top + ((left - top) * down), top + ((right - top) * down));
            int places = Math.Max(1, (int)Math.Ceiling(broad * down / (Side * Step)));
            for (int place = 0; place <= places; place++)
                Mark(from + ((to - from) * ((double)place / places)));
        }
    }

    private void Flood(CancellationToken cancellationToken)
    {
        var next = new Stack<int>();
        Reach(0);
        int done = 0;
        while (next.TryPop(out int at))
        {
            if ((++done & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            (int x, int rest) = (at % Wide, at / Wide);
            (int y, int z) = (rest % Deep, rest / Deep);
            if (x > 0)
                Reach(at - 1);
            if (x + 1 < Wide)
                Reach(at + 1);
            if (y > 0)
                Reach(at - Wide);
            if (y + 1 < Deep)
                Reach(at + Wide);
            if (z > 0)
                Reach(at - (Wide * Deep));
            if (z + 1 < High)
                Reach(at + (Wide * Deep));
        }

        void Reach(int at)
        {
            if (_is[at] != Inside)
                return;
            _is[at] = Outside;
            next.Push(at);
        }
    }
}
