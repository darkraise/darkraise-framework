// Origin: https://github.com/linebender/tiny-skia/blob/v0.12.0/path/src/dash.rs
// Version: tiny-skia-path 0.12.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Stroking;

// Cuts contours into dashes by their length. A closed contour's first dash is written last, joined to the one that ends
// where the contour does, so that no seam shows there.
internal static class Dasher
{
    // A curve is measured in pieces this close to their chords, in target units.
    private const double Tolerance = 0.05;
    private const int MaxDepth = 16;

    internal static GraphicsPath Dash(
        GraphicsPath path,
        ReadOnlySpan<double> lengths,
        double offset,
        double scale,
        RectD? visible,
        int maxPoints
    )
    {
        double[] pattern = lengths.Length % 2 == 0 ? lengths.ToArray() : [.. lengths, .. lengths];
        double period = pattern.Sum();
        if (!double.IsFinite(period))
            return path;
        double phase = offset % period;
        if (phase < 0)
            phase += period;
        int first = 0;
        while (first < pattern.Length - 1 && (phase > pattern[first] || (phase == pattern[first] && phase > 0)))
            phase -= pattern[first++];
        double firstLength = Math.Max(0, pattern[first] - phase);

        var result = new OutlineBuffer(maxPoints);
        var contour = new Contour(Tolerance / scale, maxPoints);
        int next = 0;
        ReadOnlySpan<PathVerb> verbs = path.Verbs;
        for (int i = 0; i < verbs.Length; i++)
        {
            int count = verbs[i] switch
            {
                PathVerb.Close => 0,
                PathVerb.Quadratic => 2,
                PathVerb.Cubic => 3,
                _ => 1,
            };
            if (verbs[i] == PathVerb.Move)
            {
                Cut();
                contour.Start(path.Points[next]);
            }
            else
            {
                contour.Add(verbs[i], path.Points.Slice(next, count));
            }

            next += count;
        }

        Cut();
        return result.ToPath();

        void Cut()
        {
            if (contour.Length > 0)
                CutContour(contour, pattern, period, first, firstLength, scale, visible, result);
        }
    }

    private static void CutContour(
        Contour contour,
        double[] pattern,
        double period,
        int first,
        double firstLength,
        double scale,
        RectD? visible,
        OutlineBuffer result
    )
    {
        bool startsOn = first % 2 == 0;
        if (startsOn && firstLength >= contour.Length)
        {
            contour.Write(0, contour.Length, true, result);
            if (contour.IsClosed)
                result.Close();
            return;
        }

        // A dash of no length still has a direction for its caps.
        double dot = 0.001 / scale;
        bool wraps = contour.IsClosed && startsOn && firstLength > 0;
        bool lastReachesEnd = false;

        // Every dash is placed from the start of the contour, so that leaving out hidden ones moves none of the others.
        double[] starts = new double[pattern.Length + 1];
        starts[0] = firstLength;
        for (int i = first; i >= 0; i--)
            starts[0] -= pattern[i];
        for (int i = 0; i < pattern.Length; i++)
            starts[i + 1] = starts[i] + pattern[i];
        double round = 0;
        int index = first;
        if (wraps)
            Advance();
        while (true)
        {
            double at = Math.Max(0, starts[index] + (round * period));
            if (at >= contour.Length)
                break;
            // Past 2^52 periods the next one can no longer be told from this one.
            if (index == 0 && !(at + period > at && round < 1L << 52))
                throw new ImageLimitExceededException("The dashes are too short for the path's length.");
            if (index == 0 && visible is { } rectangle)
            {
                double hidden = Math.Floor(contour.HiddenFrom(at, rectangle) / period);
                if (hidden >= 1)
                {
                    round += hidden;
                    continue;
                }
            }

            if (index % 2 == 0)
            {
                double end = starts[index + 1] + (round * period);
                contour.Write(at, Math.Max(end, at + dot), true, result);
                lastReachesEnd = end >= contour.Length;
            }

            Advance();
        }

        if (wraps)
            contour.Write(0, firstLength, !lastReachesEnd, result);

        void Advance()
        {
            index++;
            if (index < pattern.Length)
                return;
            index = 0;
            round++;
        }
    }

    private sealed class Contour(double tolerance, int maxPieces)
    {
        private readonly List<Piece> _pieces = [];
        private readonly List<Vector> _points = [];
        private Vector _start;
        private Vector _end;

        // Counts every piece of every contour, those of no length too, because each costs the same time.
        private int _measured;

        internal double Length { get; private set; }

        internal bool IsClosed { get; private set; }

        internal void Start(Vector at)
        {
            _pieces.Clear();
            _points.Clear();
            _start = _end = at;
            Length = 0;
            IsClosed = false;
        }

        internal void Add(PathVerb verb, ReadOnlySpan<PointD> points)
        {
            int at = _points.Count;
            _points.Add(_end);
            foreach (PointD point in points)
                _points.Add(point);
            if (verb == PathVerb.Close)
            {
                IsClosed = true;
                _points.Add(_start);
            }

            ReadOnlySpan<Vector> curve = CollectionsMarshal.AsSpan(_points)[at..];
            foreach (Vector point in curve)
            {
                if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
                {
                    _points.RemoveRange(at, _points.Count - at);
                    return;
                }
            }

            _end = curve[^1];
            Measure(curve, at, 0, 1, curve[0], curve[^1], curve.Length == 2 ? 0 : MaxDepth);
        }

