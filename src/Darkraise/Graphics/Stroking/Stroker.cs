// Origin: https://github.com/linebender/tiny-skia/blob/v0.12.0/path/src/stroker.rs
// Version: tiny-skia-path 0.12.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Stroking;

// Skia's stroker: the two sides of the pen as a path, in double precision. A curve's side is approximated by quadratics,
// halved until each is within a sixteenth of a target unit, a quarter of what Skia allows. Round caps and joins are cubics instead of Skia's conics.
internal sealed class Stroker
{
    // Three times the depth Skia saw in practice, before and after a cubic's tangents meet, and for a quadratic.
    private const int DepthBeforeTangents = 5 * 3;
    private const int DepthOfCubic = 26 * 3;
    private const int DepthOfQuadratic = 11 * 3;

    private readonly double _radius;
    private readonly LineCap _cap;
    private readonly LineJoin _join;
    private readonly double _inverseMiterLimit;
    private readonly double _scale;
    private readonly double _tolerance;
    private readonly double _toleranceSquared;

    // The answer grows in outer; inner holds the current contour's other side until the contour ends.
    private readonly OutlineBuffer _outer;
    private readonly OutlineBuffer _inner;
    private readonly List<Vector> _cusps = [];

    private Vector _firstNormal;
    private Vector _firstUnitNormal;
    private Vector _firstPoint;
    private Vector _firstOuterPoint;
    private int _firstOuterIndex;
    private Vector _previousNormal;
    private Vector _previousUnitNormal;
    private Vector _previousPoint;
    private bool _previousIsLine;
    private int _segments = -1;
    private bool _joinCompleted;

    // 1 while the outer side of a curve is drawn, -1 for the inner one.
    private int _side = 1;
    private int _depth;
    private bool _tangentsMet;

    internal Stroker(double radius, LineCap cap, LineJoin join, double miterLimit, double scale, int maxPoints)
    {
        _radius = radius;
        _cap = cap;
        _join = join == LineJoin.Miter && miterLimit <= 1 ? LineJoin.Bevel : join;
        _inverseMiterLimit = 1 / Math.Max(miterLimit, 1e-6);
        _scale = scale;
        _tolerance = 1 / (scale * 16);
        _toleranceSquared = _tolerance * _tolerance;
        _outer = new OutlineBuffer(maxPoints);
        _inner = new OutlineBuffer(maxPoints);
    }

    internal GraphicsPath Stroke(GraphicsPath path)
    {
        ReadOnlySpan<PathVerb> verbs = path.Verbs;
        ReadOnlySpan<PointD> points = path.Points;
        bool lastIsLine = false;
        int next = 0;
        // The run of segments that stay at one point is read once, however many there are.
        PointD still = default;
        int stillUntil = 0;
        bool leaves = false;
        for (int i = 0; i < verbs.Length; i++)
        {
            int count = PointsOf(verbs[i]);
            ReadOnlySpan<PointD> p = points.Slice(next, count);
            next += count;
            if (!AreFinite(p))
                continue;
            switch (verbs[i])
            {
                case PathVerb.Move:
                    MoveTo(p[0], lastIsLine);
                    break;
                case PathVerb.Line when _segments >= 0:
                    if (i >= stillUntil || p[0] != still)
                    {
                        still = p[0];
                        stillUntil = i + 1 + CountStill(verbs[(i + 1)..], points[next..], still);
                        leaves = stillUntil < verbs.Length && verbs[stillUntil] is not (PathVerb.Move or PathVerb.Close);
                    }

                    LineTo(p[0], leaves);
                    lastIsLine = true;
                    break;
                case PathVerb.Quadratic when _segments >= 0:
                    QuadraticTo(p[0], p[1]);
                    lastIsLine = false;
                    break;
                case PathVerb.Cubic when _segments >= 0:
                    CubicTo(p[0], p[1], p[2]);
                    lastIsLine = false;
                    break;
                case PathVerb.Close when _segments >= 0:
                    lastIsLine = Close(lastIsLine);
                    break;
            }
        }

        FinishContour(close: false, lastIsLine);
        return _outer.ToPath();
    }

    internal static int PointsOf(PathVerb verb) =>
        verb switch
        {
            PathVerb.Close => 0,
            PathVerb.Quadratic => 2,
            PathVerb.Cubic => 3,
            _ => 1,
        };

    private static bool AreFinite(ReadOnlySpan<PointD> points)
    {
        foreach (PointD point in points)
        {
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
                return false;
        }

        return true;
    }

