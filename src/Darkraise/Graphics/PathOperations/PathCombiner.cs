using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

// Combines two shapes. Their outlines are cut where they meet, so that each piece has one winding on either side of it all
// along; the pieces with the result on exactly one side are its outline.
internal sealed class PathCombiner
{
    // How many steps of comparing and cutting pieces a point of the limit stands for.
    private const long StepsPerPoint = 64;

    private readonly int _maxPoints;
    private readonly CancellationToken _cancellationToken;
    private readonly List<Segment> _segments = [];
    private readonly List<Piece> _pieces = [];
    private readonly Dictionary<(long, long), List<int>> _cells = [];
    private readonly List<PointD> _vertices = [];

    // Two points this close are one.
    private double _near;
    private long _steps;

    private PathCombiner(int maxPoints, CancellationToken cancellationToken) =>
        (_maxPoints, _cancellationToken) = (maxPoints, cancellationToken);

    internal static GraphicsPath Combine(
        GraphicsPath first,
        FillRule firstRule,
        GraphicsPath second,
        FillRule secondRule,
        PathOperation operation,
        GraphicsLimits limits,
        CancellationToken cancellationToken
    )
    {
        var combiner = new PathCombiner(limits.MaxPathPoints, cancellationToken);
        combiner.Read(first, 0);
        combiner.Read(second, 1);
        if (combiner._pieces.Count == 0)
            return GraphicsPath.Empty;
        combiner.Cut();
        return combiner.Join(combiner.Select(firstRule, secondRule, operation));
    }

    private void Read(GraphicsPath path, int side)
    {
        PointD start = default,
            at = default;
        int next = 0;
        foreach (PathVerb verb in path.Verbs)
        {
            ReadOnlySpan<PointD> p = path.Points[next..];
            switch (verb)
            {
                case PathVerb.Move:
                    Add(new Segment(at, start, default, default, 2));
                    start = at = IsFinite(p[..1]) ? p[0] : at;
                    next++;
                    break;
                case PathVerb.Line:
                    if (IsFinite(p[..1]))
                        Add(new Segment(at, p[0], default, default, 2));
                    next++;
                    break;
                case PathVerb.Quadratic:
                    if (IsFinite(p[..2]))
                        Add(new Segment(at, p[0], p[1], default, 3));
                    next += 2;
                    break;
                case PathVerb.Cubic:
                    if (IsFinite(p[..3]))
                        Add(new Segment(at, p[0], p[1], p[2], 4));
                    next += 3;
                    break;
                default:
                    Add(new Segment(at, start, default, default, 2));
                    break;
            }
        }

        Add(new Segment(at, start, default, default, 2));

        void Add(in Segment segment)
        {
            at = segment.End;
            if (segment.IsLine && segment.Start == segment.End)
                return;
            var places = new List<double> { 0 };
            segment.AddTurns(places);
            places.Sort();
            places.Add(1);
            for (int i = 1; i < places.Count; i++)
            {
                if (places[i] > places[i - 1])
                    _pieces.Add(new Piece(_segments.Count, side, places[i - 1], places[i]));
            }

            _segments.Add(segment);
            Check(_pieces.Count);
        }
    }

    private static bool IsFinite(ReadOnlySpan<PointD> points)
    {
        foreach (PointD point in points)
        {
            if (!(Math.Abs(point.X) < 1e150 && Math.Abs(point.Y) < 1e150))
                return false;
        }

        return true;
    }

    private void Check(int points)
    {
        if (points > _maxPoints)
            throw new ImageLimitExceededException($"The combined paths have more than {_maxPoints} points.");
    }

    private void Step(int count = 1)
    {
        long before = _steps;
        _steps += count;
        if (_steps > _maxPoints * StepsPerPoint)
            throw new ImageLimitExceededException("The combined paths cross each other too often.");
        if (before >> 16 != _steps >> 16)
            _cancellationToken.ThrowIfCancellationRequested();
    }

