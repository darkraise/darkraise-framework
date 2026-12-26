using System.Collections.Immutable;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

/// <summary>
/// Triangles whose colour changes evenly between their corners, or patches bent by curves. Where parts lie on top of each
/// other the later one shows, and outside them nothing is painted.
/// </summary>
public sealed class MeshPaint : Paint
{
    // A mesh past this many triangles is refused; one takes about 28 bytes.
    private const int MaxTriangles = 1 << 22;

    private readonly MeshVertex[] _vertices;
    private readonly int[] _triangles;
    private readonly MeshPatch[] _patches;
    private Prepared? _prepared;

    /// <summary>Creates a mesh of triangles.</summary>
    /// <param name="vertices">The corners.</param>
    /// <param name="triangles">Three indexes into <paramref name="vertices"/> for each triangle.</param>
    /// <exception cref="ArgumentException">The indexes do not come in threes.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// An index names no vertex, a coordinate is not finite, or a colour is out of range.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">There are more than 4,194,304 triangles.</exception>
    public MeshPaint(ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<int> triangles)
    {
        if (triangles.Length % 3 != 0)
            throw new ArgumentException("A triangle has three indexes.", nameof(triangles));
        CheckCount(triangles.Length / 3);
        CheckVertices(vertices);
        foreach (int index in triangles)
        {
            if ((uint)index >= (uint)vertices.Length)
                throw new ArgumentOutOfRangeException(nameof(triangles), index, "An index names one of the vertices.");
        }

        _vertices = vertices.ToArray();
        _triangles = triangles.ToArray();
        _patches = [];
    }

    /// <summary>Creates a mesh of patches.</summary>
    /// <param name="patches">The patches.</param>
    public MeshPaint(IEnumerable<MeshPatch> patches)
    {
        ArgumentNullException.ThrowIfNull(patches);
        _vertices = [];
        _triangles = [];
        _patches = [.. patches];
    }