    // How many of the contour's next segments stay at a point. When one that goes somewhere follows them, a segment of no
    // length can be left out.
    private static int CountStill(ReadOnlySpan<PathVerb> verbs, ReadOnlySpan<PointD> points, PointD at)
    {
        for (int i = 0; i < verbs.Length; i++)
        {
            if (verbs[i] is PathVerb.Move or PathVerb.Close)
                return i;
            ReadOnlySpan<PointD> p = points[..PointsOf(verbs[i])];
            if (AreFinite(p) && p.ContainsAnyExcept(at))
                return i;
            points = points[p.Length..];
        }

        return verbs.Length;
    }

    // Skia takes the last segment for a line only at the end of the path, so that a cap there has other points than one
    // before it: a dash would be drawn a little differently where a hidden one after it is left out.
    private void MoveTo(Vector to, bool lastIsLine)
    {
        if (_segments > 0)
            FinishContour(close: false, lastIsLine);
        _segments = 0;
        _firstPoint = to;
        _previousPoint = to;
        _joinCompleted = false;
    }

    private bool Close(bool lastIsLine)
    {
        if (_previousPoint != _firstPoint)
        {
            LineTo(_firstPoint, directionLater: false);
            lastIsLine = true;
        }

        // A contour that is one point has caps like a line of no length.
        if (_cap != LineCap.Butt && _segments == 0)
        {
            LineTo(_firstPoint, directionLater: false);
            return true;
        }

        if (_cap != LineCap.Butt && _inner.IsOnePointSince(0) && _outer.IsOnePointSince(_firstOuterIndex))
            return true;
        FinishContour(close: true, lastIsLine);
        return lastIsLine;
    }

    private void LineTo(Vector to, bool directionLater)
    {
        double teeny = Vector.NearlyZero * _tolerance;
        if ((to - _previousPoint).LengthSquared <= teeny * teeny && (_cap == LineCap.Butt || _joinCompleted || directionLater))
            return;
        if (!Join(to, currentIsLine: true, _join, out Vector normal, out Vector unitNormal))
            return;
        _outer.LineTo(to + normal);
        _inner.LineTo(to - normal);
        EndSegment(to, normal, unitNormal);
    }

    private void QuadraticTo(Vector p1, Vector p2)
    {
        ReadOnlySpan<Vector> quad = [_previousPoint, p1, p2];
        bool still1 = !(p1 - _previousPoint).CanNormalize,
            still2 = !(p2 - p1).CanNormalize;
        if (still1 || still2)
        {
            LineTo(p2, directionLater: false);
            return;
        }

        if (AreInLine(quad))
        {
            double t = Curves.MaxCurvatureOfQuadratic(quad);
            TurnBack(t is > 0 and < 1 ? [Curves.PointOnQuadratic(quad, t)] : [], p2);
            return;
        }

        if (!Join(p1, currentIsLine: false, _join, out Vector startNormal, out Vector startUnit))
        {
            LineTo(p2, directionLater: false);
            return;
        }

        DrawSides(quad, 0, 1);
        if (!TryNormal(p2 - p1, out Vector normal, out Vector unit))
            (normal, unit) = (startNormal, startUnit);
        EndSegment(p2, normal, unit);
    }

    private void CubicTo(Vector p1, Vector p2, Vector p3)
    {
        ReadOnlySpan<Vector> cubic = [_previousPoint, p1, p2, p3];
        bool still1 = !(p1 - _previousPoint).CanNormalize,
            still2 = !(p2 - p1).CanNormalize,
            still3 = !(p3 - p2).CanNormalize;
        if ((still1 ? 1 : 0) + (still2 ? 1 : 0) + (still3 ? 1 : 0) >= 2)
        {
            LineTo(p3, directionLater: false);
            return;
        }

        Span<double> ts = stackalloc double[3];
        if (AreInLine(cubic))
        {
            Span<Vector> turns = stackalloc Vector[3];
            int count = 0;
            foreach (double t in ts[..Curves.MaxCurvatureOfCubic(cubic, ts)])
            {
                Vector turn = Curves.PointOnCubic(cubic, t);
                if (t is > 0 and < 1 && turn != cubic[0] && turn != p3)
                    turns[count++] = turn;
            }

            TurnBack(turns[..count], p3);
            return;
        }

        if (!Join(still1 ? p2 : p1, currentIsLine: false, _join, out Vector startNormal, out Vector startUnit))
        {
            LineTo(p3, directionLater: false);
            return;
        }

        double from = 0;
        foreach (double t in ts[..Curves.Inflections(cubic, ts)])
        {
            DrawSides(cubic, from, t);
            from = t;
        }

        DrawSides(cubic, from, 1);
        if (Curves.Cusp(cubic) is { } cusp)
            _cusps.Add(Curves.PointOnCubic(cubic, cusp));

        // The join is written even when a side was given up, so that the next segment starts where it expects to.
        if (!TryNormal(still3 ? p3 - p1 : p3 - p2, out Vector normal, out Vector unit))
            (normal, unit) = (startNormal, startUnit);
        EndSegment(p3, normal, unit);
    }