    // Cuts every piece where another one crosses or touches it, and gives its ends their vertices.
    private void Cut()
    {
        double left = double.PositiveInfinity,
            top = double.PositiveInfinity,
            right = double.NegativeInfinity,
            bottom = double.NegativeInfinity;
        var boxes = new Box[_pieces.Count];
        for (int i = 0; i < boxes.Length; i++)
        {
            Box box = boxes[i] = BoxOf(_pieces[i], _pieces[i].From, _pieces[i].To);
            (left, top) = (Math.Min(left, box.Left), Math.Min(top, box.Top));
            (right, bottom) = (Math.Max(right, box.Right), Math.Max(bottom, box.Bottom));
        }

        double size = Math.Max(Math.Max(right - left, bottom - top), 1e-6 * Math.Max(Largest(left, right), Largest(top, bottom)));
        _near = size * 1e-9;
        // The ends of the segments first, so that a vertex near one has its very place.
        foreach (Segment segment in _segments)
            Vertex(segment.Start);

        var cuts = new List<double>[_pieces.Count];
        for (int i = 0; i < cuts.Length; i++)
            cuts[i] = [_pieces[i].From, _pieces[i].To];
        int[] order = [.. Enumerable.Range(0, boxes.Length)];
        Array.Sort(order, (a, b) => boxes[a].Left.CompareTo(boxes[b].Left));
        var open = new List<int>();
        int found = _pieces.Count;
        foreach (int i in order)
        {
            Step(open.Count + 1);
            open.RemoveAll(other => boxes[other].Right < boxes[i].Left - _near);
            foreach (int other in open)
            {
                if (!boxes[i].Touches(boxes[other], _near))
                    continue;
                int before = cuts[i].Count + cuts[other].Count;
                Meet(_pieces[i], cuts[i], _pieces[other], cuts[other]);
                Check(found += cuts[i].Count + cuts[other].Count - before);
            }

            open.Add(i);
        }

        var pieces = new List<Piece>();
        for (int i = 0; i < cuts.Length; i++)
        {
            cuts[i].Sort();
            Piece piece = _pieces[i];
            double from = cuts[i][0];
            int start = Vertex(PointOf(piece, from));
            for (int k = 1; k < cuts[i].Count; k++)
            {
                int end = Vertex(PointOf(piece, cuts[i][k]));
                if (end == start)
                    continue;
                pieces.Add(piece with { From = from, To = cuts[i][k], Start = start, End = end });
                (from, start) = (cuts[i][k], end);
            }
        }

        _pieces.Clear();
        _pieces.AddRange(pieces);

        static double Largest(double a, double b) => Math.Max(Math.Abs(a), Math.Abs(b));
    }

    private PointD PointOf(in Piece piece, double t) => _segments[piece.Segment].At(t);

