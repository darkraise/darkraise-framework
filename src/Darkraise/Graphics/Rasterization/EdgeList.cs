// Origin: https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/smooth/ftgrays.c
// Version: FreeType 2.15.0, ported to C#.
// Licence: FreeType Project License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Graphics.Rasterization;

// Turns a path into straight edges in 24.8 fixed point. The curves are cut where gray_render_conic and gray_render_cubic
// cut them, so the edges are FreeType's to the last bit.
internal sealed class EdgeList(int maxPoints) : IDisposable
{
    internal const int PixelBits = 8;
    internal const int OnePixel = 1 << PixelBits;

    // An edge's products then stay inside 64 bits: 2^29 units, their difference 2^30, a product 2^60.
    private const double MaxCoordinate = 1 << 21;

    // A coordinate past this is moved here first, so that no difference of two overflows.
    private const double MaxInput = 1e150;

    // Halving a curve this often brings any finite one into range, because a part that stays far off is cut to its chord.
    private const int MaxSplits = 48;

    private Edge[] _edges = ArrayPool<Edge>.Shared.Rent(256);
    private int _count;
    private int _segments;
    private long _x;
    private long _y;
    private PointD _current;
    private PointD _start;
    private RectI _clip;

    // Whether an edge was left out because it lies to the right of the clip.
    internal bool LeavesRight { get; private set; }

    internal ReadOnlySpan<Edge> Edges => _edges.AsSpan(0, _count);

    public void Dispose()
    {
        ArrayPool<Edge>.Shared.Return(_edges);
        _edges = [];
        _count = 0;
    }

    internal void Add(GraphicsPath path, in Matrix3x2D matrix, RectI clip, CancellationToken ct)
    {
        _clip = clip;
        ReadOnlySpan<PointD> points = path.Points;
        int next = 0;
        bool open = false;
        int sinceCheck = 0;
        foreach (PathVerb verb in path.Verbs)
        {
            if ((++sinceCheck & 1023) == 0)
                ct.ThrowIfCancellationRequested();
            switch (verb)
            {
                case PathVerb.Move:
                    if (open)
                        LineTo(_start);
                    open = MoveTo(matrix.Transform(points[next++]));
                    break;
                case PathVerb.Line:
                    LineTo(matrix.Transform(points[next++]));
                    break;
                case PathVerb.Quadratic:
                    QuadraticTo(matrix.Transform(points[next]), matrix.Transform(points[next + 1]));
                    next += 2;
                    break;
                case PathVerb.Cubic:
                    CubicTo(
                        matrix.Transform(points[next]),
                        matrix.Transform(points[next + 1]),
                        matrix.Transform(points[next + 2])
                    );
                    next += 3;
                    break;
                default:
                    LineTo(_start);
                    break;
            }
        }

        if (open)
            LineTo(_start);
    }

    private static bool IsFinite(PointD point) => double.IsFinite(point.X) && double.IsFinite(point.Y);

    private static bool InRange(PointD point) => Math.Abs(point.X) <= MaxCoordinate && Math.Abs(point.Y) <= MaxCoordinate;

    private static PointD Bounded(PointD point) =>
        new(Math.Clamp(point.X, -MaxInput, MaxInput), Math.Clamp(point.Y, -MaxInput, MaxInput));

    private static long ToFixed(double value) =>
        (long)Math.Floor((Math.Clamp(value, -MaxCoordinate, MaxCoordinate) * OnePixel) + 0.5);