    // A curve along a line runs to each place where it turns back, and turns there around a circle.
    private void TurnBack(ReadOnlySpan<Vector> turns, Vector to)
    {
        LineJoin join = _join;
        foreach (Vector turn in turns)
        {
            StraightTo(turn, join);
            join = LineJoin.Round;
        }

        StraightTo(to, join);
    }

    private void StraightTo(Vector to, LineJoin join)
    {
        double teeny = Vector.NearlyZero * _tolerance;
        if ((to - _previousPoint).LengthSquared <= teeny * teeny && (_cap == LineCap.Butt || _joinCompleted))
            return;
        if (!Join(to, currentIsLine: true, join, out Vector normal, out Vector unitNormal))
            return;
        _outer.LineTo(to + normal);
        _inner.LineTo(to - normal);
        EndSegment(to, normal, unitNormal);
    }

    private bool TryNormal(Vector along, out Vector normal, out Vector unitNormal)
    {
        bool found = along.TryResize(1, out Vector unit);
        unitNormal = unit.CounterClockwise;
        normal = unitNormal * _radius;
        return found;
    }

    // Starts the contour's sides, or turns them into the direction of the next segment.
    private bool Join(Vector toward, bool currentIsLine, LineJoin join, out Vector normal, out Vector unitNormal)
    {
        if (!TryNormal((toward - _previousPoint) * _scale, out normal, out unitNormal))
        {
            if (_cap == LineCap.Butt)
                return false;
            // A line of no length has no direction either; its caps stand upright.
            unitNormal = new Vector(1, 0);
            normal = new Vector(_radius, 0);
        }

        if (_segments == 0)
        {
            _firstNormal = normal;
            _firstUnitNormal = unitNormal;
            _firstOuterPoint = _previousPoint + normal;
            _outer.MoveTo(_firstOuterPoint);
            _inner.MoveTo(_previousPoint - normal);
        }
        else
        {
            Turn(join, unitNormal, currentIsLine);
        }

        _previousIsLine = currentIsLine;
        return true;
    }

    private void EndSegment(Vector at, Vector normal, Vector unitNormal)
    {
        _joinCompleted = true;
        _previousPoint = at;
        _previousNormal = normal;
        _previousUnitNormal = unitNormal;
        _segments++;
    }

    private void FinishContour(bool close, bool currentIsLine)
    {
        if (_segments > 0)
        {
            if (close)
            {
                Turn(_join, _firstUnitNormal, currentIsLine);
                _outer.Close();
                _outer.MoveTo(_inner.LastPoint);
                _outer.AddReversed(_inner);
            }
            else
            {
                Cap(_previousPoint, _previousNormal, _inner.LastPoint, currentIsLine);
                _outer.AddReversed(_inner);
                Cap(_firstPoint, -_firstNormal, _firstOuterPoint, _previousIsLine);
            }

            _outer.Close();
            foreach (Vector cusp in _cusps)
            {
                var right = new Vector(_radius, 0);
                _outer.MoveTo(cusp + right);
                _outer.Arc(cusp, right, 2 * Math.PI, _scale);
                _outer.Close();
            }
        }

        _cusps.Clear();
        _inner.Clear();
        _segments = -1;
        _firstOuterIndex = _outer.PointCount;
    }

    private void Cap(Vector pivot, Vector normal, Vector stop, bool afterLine)
    {
        Vector parallel = normal.Clockwise;
        switch (_cap)
        {
            case LineCap.Round:
                _outer.Arc(pivot, normal, Math.PI, _scale, stop);
                break;
            case LineCap.Square:
                if (afterLine)
                    _outer.LastPoint = pivot + normal + parallel;
                else
                    _outer.LineTo(pivot + normal + parallel);
                _outer.LineTo(pivot - normal + parallel);
                if (!afterLine)
                    _outer.LineTo(stop);
                break;
            default:
                _outer.LineTo(stop);
                break;
        }
    }