    /// <summary>Creates a mesh whose corners lie in rows, each square between them two triangles.</summary>
    /// <param name="vertices">The corners, row after row.</param>
    /// <param name="columns">The corners in a row, at least two.</param>
    /// <exception cref="ArgumentException">The corners do not fill whole rows.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// There are fewer than two columns, a coordinate is not finite, or a colour is out of range.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">There are more than 4,194,304 triangles.</exception>
    public static MeshPaint FromLattice(ReadOnlySpan<MeshVertex> vertices, int columns)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 2);
        if (vertices.Length % columns != 0)
            throw new ArgumentException("The corners fill whole rows.", nameof(vertices));
        int rows = Math.Max(1, vertices.Length / columns);
        CheckCount(2L * (rows - 1) * (columns - 1));
        var triangles = new List<int>();
        AddGrid(triangles, 0, columns, rows);
        return new MeshPaint(vertices, triangles.ToArray());
    }

    /// <inheritdoc/>
    public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels)
    {
        pixels.Clear();
        Prepared? prepared = Volatile.Read(ref _prepared);
        if (prepared is null || prepared.ToPaint != toPaint)
        {
            prepared = new Prepared(this, toPaint);
            Volatile.Write(ref _prepared, prepared);
        }

        prepared.Fill(x, y, pixels);
    }

    private static void CheckCount(long triangles)
    {
        if (triangles > MaxTriangles)
            throw new ImageLimitExceededException($"The mesh has {triangles} triangles; the limit is {MaxTriangles}.");
    }

    private static void CheckVertices(ReadOnlySpan<MeshVertex> vertices)
    {
        foreach (MeshVertex vertex in vertices)
        {
            if (!double.IsFinite(vertex.Position.X) || !double.IsFinite(vertex.Position.Y))
                throw new ArgumentOutOfRangeException(nameof(vertices), vertex, "A mesh's points are finite.");
            Checked(vertex.Color, nameof(vertices));
        }
    }

    private static void AddGrid(List<int> triangles, int first, int columns, int rows)
    {
        for (int row = 0; row < rows - 1; row++)
        {
            for (int column = 0; column < columns - 1; column++)
            {
                int at = first + (row * columns) + column;
                triangles.AddRange([at, at + 1, at + columns, at + 1, at + columns, at + columns + 1]);
            }
        }
    }

    // The mesh as triangles in the picture's space, for one matrix.
    private sealed class Prepared
    {
        private const int Fan = 8;

        private readonly PointD[] _points;
        private readonly Vector4[] _colors;
        private readonly int[] _triangles;

        // The rows each run of Fan, Fan * Fan, ... triangles reaches, so that a row finds its triangles in their order.
        private readonly List<(float Top, float Bottom)[]> _reach = [];

        internal Prepared(MeshPaint mesh, in Matrix3x2D toPaint)
        {
            ToPaint = toPaint;
            if (!Matrices.TryInvert(toPaint, out Matrix3x2D matrix))
            {
                (_points, _colors, _triangles) = ([], [], []);
                return;
            }

            if (mesh._patches.Length == 0)
            {
                _points = new PointD[mesh._vertices.Length];
                _colors = new Vector4[mesh._vertices.Length];
                for (int i = 0; i < _points.Length; i++)
                    (_points[i], _colors[i]) = (matrix.Transform(mesh._vertices[i].Position), mesh._vertices[i].Color);
                _triangles = mesh._triangles;
            }
            else
            {
                (_points, _colors, _triangles) = Cut(mesh._patches, matrix);
            }

            Measure();
        }

        internal Matrix3x2D ToPaint { get; }

        internal void Fill(int x, int y, Span<Vector4> pixels)
        {
            if (_reach.Count > 0)
                Visit(_reach.Count - 1, 0, _reach[^1].Length, x, y, pixels);
        }

        private void Visit(int level, int from, int to, int x, int y, Span<Vector4> pixels)
        {
            float middle = y + 0.5f;
            (float Top, float Bottom)[] reach = _reach[level];
            for (int i = from; i < to; i++)
            {
                if (!(reach[i].Top <= middle && reach[i].Bottom >= middle))
                    continue;
                if (level == 0)
                    FillTriangle(i, x, y + 0.5, pixels);
                else
                    Visit(level - 1, i * Fan, Math.Min((i + 1) * Fan, _reach[level - 1].Length), x, y, pixels);
            }
        }

        private void FillTriangle(int triangle, int x, double y, Span<Vector4> pixels)
        {
            ReadOnlySpan<int> corners = _triangles.AsSpan(triangle * 3, 3);
            double left = double.PositiveInfinity,
                right = double.NegativeInfinity;
            Vector4 leftColor = default,
                rightColor = default;
            for (int i = 0; i < 3; i++)
            {
                // A shared edge is cut the same way for both its triangles, so that no pixel falls between them.
                (int a, int b) = (corners[i], corners[(i + 1) % 3]);
                if (_points[a].Y > _points[b].Y || (_points[a].Y == _points[b].Y && a > b))
                    (a, b) = (b, a);
                PointD p = _points[a],
                    q = _points[b];
                if (!(p.Y <= y && q.Y >= y))
                    continue;
                if (p.Y == q.Y)
                {
                    Reach(p.X, _colors[a]);
                    Reach(q.X, _colors[b]);
                    continue;
                }

                double t = (y - p.Y) / (q.Y - p.Y);
                Reach(p.X + ((q.X - p.X) * t), Vector4.Lerp(_colors[a], _colors[b], (float)t));
            }

            // The pixels whose centre lies from left to right, both ends included.
            double first = Math.Max(Math.Ceiling(left - 0.5 - x), 0),
                last = Math.Min(Math.Floor(right - 0.5 - x), pixels.Length - 1);
            if (!(first <= last))
                return;
            double width = right - left;
            for (int i = (int)first; i <= (int)last; i++)
            {
                float t = width > 0 ? (float)((x + i + 0.5 - left) / width) : 0;
                pixels[i] = Premultiply(Vector4.Lerp(leftColor, rightColor, t));
            }

            void Reach(double at, Vector4 color)
            {
                if (at < left)
                    (left, leftColor) = (at, color);
                if (at > right)
                    (right, rightColor) = (at, color);
            }
        }

        private void Measure()
        {
            int count = _triangles.Length / 3;
            if (count == 0)
                return;
            var rows = new (float Top, float Bottom)[count];
            for (int i = 0; i < count; i++)
            {
                double a = _points[_triangles[i * 3]].Y,
                    b = _points[_triangles[(i * 3) + 1]].Y,
                    c = _points[_triangles[(i * 3) + 2]].Y;
                rows[i] = (
                    MathF.BitDecrement((float)Math.Min(a, Math.Min(b, c))),
                    MathF.BitIncrement((float)Math.Max(a, Math.Max(b, c)))
                );
            }

            _reach.Add(rows);
            while (rows.Length > Fan)
            {
                var above = new (float Top, float Bottom)[(rows.Length + Fan - 1) / Fan];
                for (int i = 0; i < above.Length; i++)
                {
                    (float top, float bottom) = (float.PositiveInfinity, float.NegativeInfinity);
                    foreach ((float from, float to) in rows.AsSpan(i * Fan, Math.Min(Fan, rows.Length - (i * Fan))))
                        (top, bottom) = (Math.Min(top, from), Math.Max(bottom, to));
                    above[i] = (top, bottom);
                }

                _reach.Add(rows = above);
            }
        }

        private static (PointD[], Vector4[], int[]) Cut(MeshPatch[] patches, in Matrix3x2D matrix)
        {
            var points = new List<PointD>();
            var colors = new List<Vector4>();
            var triangles = new List<int>();
            foreach (MeshPatch patch in patches)
                Cut(patch, matrix, points, colors, triangles);
            return ([.. points], [.. colors], [.. triangles]);
        }

        // Where a patch lies on itself, the part with the larger v shows, and of two with the same v the larger u.
        private static void Cut(
            MeshPatch patch,
            in Matrix3x2D matrix,
            List<PointD> points,
            List<Vector4> colors,
            List<int> triangles
        )
        {
            // p[u][v], from the order of the points in a PDF file.
            ReadOnlySpan<byte> order = [0, 1, 2, 3, 11, 12, 13, 4, 10, 15, 14, 5, 9, 8, 7, 6];
            Span<PointD> p = stackalloc PointD[16];
            for (int i = 0; i < 16; i++)
                p[i] = matrix.Transform(patch.Points[order[i]]);
            int parts = Parts(p);
            CheckCount((triangles.Count / 3) + (2L * parts * parts));
            int first = points.Count;
            Span<double> across = stackalloc double[4],
                down = stackalloc double[4];
            ImmutableArray<Vector4> corners = patch.Colors;
            for (int row = 0; row <= parts; row++)
            {
                double v = (double)row / parts;
                Weigh(v, down);
                for (int column = 0; column <= parts; column++)
                {
                    double u = (double)column / parts;
                    Weigh(u, across);
                    double x = 0,
                        y = 0;
                    for (int i = 0; i < 16; i++)
                    {
                        double weight = across[i / 4] * down[i % 4];
                        x += p[i].X * weight;
                        y += p[i].Y * weight;
                    }

                    points.Add(new PointD(x, y));
                    colors.Add(
                        Vector4.Lerp(
                            Vector4.Lerp(corners[0], corners[1], (float)v),
                            Vector4.Lerp(corners[3], corners[2], (float)v),
                            (float)u
                        )
                    );
                }
            }

            AddGrid(triangles, first, parts + 1, parts + 1);
        }

        private static void Weigh(double t, Span<double> weights)
        {
            double s = 1 - t;
            weights[0] = s * s * s;
            weights[1] = 3 * s * s * t;
            weights[2] = 3 * s * t * t;
            weights[3] = t * t * t;
        }

        // Enough parts that a curve is within a tenth of a pixel of its lines, and a part is at most eight pixels long.
        private static int Parts(ReadOnlySpan<PointD> p)
        {
            double bend = 0,
                length = 0;
            for (int i = 0; i < 4; i++)
            {
                See(p[i * 4], p[(i * 4) + 1], p[(i * 4) + 2], p[(i * 4) + 3]);
                See(p[i], p[i + 4], p[i + 8], p[i + 12]);
            }

            // The error of n lines is at most 6 * bend / (8 n^2).
            double parts = Math.Max(Math.Sqrt(bend * 7.5), length / 8);
            return parts < 64 ? Math.Max(1, (int)Math.Ceiling(parts)) : 64;

            void See(PointD a, PointD b, PointD c, PointD d)
            {
                bend = Math.Max(bend, Math.Max(Bend(a, b, c), Bend(b, c, d)));
                length = Math.Max(length, Distance(a, b) + Distance(b, c) + Distance(c, d));
            }

            static double Distance(PointD a, PointD b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

            static double Bend(PointD a, PointD b, PointD c) => Distance(new(a.X + c.X, a.Y + c.Y), new(2 * b.X, 2 * b.Y));
        }
    }
}