    // A piece runs one way in x and in y, so its ends are its box's corners.
    private Box BoxOf(in Piece piece, double from, double to)
    {
        PointD a = PointOf(piece, from),
            b = PointOf(piece, to);
        return new Box(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
    }

    private void Meet(in Piece a, List<double> cutsA, in Piece b, List<double> cutsB)
    {
        // An end that lies on the other piece cuts it there. Two that lie on each other between their ends meet nowhere else.
        int before = cutsA.Count;
        int ends = End(a, a.From, b, cutsB) + End(a, a.To, b, cutsB) + End(b, b.From, a, cutsA) + End(b, b.To, a, cutsA);
        if (ends >= 2 && LieTogether(a, [a.From, a.To, .. cutsA[before..]], b))
            return;
        Meet(a, a.From, a.To, cutsA, b, b.From, b.To, cutsB, 0);
    }

    private int End(in Piece of, double at, in Piece on, List<double> cuts)
    {
        Step();
        PointD point = PointOf(of, at);
        double t = Nearest(on, point);
        if (Distance(PointOf(on, t), point) > _near)
            return 0;
        cuts.Add(t);
        return 1;
    }

    // Whether the part of a between the first and the last of some places that lie on b runs along b.
    private bool LieTogether(in Piece a, ReadOnlySpan<double> places, in Piece b)
    {
        double first = double.PositiveInfinity,
            last = double.NegativeInfinity;
        foreach (double t in places)
        {
            if (!On(a, t, b))
                continue;
            (first, last) = (Math.Min(first, t), Math.Max(last, t));
        }

        if (!(last > first) || Distance(PointOf(a, first), PointOf(a, last)) <= 4 * _near)
            return false;
        for (int i = 1; i < 8; i++)
        {
            if (!On(a, first + ((last - first) * i / 8), b))
                return false;
        }

        return true;
    }

    private bool On(in Piece a, double t, in Piece b)
    {
        PointD point = PointOf(a, t);
        return Distance(PointOf(b, Nearest(b, point)), point) <= _near;
    }

    // The place of a piece that has a point's x or the one that has its y, whichever is closer to the point: where a piece
    // turns across an axis, that axis tells its place badly.
    private double Nearest(in Piece piece, PointD point)
    {
        double x = WhereX(piece, point.X),
            y = WhereY(piece, point.Y);
        return Distance(PointOf(piece, x), point) <= Distance(PointOf(piece, y), point) ? x : y;
    }

    private double WhereX(in Piece piece, double x)
    {
        Segment segment = _segments[piece.Segment];
        double from = segment.At(piece.From).X,
            to = segment.At(piece.To).X;
        if (segment.IsLine)
            return Share(piece, (x - from) / (to - from));
        double low = piece.From,
            high = piece.To;
        for (int i = 0; i < 52 && low < high; i++)
        {
            double middle = (low + high) / 2;
            if (segment.At(middle).X < x == from < to)
                low = middle;
            else
                high = middle;
        }

        Step();
        return (low + high) / 2;
    }

    private double WhereY(in Piece piece, double y)
    {
        Segment segment = _segments[piece.Segment];
        double from = segment.At(piece.From).Y,
            to = segment.At(piece.To).Y;
        if (segment.IsLine)
            return Share(piece, (y - from) / (to - from));
        double low = piece.From,
            high = piece.To;
        for (int i = 0; i < 52 && low < high; i++)
        {
            double middle = (low + high) / 2;
            if (segment.At(middle).Y < y == from < to)
                low = middle;
            else
                high = middle;
        }

        Step();
        return (low + high) / 2;
    }

    private static double Share(in Piece piece, double share) =>
        share > 0 ? piece.From + (Math.Min(share, 1) * (piece.To - piece.From)) : piece.From;

    // Halves the parts until they are as good as lines, and cuts the pieces where those cross.
    private void Meet(
        in Piece a,
        double a0,
        double a1,
        List<double> cutsA,
        in Piece b,
        double b0,
        double b1,
        List<double> cutsB,
        int depth
    )
    {
        Step();
        if (
            !BoxOf(a, a0, a1).Touches(BoxOf(b, b0, b1), _near)
            || AreApart(a, a0, a1, b, b0, b1)
            || AreApart(b, b0, b1, a, a0, a1)
        )
            return;
        bool flatA = IsFlat(a, a0, a1, _near / 8),
            flatB = IsFlat(b, b0, b1, _near / 8);
        if (!(flatA && flatB) && TryClose(a, a0, a1, cutsA, b, b0, b1, cutsB))
            return;
        if ((flatA && flatB) || depth >= 90)
        {
            Cross(a, a0, a1, cutsA, b, b0, b1, cutsB);
            return;
        }

        // The longer one, so that both parts close in on the place where they meet, a line too.
        if (Distance(PointOf(a, a0), PointOf(a, a1)) >= Distance(PointOf(b, b0), PointOf(b, b1)))
        {
            double middle = (a0 + a1) / 2;
            Meet(a, a0, middle, cutsA, b, b0, b1, cutsB, depth + 1);
            Meet(a, middle, a1, cutsA, b, b0, b1, cutsB, depth + 1);
        }
        else
        {
            double middle = (b0 + b1) / 2;
            Meet(a, a0, a1, cutsA, b, b0, middle, cutsB, depth + 1);
            Meet(a, a0, a1, cutsA, b, middle, b1, cutsB, depth + 1);
        }
    }

    // Whether a line along the chord of one part lies between both. Curves that run side by side are told apart by it as soon
    // as they bend less than the gap, where their boxes overlap until the parts are as short as the gap.
    private bool AreApart(in Piece a, double a0, double a1, in Piece b, double b0, double b1)
    {
        PointD from = PointOf(a, a0),
            to = PointOf(a, a1);
        double length = Distance(from, to);
        if (!(length > 0))
            return false;
        double x = (to.X - from.X) / length,
            y = (to.Y - from.Y) / length;
        (double low, double high) = _segments[a.Segment].Across(a0, a1, from, x, y);
        (double lowB, double highB) = _segments[b.Segment].Across(b0, b1, from, x, y);
        return lowB > high + _near || highB < low - _near;
    }

    // Parts that are nearly lines and cross at a clear angle do so once at most: Newton's method goes straight there. False
    // when the parts must be halved first.
    private bool TryClose(
        in Piece a,
        double a0,
        double a1,
        List<double> cutsA,
        in Piece b,
        double b0,
        double b1,
        List<double> cutsB
    )
    {
        PointD p = PointOf(a, a0),
            pEnd = PointOf(a, a1),
            q = PointOf(b, b0),
            qEnd = PointOf(b, b1);
        double lengthA = Distance(p, pEnd),
            lengthB = Distance(q, qEnd);
        double turn = Turn(p, pEnd, q, qEnd);
        if (!(Math.Abs(turn) > 0.2 * lengthA * lengthB) || Math.Min(lengthA, lengthB) < 16 * _near)
            return false;
        double bend = Math.Min(lengthA, lengthB) / 64;
        if (!IsFlat(a, a0, a1, bend) || !IsFlat(b, b0, b1, bend))
            return false;
        double s = 0.5,
            t = 0.5;
        for (int i = 0; i < 12; i++)
        {
            // The slope of a flat part is close to its chord's, which stands in for it; each round leaves a small share.
            PointD x = PointOf(a, a0 + (s * (a1 - a0))),
                y = PointOf(b, b0 + (t * (b1 - b0)));
            if (Distance(x, y) <= _near / 16)
            {
                if (s is >= 0 and <= 1 && t is >= 0 and <= 1)
                {
                    cutsA.Add(a0 + (s * (a1 - a0)));
                    cutsB.Add(b0 + (t * (b1 - b0)));
                }

                return true;
            }

            double stepS = Turn(x, y, q, qEnd) / turn,
                stepT = Turn(x, y, p, pEnd) / turn;
            // Outside both parts by more than their bend, so nothing crosses here.
            if (i == 0 && (Math.Abs(stepS) > 0.75 || Math.Abs(stepT) > 0.75))
                return true;
            (s, t) = (s + stepS, t + stepT);
            if (!(s is >= 0 and <= 1 && t is >= 0 and <= 1))
                return false;
        }

        return false;
    }

    private static double Turn(PointD a, PointD aEnd, PointD b, PointD bEnd) =>
        ((aEnd.X - a.X) * (bEnd.Y - b.Y)) - ((aEnd.Y - a.Y) * (bEnd.X - b.X));

    private bool IsFlat(in Piece piece, double from, double to, double slack)
    {
        Segment segment = _segments[piece.Segment];
        if (segment.IsLine)
            return true;
        PointD a = segment.At(from),
            b = segment.At(to);
        return Off(0.25) && Off(0.5) && Off(0.75);

        bool Off(double t)
        {
            PointD point = segment.At(from + ((to - from) * t));
            var chord = new PointD(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t));
            return Distance(point, chord) <= slack;
        }
    }