    private void Turn(LineJoin join, Vector afterUnit, bool currentIsLine)
    {
        Vector beforeUnit = _previousUnitNormal;
        Vector pivot = _previousPoint;
        // Of the normals, so it falls as the corner gets sharper.
        double dot = Vector.Dot(beforeUnit, afterUnit);
        bool straight = 1 - dot <= Vector.NearlyZero,
            back = 1 + dot <= Vector.NearlyZero;
        if (straight && join != LineJoin.Bevel)
            return;

        bool clockwise = Vector.Cross(beforeUnit, afterUnit) > 0;
        (OutlineBuffer outer, OutlineBuffer inner) = clockwise ? (_outer, _inner) : (_inner, _outer);
        Vector before = clockwise ? beforeUnit : -beforeUnit,
            after = clockwise ? afterUnit : -afterUnit;
        Vector end = after * _radius;
        switch (join)
        {
            case LineJoin.Round:
                double angle = Math.Atan2(Math.Abs(Vector.Cross(before, after)), dot);
                outer.Arc(pivot, before * _radius, clockwise ? angle : -angle, _scale, pivot + end);
                break;
            case LineJoin.Bevel:
                outer.LineTo(pivot + end);
                break;
            default:
                Miter(join, outer, pivot, before, after, dot, back, clockwise, currentIsLine);
                break;
        }

        // Where the pen is wider than the segments are long the inner side would cut the corner, so it goes through it.
        inner.LineTo(pivot);
        inner.LineTo(pivot - end);
    }

    private void Miter(
        LineJoin join,
        OutlineBuffer outer,
        Vector pivot,
        Vector before,
        Vector after,
        double dot,
        bool back,
        bool clockwise,
        bool currentIsLine
    )
    {
        // The miter's length over the width is one over the sine of half the corner's angle.
        double sine = Math.Sqrt(Math.Max(0, (1 + dot) / 2));
        Vector middle = dot >= 0 ? before + after : (after - before).CounterClockwise * (clockwise ? 1 : -1);
        if (!back && sine >= _inverseMiterLimit && middle.TryResize(_radius / sine, out Vector tip))
        {
            Extend(outer, pivot + tip);
            if (!currentIsLine)
                outer.LineTo(pivot + (after * _radius));
            return;
        }

        if (join == LineJoin.MiterClip)
        {
            // The clip line crosses the bisector at right angles, the limit's distance from the corner.
            double limit = 1 / _inverseMiterLimit;
            Vector outward =
                back || !middle.TryResize(1, out Vector unit) ? (clockwise ? before.Clockwise : -before.Clockwise) : unit;
            double cos = Vector.Dot(before, outward),
                sin = Math.Abs(Vector.Cross(before, outward));
            double along = sin <= Vector.NearlyZero ? 0 : Math.Max(0, (limit - cos) / sin) * _radius;
            Vector forward = clockwise ? before.Clockwise : before.CounterClockwise,
                backward = clockwise ? after.CounterClockwise : after.Clockwise;
            Extend(outer, pivot + (before * _radius) + (forward * along));
            outer.LineTo(pivot + (after * _radius) + (backward * along));
        }

        outer.LineTo(pivot + (after * _radius));

        void Extend(OutlineBuffer buffer, Vector to)
        {
            if (_previousIsLine)
                buffer.LastPoint = to;
            else
                buffer.LineTo(to);
        }
    }

    private void DrawSides(ReadOnlySpan<Vector> curve, double from, double to)
    {
        for (_side = 1; _side >= -1; _side -= 2)
        {
            _depth = 0;
            _tangentsMet = false;
            var piece = new Piece { From = from, To = to };
            if (!DrawSide(curve, ref piece) && piece.HasEnd && double.IsFinite(piece.End.X) && double.IsFinite(piece.End.Y))
                AddLine(piece);
        }
    }