        private static Vector PointAt(ReadOnlySpan<Vector> curve, double t) =>
            curve.Length switch
            {
                2 => Curves.Between(curve[0], curve[1], t),
                3 => Curves.PointOnQuadratic(curve, t),
                _ => Curves.PointOnCubic(curve, t),
            };

        private void Measure(ReadOnlySpan<Vector> curve, int at, double t0, double t1, Vector p0, Vector p1, int depth)
        {
            double middle = (t0 + t1) / 2;
            // A curve is halved once at least, because one shaped like an S meets its chord in the middle.
            if (depth > 0)
            {
                Vector p = PointAt(curve, middle);
                bool flat = (p - Curves.Between(p0, p1, 0.5)).LengthSquared <= tolerance * tolerance;
                if (!flat || t1 - t0 > 0.3)
                {
                    Measure(curve, at, t0, middle, p0, p, depth - 1);
                    Measure(curve, at, middle, t1, p, p1, depth - 1);
                    return;
                }
            }

            if (_measured++ >= maxPieces)
                throw new ImageLimitExceededException($"The dashed path has more than {maxPieces} points.");
            double length = Math.Sqrt((p1 - p0).LengthSquared);
            if (!(Length + length > Length))
                return;
            _pieces.Add(new Piece(Length, length, at, curve.Length, t0, t1));
            Length += length;
        }

        private int Find(double distance)
        {
            int low = 0,
                high = _pieces.Count - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (_pieces[middle].Start <= distance)
                    low = middle;
                else
                    high = middle - 1;
            }

            return low;
        }

        // Writes the contour between two distances.
        internal void Write(double from, double to, bool startsNew, OutlineBuffer result)
        {
            to = Math.Min(to, Length);
            int index = Find(from);
            Piece piece = _pieces[index];
            double t = piece.At(from);
            if (startsNew)
                result.MoveTo(PointAt(CurveOf(piece), t));
            while (true)
            {
                // The pieces of one curve are written as one.
                int last = index;
                while (last + 1 < _pieces.Count && _pieces[last + 1].Points == piece.Points && _pieces[last + 1].Start < to)
                    last++;
                bool ends = last + 1 == _pieces.Count || _pieces[last + 1].Start >= to;
                WriteCurve(CurveOf(piece), t, ends ? _pieces[last].At(to) : 1, result);
                if (ends)
                    return;
                index = last + 1;
                piece = _pieces[index];
                t = 0;
            }
        }

        private ReadOnlySpan<Vector> CurveOf(Piece piece) => CollectionsMarshal.AsSpan(_points).Slice(piece.Points, piece.Count);

        private static void WriteCurve(ReadOnlySpan<Vector> curve, double t0, double t1, OutlineBuffer result)
        {
            Vector end = t1 == 1 ? curve[^1] : PointAt(curve, t1);
            switch (curve.Length)
            {
                case 2:
                    result.LineTo(end);
                    break;
                case 3:
                    Vector from = PointAt(curve, t0);
                    result.QuadraticTo(from + (Curves.TangentAlong(curve, t0) * ((t1 - t0) / 2)), end);
                    break;
                default:
                    double third = (t1 - t0) / 3;
                    result.CubicTo(
                        PointAt(curve, t0) + (Curves.TangentAlong(curve, t0) * third),
                        end - (Curves.TangentAlong(curve, t1) * third),
                        end
                    );
                    break;
            }
        }

        // How far the line that holds a distance runs on outside a rectangle; 0 on a curve.
        internal double HiddenFrom(double distance, RectD visible)
        {
            Piece piece = _pieces[Find(distance)];
            if (piece.Count != 2)
                return 0;
            ReadOnlySpan<Vector> line = CurveOf(piece);
            double t = piece.At(distance);
            Vector from = PointAt(line, t),
                along = line[1] - line[0];
            double enter = t,
                leave = 1;
            bool crosses =
                Clip(from.X, along.X, visible.X, visible.X + visible.Width)
                && Clip(from.Y, along.Y, visible.Y, visible.Y + visible.Height)
                && enter < leave;
            return ((crosses ? enter : 1) - t) * piece.Length;

            bool Clip(double at, double step, double low, double high)
            {
                if (step == 0)
                    return at >= low && at <= high;
                double a = t + ((low - at) / step),
                    b = t + ((high - at) / step);
                enter = Math.Max(enter, Math.Min(a, b));
                leave = Math.Min(leave, Math.Max(a, b));
                return true;
            }
        }

        // Part of a curve that is as good as straight.
        private readonly record struct Piece(double Start, double Length, int Points, int Count, double T0, double T1)
        {
            internal double At(double distance) => T0 + (Math.Clamp((distance - Start) / Length, 0, 1) * (T1 - T0));
        }
    }
}