    private void Cross(in Piece a, double a0, double a1, List<double> cutsA, in Piece b, double b0, double b1, List<double> cutsB)
    {
        PointD p = PointOf(a, a0),
            pEnd = PointOf(a, a1),
            q = PointOf(b, b0),
            qEnd = PointOf(b, b1);
        double ux = pEnd.X - p.X,
            uy = pEnd.Y - p.Y,
            vx = qEnd.X - q.X,
            vy = qEnd.Y - q.Y;
        double turn = (ux * vy) - (uy * vx),
            lengthA = Math.Sqrt((ux * ux) + (uy * uy)),
            lengthB = Math.Sqrt((vx * vx) + (vy * vy));
        // Lines side by side meet at their ends, if at all, and those are cuts already.
        if (Math.Abs(turn) <= 1e-12 * lengthA * lengthB)
            return;
        double s = (((q.X - p.X) * vy) - ((q.Y - p.Y) * vx)) / turn,
            t = (((q.X - p.X) * uy) - ((q.Y - p.Y) * ux)) / turn;
        double slackA = _near / lengthA,
            slackB = _near / lengthB;
        if (!(s >= -slackA && s <= 1 + slackA && t >= -slackB && t <= 1 + slackB))
            return;
        cutsA.Add(a0 + (Math.Clamp(s, 0, 1) * (a1 - a0)));
        cutsB.Add(b0 + (Math.Clamp(t, 0, 1) * (b1 - b0)));
    }