    // False when the side cannot be represented.
    private bool DrawSide(ReadOnlySpan<Vector> curve, ref Piece piece)
    {
        bool cubic = curve.Length == 4;
        FindEnds(curve, ref piece);
        bool compare = true;
        if (cubic && !_tangentsMet)
        {
            Fit met = MeetTangents(ref piece);
            _tangentsMet = compare = met == Fit.Quadratic;
            if (
                !_tangentsMet
                && (met == Fit.Line || (piece.End - piece.Start).LengthSquared <= _toleranceSquared)
                && DistanceSquared(RayFrom(curve, piece.Middle).Side, piece.Start, piece.End) < _toleranceSquared
            )
            {
                AddLine(piece);
                return true;
            }
        }

        if (compare)
        {
            Fit fit = MeetTangents(ref piece);
            if (fit == Fit.Quadratic)
                fit = CompareMiddle(curve, piece);
            if (fit == Fit.Quadratic)
            {
                (_side > 0 ? _outer : _inner).QuadraticTo(piece.Control, piece.End);
                return true;
            }

            if (fit == Fit.Line && !(cubic && piece.TangentsOppose))
            {
                AddLine(piece);
                return true;
            }
        }

        if (!double.IsFinite(piece.End.X) || !double.IsFinite(piece.End.Y))
            return false;
        if (
            ++_depth
            > (
                !cubic ? DepthOfQuadratic
                : _tangentsMet ? DepthOfCubic
                : DepthBeforeTangents
            )
        )
            return false;
        double middle = piece.Middle;
        if (!(piece.From < middle && middle < piece.To))
        {
            AddLine(piece);
            _depth--;
            return true;
        }

        Piece first = piece with { To = middle, HasEnd = false };
        if (!DrawSide(curve, ref first))
            return false;
        Piece second = piece with { From = middle, HasStart = false };
        if (!DrawSide(curve, ref second))
            return false;
        _depth--;
        return true;
    }

    private void AddLine(in Piece piece) => (_side > 0 ? _outer : _inner).LineTo(piece.End);

    private void FindEnds(ReadOnlySpan<Vector> curve, ref Piece piece)
    {
        if (!piece.HasStart)
        {
            (_, piece.Start, piece.StartTangent) = RayFrom(curve, piece.From);
            piece.HasStart = true;
        }

        if (!piece.HasEnd)
        {
            (_, piece.End, piece.EndTangent) = RayFrom(curve, piece.To);
            piece.HasEnd = true;
        }
    }

    // A point of the curve, the point of the side across from it, and the direction there, as long as the radius.
    private (Vector Point, Vector Side, Vector Along) RayFrom(ReadOnlySpan<Vector> curve, double t)
    {
        Vector point,
            along;
        if (curve.Length == 3)
        {
            point = Curves.PointOnQuadratic(curve, t);
            along = Curves.TangentOfQuadratic(curve, t);
            if (along.IsZero)
                along = curve[2] - curve[0];
        }
        else
        {
            point = Curves.PointOnCubic(curve, t);
            along = Curves.TangentOfCubic(curve, t);
            if (along.IsZero)
                along = DirectionAtCusp(curve, t);
        }

        if (!along.TryResize(_radius, out Vector resized))
            resized = new Vector(_radius, 0);
        return (point, point + (resized.CounterClockwise * _side), resized);
    }

    private static Vector DirectionAtCusp(ReadOnlySpan<Vector> cubic, double t)
    {
        Vector along;
        if (t <= Vector.NearlyZero)
        {
            along = cubic[2] - cubic[0];
        }
        else if (1 - t <= Vector.NearlyZero)
        {
            along = cubic[3] - cubic[1];
        }
        else
        {
            Span<Vector> halves = stackalloc Vector[7];
            Curves.SplitCubic(cubic, t, halves);
            along = halves[3] - halves[2];
            if (along.IsZero)
                along = halves[3] - halves[1];
            if (along.IsZero)
                along = halves[3] - halves[0];
        }

        return along.IsZero ? cubic[3] - cubic[0] : along;
    }

    // Finds the control point of a quadratic with the piece's ends and tangents.
    private Fit MeetTangents(ref Piece piece)
    {
        Vector a = piece.StartTangent,
            b = piece.EndTangent;
        double denominator = Vector.Cross(a, b);
        piece.TangentsOppose = false;
        if (denominator == 0 || !double.IsFinite(denominator))
        {
            piece.TangentsOppose = Vector.Dot(a, b) < 0;
            return Fit.Line;
        }

        Vector chord = piece.Start - piece.End;
        double alongA = Vector.Cross(b, chord),
            alongB = Vector.Cross(a, chord);
        if ((alongA >= 0) == (alongB >= 0))
        {
            // The tangents meet beyond an end: a line will do when both ends are near the other's tangent.
            double off = Math.Max(
                DistanceSquared(piece.Start, piece.End, piece.End + b),
                DistanceSquared(piece.End, piece.Start, piece.Start + a)
            );
            return off <= _toleranceSquared ? Fit.Line : Fit.Split;
        }

        double t = alongA / denominator;
        if (!(t > t - 1))
        {
            piece.TangentsOppose = Vector.Dot(a, b) < 0;
            return Fit.Line;
        }

        piece.Control = piece.Start + (a * t);
        return Fit.Quadratic;
    }