    private static PointD Middle(PointD a, PointD b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    private bool MoveTo(PointD to)
    {
        // A contour that starts nowhere takes its first finite point as its start.
        _start = _current = IsFinite(to) ? Bounded(to) : new PointD(double.NaN, double.NaN);
        SetFixed(_current);
        return true;
    }

    private void SetFixed(PointD point)
    {
        if (!IsFinite(point))
            return;
        _x = ToFixed(point.X);
        _y = ToFixed(point.Y);
    }

    // False when the segment has a point that is not a number: it is left out, and the next one starts where it started.
    private bool Accept(ref PointD to, bool controlsFinite)
    {
        if (!controlsFinite || !IsFinite(to))
            return false;
        to = Bounded(to);
        if (IsFinite(_current))
            return true;
        _start = _current = to;
        SetFixed(to);
        return false;
    }

    private void LineTo(PointD to)
    {
        if (!Accept(ref to, true))
            return;
        AddLine(_current, to);
        _current = to;
    }

    private void QuadraticTo(PointD control, PointD to)
    {
        if (!Accept(ref to, IsFinite(control)))
            return;
        AddQuadratic(_current, Bounded(control), to, MaxSplits);
        _current = to;
    }

    private void CubicTo(PointD control1, PointD control2, PointD to)
    {
        if (!Accept(ref to, IsFinite(control1) && IsFinite(control2)))
            return;
        AddCubic(_current, Bounded(control1), Bounded(control2), to, MaxSplits);
        _current = to;
    }

    private void AddLine(PointD from, PointD to)
    {
        if (InRange(from) && InRange(to))
        {
            FixedLine(ToFixed(to.X), ToFixed(to.Y));
            return;
        }

        // Only the rows in range matter, and past the range to either side only the height does.
        bool down = to.Y >= from.Y;
        PointD top = down ? from : to,
            bottom = down ? to : from;
        if (bottom.Y > -MaxCoordinate && top.Y < MaxCoordinate && top.Y < bottom.Y)
        {
            double slope = (bottom.X - top.X) / (bottom.Y - top.Y);
            PointD first = top.Y < -MaxCoordinate ? new(top.X + (slope * (-MaxCoordinate - top.Y)), -MaxCoordinate) : top;
            PointD last = bottom.Y > MaxCoordinate ? new(top.X + (slope * (MaxCoordinate - top.Y)), MaxCoordinate) : bottom;
            if (!down)
                (first, last) = (last, first);
            _x = ToFixed(first.X);
            _y = ToFixed(first.Y);
            double side = Math.CopySign(MaxCoordinate, first.X);
            for (int i = 0; i < 2; i++, side = -side)
            {
                if ((first.X - side) * (last.X - side) < 0)
                    FixedLine(ToFixed(side), ToFixed(first.Y + ((side - first.X) / (last.X - first.X) * (last.Y - first.Y))));
            }

            FixedLine(ToFixed(last.X), ToFixed(last.Y));
        }

        SetFixed(to);
    }

    // Whether a curve with these control points draws the same as its chord: it lies past the range on one side.
    private static bool IsFar(ReadOnlySpan<PointD> points)
    {
        bool left = true,
            right = true,
            above = true,
            below = true;
        foreach (PointD point in points)
        {
            left &= point.X < -MaxCoordinate;
            right &= point.X > MaxCoordinate;
            above &= point.Y < -MaxCoordinate;
            below &= point.Y > MaxCoordinate;
        }

        return left || right || above || below;
    }

    private void AddQuadratic(PointD p0, PointD p1, PointD p2, int splits)
    {
        if (InRange(p0) && InRange(p1) && InRange(p2))
        {
            FixedQuadratic(ToFixed(p1.X), ToFixed(p1.Y), ToFixed(p2.X), ToFixed(p2.Y));
            return;
        }

        if (splits == 0 || IsFar([p0, p1, p2]))
        {
            AddLine(p0, p2);
            return;
        }

        PointD a = Middle(p0, p1),
            b = Middle(p1, p2),
            middle = Middle(a, b);
        AddQuadratic(p0, a, middle, splits - 1);
        AddQuadratic(middle, b, p2, splits - 1);
    }

    private void AddCubic(PointD p0, PointD p1, PointD p2, PointD p3, int splits)
    {
        if (InRange(p0) && InRange(p1) && InRange(p2) && InRange(p3))
        {
            FixedCubic(ToFixed(p1.X), ToFixed(p1.Y), ToFixed(p2.X), ToFixed(p2.Y), ToFixed(p3.X), ToFixed(p3.Y));
            return;
        }

        if (splits == 0 || IsFar([p0, p1, p2, p3]))
        {
            AddLine(p0, p3);
            return;
        }

        PointD a = Middle(p0, p1),
            b = Middle(p1, p2),
            c = Middle(p2, p3);
        PointD ab = Middle(a, b),
            bc = Middle(b, c),
            middle = Middle(ab, bc);
        AddCubic(p0, a, ab, middle, splits - 1);
        AddCubic(middle, bc, c, p3, splits - 1);
    }

    private void FixedLine(long x, long y)
    {
        // Counted before the clip is asked, because a curve that only touches it costs all its pieces.
        if (++_segments > maxPoints)
            throw new LimitExceededException($"The path has more than {maxPoints} points once its curves are lines.");

        // A level edge covers nothing, and neither does one whose rows or columns the clip leaves out.
        if (y != _y && !IsOutside(Math.Min(_x, x), Math.Min(_y, y), Math.Max(_y, y)))
        {
            if (_count == _edges.Length)
            {
                Edge[] larger = ArrayPool<Edge>.Shared.Rent(_count * 2);
                Edges.CopyTo(larger);
                ArrayPool<Edge>.Shared.Return(_edges);
                _edges = larger;
            }

            _edges[_count++] = new Edge((int)_x, (int)_y, (int)x, (int)y);
        }

        _x = x;
        _y = y;
    }

    private bool IsOutside(long left, long top, long bottom)
    {
        if ((top >> PixelBits) >= _clip.Y + _clip.Height || (bottom >> PixelBits) < _clip.Y)
            return true;
        bool isRight = (left >> PixelBits) >= _clip.X + _clip.Width;
        LeavesRight |= isRight;
        return isRight;
    }

    private void FixedQuadratic(long x1, long y1, long x2, long y2)
    {
        if (IsOutside(Math.Min(Math.Min(_x, x1), x2), Math.Min(Math.Min(_y, y1), y2), Math.Max(Math.Max(_y, y1), y2)))
        {
            _x = x2;
            _y = y2;
            return;
        }

        long bx = x1 - _x,
            by = y1 - _y;
        long ax = x2 - x1 - bx,
            ay = y2 - y1 - by;
        long deviation = Math.Max(Math.Abs(ax), Math.Abs(ay));
        if (deviation <= OnePixel / 4)
        {
            FixedLine(x2, y2);
            return;
        }

        // Each halving divides the deviation by four, so the count of segments is known at once.
        int shift = 16;
        do
        {
            deviation >>= 2;
            shift--;
        } while (deviation > OnePixel / 4);

        // P advances by Q and Q by R, both scaled by 2^32.
        long rx = ax << (shift + shift),
            ry = ay << (shift + shift);
        long qx = (bx << (shift + 17)) + rx,
            qy = (by << (shift + 17)) + ry;
        rx *= 2;
        ry *= 2;
        long px = _x << 32,
            py = _y << 32;
        for (uint count = 0x10000u >> shift; count > 0; count--)
        {
            px += qx;
            py += qy;
            qx += rx;
            qy += ry;
            FixedLine(px >> 32, py >> 32);
        }
    }

    private void FixedCubic(long x1, long y1, long x2, long y2, long x3, long y3)
    {
        if (
            IsOutside(
                Math.Min(Math.Min(_x, x1), Math.Min(x2, x3)),
                Math.Min(Math.Min(_y, y1), Math.Min(y2, y3)),
                Math.Max(Math.Max(_y, y1), Math.Max(y2, y3))
            )
        )
        {
            _x = x3;
            _y = y3;
            return;
        }

        // The arcs still to draw, the next one last; an arc's points run from its end to its start.
        Span<long> xs = stackalloc long[(32 * 3) + 1],
            ys = stackalloc long[(32 * 3) + 1];
        (xs[0], xs[1], xs[2], xs[3]) = (x3, x2, x1, _x);
        (ys[0], ys[1], ys[2], ys[3]) = (y3, y2, y1, _y);
        int arc = 0;
        while (true)
        {
            Span<long> x = xs[arc..],
                y = ys[arc..];
            bool split =
                Math.Abs((2 * x[0]) - (3 * x[1]) + x[3]) > OnePixel / 2
                || Math.Abs((2 * y[0]) - (3 * y[1]) + y[3]) > OnePixel / 2
                || Math.Abs(x[0] - (3 * x[2]) + (2 * x[3])) > OnePixel / 2
                || Math.Abs(y[0] - (3 * y[2]) + (2 * y[3])) > OnePixel / 2;
            if (split)
            {
                Split(x);
                Split(y);
                arc += 3;
                continue;
            }

            FixedLine(x[0], y[0]);
            if (arc == 0)
                return;
            arc -= 3;
        }
    }

    private static void Split(Span<long> p)
    {
        p[6] = p[3];
        long a = p[0] + p[1],
            b = p[1] + p[2],
            c = p[2] + p[3];
        p[5] = c >> 1;
        c += b;
        p[4] = c >> 2;
        p[1] = a >> 1;
        a += b;
        p[2] = a >> 2;
        p[3] = (a + c) >> 3;
    }

    internal readonly record struct Edge(int X1, int Y1, int X2, int Y2);
}