    private static double Distance(PointD a, PointD b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    private int Vertex(PointD at)
    {
        double cell = _near * 8;
        long column = (long)Math.Floor(at.X / cell),
            row = (long)Math.Floor(at.Y / cell);
        for (long y = row - 1; y <= row + 1; y++)
        {
            for (long x = column - 1; x <= column + 1; x++)
            {
                if (!_cells.TryGetValue((x, y), out List<int>? there))
                    continue;
                foreach (int index in there)
                {
                    if (Distance(_vertices[index], at) <= 4 * _near)
                        return index;
                }
            }
        }

        ref List<int>? list = ref CollectionsMarshal.GetValueRefOrAddDefault(_cells, (column, row), out _);
        (list ??= []).Add(_vertices.Count);
        _vertices.Add(at);
        return _vertices.Count - 1;
    }

    // The pieces that bound the result, each with the result on its left where y goes down.
    private List<Piece> Select(FillRule firstRule, FillRule secondRule, PathOperation operation)
    {
        var rows = new RangeTree([.. _pieces.Select(piece => Range(_vertices[piece.Start].Y, _vertices[piece.End].Y))]);
        var columns = new RangeTree([.. _pieces.Select(piece => Range(_vertices[piece.Start].X, _vertices[piece.End].X))]);
        var twins = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < _pieces.Count; i++)
        {
            Piece piece = _pieces[i];
            (int, int) key = (Math.Min(piece.Start, piece.End), Math.Max(piece.Start, piece.End));
            ref List<int>? list = ref CollectionsMarshal.GetValueRefOrAddDefault(twins, key, out _);
            (list ??= []).Add(i);
        }

        var selected = new List<Piece>();
        bool[] done = new bool[_pieces.Count];
        for (int i = 0; i < _pieces.Count; i++)
        {
            if (done[i])
                continue;
            Piece piece = _pieces[i];
            PointD a = _vertices[piece.Start],
                b = _vertices[piece.End],
                middle = PointOf(piece, (piece.From + piece.To) / 2);
            bool steep = Math.Abs(b.Y - a.Y) >= Math.Abs(b.X - a.X);

            // What lies on top of this piece crosses with it, whichever way each goes.
            int[] own = new int[2];
            foreach (int twin in twins[(Math.Min(piece.Start, piece.End), Math.Max(piece.Start, piece.End))])
            {
                Step();
                if (twin != i && (done[twin] || !LiesNear(_pieces[twin], middle)))
                    continue;
                done[twin] = true;
                own[_pieces[twin].Side] += Sign(_pieces[twin], steep);
            }

            int[] far = CountBeyond(steep ? rows : columns, middle, steep, i);
            bool farIn = IsIn(far[0], far[1]),
                nearIn = IsIn(far[0] + own[0], far[1] + own[1]);
            if (farIn == nearIn)
                continue;
            // The far side is the one to the right of a steep piece, or below a flat one.
            bool farIsLeft = steep ? b.Y < a.Y : b.X > a.X;
            selected.Add(farIn == farIsLeft ? piece : piece.Backwards());
        }

        return selected;

        bool IsIn(int first, int second)
        {
            bool one = firstRule == FillRule.NonZero ? first != 0 : (first & 1) != 0,
                two = secondRule == FillRule.NonZero ? second != 0 : (second & 1) != 0;
            return operation switch
            {
                PathOperation.Union => one || two,
                PathOperation.Intersection => one && two,
                PathOperation.Difference => one && !two,
                _ => one != two,
            };
        }

        int[] CountBeyond(RangeTree tree, PointD from, bool toTheRight, int except)
        {
            int[] windings = new int[2];
            double line = toTheRight ? from.Y : from.X;
            (int, int) skipped = Key(_pieces[except]);
            for (int i = Next(0); i >= 0; i = Next(i + 1))
            {
                Piece other = _pieces[i];
                PointD a = _vertices[other.Start],
                    b = _vertices[other.End];
                bool crosses = toTheRight ? a.Y <= line != b.Y <= line : a.X <= line != b.X <= line;
                if (!crosses || (Key(other) == skipped && LiesNear(other, from)))
                    continue;
                (double low, double high) = toTheRight ? Range(a.X, b.X) : Range(a.Y, b.Y);
                double at = toTheRight ? from.X : from.Y;
                bool beyond =
                    low > at
                    || (
                        high > at
                        && (toTheRight ? PointOf(other, WhereY(other, line)).X : PointOf(other, WhereX(other, line)).Y) > at
                    );
                if (beyond)
                    windings[other.Side] += Sign(other, toTheRight);
            }

            return windings;

            int Next(int index)
            {
                int found = tree.Next(index, line, out int looked);
                Step(looked);
                return found;
            }
        }

        static (int, int) Key(in Piece piece) => (Math.Min(piece.Start, piece.End), Math.Max(piece.Start, piece.End));

        bool LiesNear(in Piece piece, PointD point) => Distance(PointOf(piece, Nearest(piece, point)), point) <= 16 * _near;

        int Sign(in Piece piece, bool steep)
        {
            PointD a = _vertices[piece.Start],
                b = _vertices[piece.End];
            return (steep ? b.Y > a.Y : b.X > a.X) ? 1 : -1;
        }

        static (double, double) Range(double a, double b) => a < b ? (a, b) : (b, a);
    }