    private Fit CompareMiddle(ReadOnlySpan<Vector> curve, in Piece piece)
    {
        (Vector point, Vector side, _) = RayFrom(curve, piece.Middle);
        ReadOnlySpan<Vector> quad = [piece.Start, piece.Control, piece.End];
        bool close = (side - Curves.PointOnQuadratic(quad, 0.5)).LengthSquared <= _toleranceSquared;
        if (!close)
        {
            if (!IsNearBounds(quad, side))
                return Fit.Split;
            // Where the ray from the curve through its side crosses the quadratic; nearer the ends less error is allowed.
            Span<double> roots = stackalloc double[2];
            Vector ray = point - side;
            double r0 = Vector.Cross(ray, quad[0] - side),
                r1 = Vector.Cross(ray, quad[1] - side),
                r2 = Vector.Cross(ray, quad[2] - side);
            if (Curves.RootsInside(r2 + r0 - (2 * r1), 2 * (r1 - r0), r0, roots) != 1)
                return Fit.Split;
            double error = _tolerance * (1 - (Math.Abs(roots[0] - 0.5) * 2));
            close = (side - Curves.PointOnQuadratic(quad, roots[0])).LengthSquared <= error * error;
        }

        return close && !IsSharp(quad) ? Fit.Quadratic : Fit.Split;
    }

    private bool IsNearBounds(ReadOnlySpan<Vector> quad, Vector point) =>
        point.X + _tolerance >= Math.Min(Math.Min(quad[0].X, quad[1].X), quad[2].X)
        && point.X - _tolerance <= Math.Max(Math.Max(quad[0].X, quad[1].X), quad[2].X)
        && point.Y + _tolerance >= Math.Min(Math.Min(quad[0].Y, quad[1].Y), quad[2].Y)
        && point.Y - _tolerance <= Math.Max(Math.Max(quad[0].Y, quad[1].Y), quad[2].Y);

    // Whether the quadratic bends by more than a right angle.
    private static bool IsSharp(ReadOnlySpan<Vector> quad)
    {
        Vector a = quad[1] - quad[0],
            b = quad[1] - quad[2];
        double longer = Math.Max(a.LengthSquared, b.LengthSquared);
        Vector shorter = a.LengthSquared <= b.LengthSquared ? a : b;
        return shorter.TryResize(longer, out _) && Vector.Dot(a, b) > 0;
    }

    // Whether every point is close to the line between the two that lie furthest apart.
    private static bool AreInLine(ReadOnlySpan<Vector> points)
    {
        double furthest = -1;
        int from = 0,
            to = 0;
        for (int i = 0; i < points.Length; i++)
        {
            for (int j = i + 1; j < points.Length; j++)
            {
                Vector apart = points[j] - points[i];
                double distance = Math.Max(Math.Abs(apart.X), Math.Abs(apart.Y));
                if (distance > furthest)
                    (from, to, furthest) = (i, j, distance);
            }
        }

        double slop = furthest * furthest * (points.Length == 3 ? 0.000005 : 0.00001);
        for (int i = 0; i < points.Length; i++)
        {
            if (i != from && i != to && !(DistanceSquared(points[i], points[from], points[to]) <= slop))
                return false;
        }

        return true;
    }

    // From a point to a line segment.
    private static double DistanceSquared(Vector point, Vector from, Vector to)
    {
        Vector along = to - from;
        double t = Vector.Dot(along, point - from) / along.LengthSquared;
        return t is >= 0 and <= 1 ? (from + (along * t) - point).LengthSquared : (point - from).LengthSquared;
    }

    private enum Fit
    {
        Split,
        Line,
        Quadratic,
    }

    // One quadratic of a side while it is fitted.
    private record struct Piece
    {
        internal double From;
        internal double To;
        internal bool HasStart;
        internal bool HasEnd;
        internal Vector Start;
        internal Vector Control;
        internal Vector End;
        internal Vector StartTangent;
        internal Vector EndTangent;
        internal bool TangentsOppose;

        internal readonly double Middle => (From + To) / 2;
    }
}
