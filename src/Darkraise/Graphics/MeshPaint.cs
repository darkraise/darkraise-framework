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
    private const int MaxTriangles = 1 << 21;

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
    /// <exception cref="ImageLimitExceededException">There are more than 2,097,152 triangles.</exception>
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
    /// <exception cref="ImageLimitExceededException">There are more than 2,097,152 triangles.</exception>
    public static MeshPaint FromLattice(ReadOnlySpan<MeshVertex> vertices, int columns)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 2);
        if (vertices.Length % columns != 0)
            throw new ArgumentException("The corners fill whole rows.", nameof(vertices));
        int rows = Math.Max(1, vertices.Length / columns);
        CheckCount(2L * (rows - 1) * (columns - 1));
        int[] triangles = new int[6 * (rows - 1) * (columns - 1)];
        AddGrid(triangles, 0, columns, rows);
        return new MeshPaint(vertices, triangles);
    }

    /// <inheritdoc/>
    public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels) =>
        Fill(toPaint, x, y, pixels, CancellationToken.None);

    internal override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels, CancellationToken cancellationToken)
    {
        pixels.Clear();
        Prepare(toPaint).Fill(x, y, pixels, cancellationToken);
    }

    internal override long CountWork(in Matrix3x2D toPaint, RectI area) => Prepare(toPaint).CountWork(area);

    private Prepared Prepare(in Matrix3x2D toPaint)
    {
        Prepared? prepared = Volatile.Read(ref _prepared);
        if (prepared is null || prepared.ToPaint != toPaint)
        {
            prepared = new Prepared(this, toPaint);
            Volatile.Write(ref _prepared, prepared);
        }

        return prepared;
    }

    // The squares a patch is cut into where a point of it is a pixel.
    internal static int CountSquares(MeshPatch patch)
    {
        Span<PointD> points = stackalloc PointD[16];
        Prepared.Place(patch, Matrix3x2D.Identity, points);
        int parts = Prepared.Parts(points);
        return parts * parts;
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

    private static void AddGrid(Span<int> triangles, int first, int columns, int rows)
    {
        int next = 0;
        for (int row = 0; row < rows - 1; row++)
        {
            for (int column = 0; column < columns - 1; column++)
            {
                int at = first + (row * columns) + column;
                ReadOnlySpan<int> corners = [at, at + 1, at + columns, at + 1, at + columns, at + columns + 1];
                corners.CopyTo(triangles[next..]);
                next += corners.Length;
            }
        }
    }

    // The mesh as triangles in the picture's space, for one matrix.
    private sealed class Prepared
    {
        private readonly PointD[] _points;
        private readonly Vector4[] _colors;
        private readonly int[] _triangles;

        // The rows each triangle reaches.
        private readonly RangeTree _rows;

        private Tuple<RectI, long>? _counted;

        internal Prepared(MeshPaint mesh, in Matrix3x2D toPaint)
        {
            ToPaint = toPaint;
            if (!Matrices.TryInvert(toPaint, out Matrix3x2D matrix))
            {
                (_points, _colors, _triangles, _rows) = ([], [], [], new RangeTree([]));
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

            _rows = new RangeTree(Rows());
        }

        internal Matrix3x2D ToPaint { get; }

        internal void Fill(int x, int y, Span<Vector4> pixels, CancellationToken cancellationToken)
        {
            for (int i = _rows.Next(0, y + 0.5); i >= 0; i = _rows.Next(i + 1, y + 0.5))
            {
                cancellationToken.ThrowIfCancellationRequested();
                FillTriangle(i, x, y + 0.5, pixels);
            }
        }

        // The pixels that the triangles cover in an area, those under others too, and what finding each of their rows takes.
        internal long CountWork(RectI area)
        {
            const int RowCost = 16;
            if (Volatile.Read(ref _counted) is { } known && known.Item1 == area)
                return known.Item2;
            double work = 0;
            for (int i = Next(0); i >= 0; i = Next(i + 1))
            {
                PointD a = _points[_triangles[i * 3]],
                    b = _points[_triangles[(i * 3) + 1]],
                    c = _points[_triangles[(i * 3) + 2]];
                double left = Math.Max(Math.Min(a.X, Math.Min(b.X, c.X)), area.X),
                    right = Math.Min(Math.Max(a.X, Math.Max(b.X, c.X)), area.Right),
                    top = Math.Max(Math.Min(a.Y, Math.Min(b.Y, c.Y)), area.Y),
                    bottom = Math.Min(Math.Max(a.Y, Math.Max(b.Y, c.Y)), area.Bottom);
                if (!(left <= right && top <= bottom))
                    continue;
                double covered = Math.Abs(((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X))) / 2,
                    box = (right - left) * (bottom - top);
                // The first is no number for points too far away.
                work += (covered < box ? covered : box) + (RowCost * (bottom - top));
            }

            long count = (long)Math.Min(work, long.MaxValue / 2);
            Volatile.Write(ref _counted, Tuple.Create(area, count));
            return count;

            int Next(int triangle) => _rows.Next(triangle, area.Y, area.Bottom);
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

        private (double, double)[] Rows()
        {
            var rows = new (double, double)[_triangles.Length / 3];
            for (int i = 0; i < rows.Length; i++)
            {
                double a = _points[_triangles[i * 3]].Y,
                    b = _points[_triangles[(i * 3) + 1]].Y,
                    c = _points[_triangles[(i * 3) + 2]].Y;
                rows[i] = (Math.Min(a, Math.Min(b, c)), Math.Max(a, Math.Max(b, c)));
            }

            return rows;
        }

        private static (PointD[], Vector4[], int[]) Cut(MeshPatch[] patches, in Matrix3x2D matrix)
        {
            Span<PointD> p = stackalloc PointD[16];
            int[] parts = new int[patches.Length];
            long squares = 0,
                corners = 0;
            for (int i = 0; i < patches.Length; i++)
            {
                Place(patches[i], matrix, p);
                parts[i] = Parts(p);
                squares += parts[i] * parts[i];
                corners += (parts[i] + 1) * (parts[i] + 1);
                CheckCount(squares * 2);
            }

            var points = new PointD[corners];
            var colors = new Vector4[corners];
            var triangles = new int[squares * 6];
            int corner = 0,
                index = 0;
            for (int i = 0; i < patches.Length; i++)
            {
                Place(patches[i], matrix, p);
                Cut(p, patches[i].Colors, parts[i], points.AsSpan(corner), colors.AsSpan(corner));
                AddGrid(triangles.AsSpan(index), corner, parts[i] + 1, parts[i] + 1);
                corner += (parts[i] + 1) * (parts[i] + 1);
                index += parts[i] * parts[i] * 6;
            }

            return (points, colors, triangles);
        }

        // p[u][v], from the order of the points in a PDF file.
        internal static void Place(MeshPatch patch, in Matrix3x2D matrix, Span<PointD> p)
        {
            ReadOnlySpan<byte> order = [0, 1, 2, 3, 11, 12, 13, 4, 10, 15, 14, 5, 9, 8, 7, 6];
            for (int i = 0; i < 16; i++)
                p[i] = matrix.Transform(patch.Points[order[i]]);
        }

        // Where a patch lies on itself, the part with the larger v shows, and of two with the same v the larger u.
        private static void Cut(
            ReadOnlySpan<PointD> p,
            ImmutableArray<Vector4> corners,
            int parts,
            Span<PointD> points,
            Span<Vector4> colors
        )
        {
            int at = 0;
            Span<double> across = stackalloc double[4],
                down = stackalloc double[4];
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

                    points[at] = new PointD(x, y);
                    colors[at++] = Vector4.Lerp(
                        Vector4.Lerp(corners[0], corners[1], (float)v),
                        Vector4.Lerp(corners[3], corners[2], (float)v),
                        (float)u
                    );
                }
            }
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
        internal static int Parts(ReadOnlySpan<PointD> p)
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