    private GraphicsPath Join(List<Piece> pieces)
    {
        var leaving = new Dictionary<int, List<int>>();
        for (int i = 0; i < pieces.Count; i++)
        {
            ref List<int>? list = ref CollectionsMarshal.GetValueRefOrAddDefault(leaving, pieces[i].Start, out _);
            (list ??= []).Add(i);
        }

        var path = new PathBuilder();
        bool[] used = new bool[pieces.Count];
        var contour = new List<Piece>();
        for (int first = 0; first < pieces.Count; first++)
        {
            if (used[first])
                continue;
            contour.Clear();
            for (int i = first; i >= 0; i = Following(pieces[i]))
            {
                used[i] = true;
                if (contour.Count > 0 && contour[^1].Continues(pieces[i]))
                    contour[^1] = contour[^1] with { To = pieces[i].To, End = pieces[i].End };
                else
                    contour.Add(pieces[i]);
            }

            if (contour.Count > 1 && contour[^1].Continues(contour[0]))
            {
                contour[0] = contour[0] with { From = contour[^1].From, Start = contour[^1].Start };
                contour.RemoveAt(contour.Count - 1);
            }

            PointD start = _vertices[contour[0].Start];
            path.MoveTo(start.X, start.Y);
            foreach (Piece piece in contour)
                _segments[piece.Segment].Write(piece.From, piece.To, _vertices[piece.Start], _vertices[piece.End], path);
            path.Close();
        }

        return path.ToPath();

        // Where several pieces leave a vertex, the one that turns most to the outside, so that shapes that touch in a point
        // stay apart.
        int Following(in Piece piece)
        {
            if (!leaving.TryGetValue(piece.End, out List<int>? next))
                return -1;
            int best = -1;
            double most = double.NegativeInfinity;
            PointD at = _vertices[piece.End];
            foreach (int i in next)
            {
                Step();
                if (used[i])
                    continue;
                if (next.Count == 1)
                    return i;
                PointD before = Beside(piece, piece.To, piece.From),
                    after = Beside(pieces[i], pieces[i].From, pieces[i].To);
                double angle = Math.Atan2(
                    ((at.X - before.X) * (after.Y - at.Y)) - ((at.Y - before.Y) * (after.X - at.X)),
                    ((at.X - before.X) * (after.X - at.X)) + ((at.Y - before.Y) * (after.Y - at.Y))
                );
                if (angle > most)
                    (best, most) = (i, angle);
            }

            return best;
        }

        PointD Beside(in Piece piece, double from, double to) => PointOf(piece, from + ((to - from) / 64));
    }

    // A part of a segment that runs one way in x and in y, from one place to another, which lies before it when the piece is
    // used backwards.
    private readonly record struct Piece(int Segment, int Side, double From, double To, int Start = -1, int End = -1)
    {
        internal Piece Backwards() => new(Segment, Side, To, From, End, Start);

        internal bool Continues(in Piece next) =>
            Segment == next.Segment && End == next.Start && To == next.From && From < To == next.From < next.To;
    }

    private readonly record struct Box(double Left, double Top, double Right, double Bottom)
    {
        internal bool Touches(in Box other, double slack) =>
            Left <= other.Right + slack
            && other.Left <= Right + slack
            && Top <= other.Bottom + slack
            && other.Top <= Bottom + slack;
    }
}
