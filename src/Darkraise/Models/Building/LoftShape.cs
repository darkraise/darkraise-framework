using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>A skin round ovals whose sizes are given row by row.</summary>
[Experimental("DRMODEL001")]
internal sealed class LoftShape : Shape
{
    private const int Right = 0;
    private const int Left = 1;
    private const int Front = 2;
    private const int Back = 3;
    private const int Widest = 4;
    private const int RoundFront = 5;
    private const int RoundBack = 6;
    private static readonly string[] Measures = ["right", "left", "front", "back", "widest", "round front", "round back"];

    private static readonly FormatKey Rows = new(
        "rows",
        """{ "<row>": [right, left, front, back, widest, round front, round back], … }""",
        "Two rows or more, each with the oval there: x of its right and left end, y of its front and back. The last three may be left off: y of the widest point (else halfway), and the roundness of the front and of the back half (else round). null leaves a number to the other rows: every number runs softly through the rows that give it."
    );
    private static readonly FormatKey Axis = new(
        "axis",
        "\"r\" or \"y\"; \"r\" when missing",
        "What the rows follow. With \"y\" the keys of rows are depths and each oval stands upright: [right, left, upper row, lower row, …], as for a foot. There 0 degrees is above and 180 below, and the round front is that of the upper half, the round back that of the lower."
    );
    private static readonly CountKey Columns = new("columns", 3, MostSteps, "24", "The points round each oval.");
    private static readonly CountKey Steps = new(
        "steps",
        1,
        MostSteps,
        "every given row and one between each two",
        "The rows of faces, evenly from the first row to the last."
    );
    private static readonly FormatKey At = new(
        "at",
        "[row, …]",
        "Rows to put points on, in addition to steps; without steps, only these: then name the first and the last of rows too, or the shape ends before them. With top or bottom the whole length is drawn out between the two edges, and these rows go with it: each keeps its share of the way from the first of rows to the last."
    );
    private static readonly NumberKey Round = new(
        "round",
        0.5,
        20,
        2.2,
        "How full the ovals are: 2 is an oval, 4 nearly a box, 1 a diamond."
    );
    private static readonly NumberKey Crowd = new(
        "crowd",
        0.2,
        5,
        1,
        "Above 1 the columns stand closer together in front, for a face; below 1 behind."
    );
    private static readonly FormatKey Arc = new(
        "arc",
        "[from, to] in degrees",
        "Only this piece of the round: 0 is the front, 90 the own left, 180 the back, 270 or -90 the own right. These four are the ends of the oval whatever its sizes; an angle between them is one on a circle that is then drawn out to the oval, so it is not the angle you see from the middle. It has open edges until thickness closes them."
    );
    private static readonly FormatKey Top = new(
        "top",
        "a row, or { \"<degrees>\": row, … }",
        "Where the shape begins, by angle as in arc; a table up to 180 degrees counts for both sides. The first of rows when missing."
    );
    private static readonly FormatKey Bottom = new("bottom", "like top", "Where the shape ends. The last of rows when missing.");
    private static readonly FormatKey Edges = new(
        "edges",
        "\"cut\" or \"bend\"; \"cut\" when missing",
        "What top and bottom do. \"cut\": the shape stays as its rows say and is cut off there. \"bend\": all its rows bend with the edges, as a waistband that dips in front."
    );
    private static readonly FlagKey Lids = new(
        "lids",
        true,
        "Whether the two ends are closed. Give false for cloth that gets a thickness."
    );

    public static readonly ShapeKind Kind = new(
        new FormatPage(
            "loft",
            "A skin round ovals whose sizes you read off the pictures row by row: the width from the front, the depth from the side. For a head, a neck, a trunk, a leg, a skirt.",
            [Rows, Axis, Columns, Steps, At, Round, Crowd, Arc, Top, Bottom, Edges, Lids],
            """
            { "name": "shirt", "shape": "loft", "colour": "#C04040", "columns": 32, "steps": 8, "lids": false,
              "rows": { "60": [-30, 30, -18, 20, 2], "90": [-26, 26, -20, null], "130": [-32, 32, -19, 22, 2, 2.6, 2.2] },
              "top": { "0": 74, "40": 62, "180": 60 },
              "modifiers": [{ "kind": "thickness", "by": 2 }] }
            """
        ),
        node => new LoftShape(node)
    );

    private readonly SoftCurve?[] _measures = new SoftCurve?[Measures.Length];
    private readonly bool _alongY;
    private readonly int _columns;
    private readonly double[] _shares;
    private readonly double _first;
    private readonly double _last;
    private readonly double _round;
    private readonly double _crowd;
    private readonly (double From, double To)? _arc;
    private readonly AngleTable? _top;
    private readonly AngleTable? _bottom;
    private readonly bool _bend;
    private readonly bool _lids;

    private LoftShape(FileNode node)
    {
        FileNode table = Rows.Need(node);
        double[] rows = ReadRows(table);
        (_first, _last) = (rows[0], rows[^1]);
        _alongY = Choice(Axis, node, "r", "y");
        _columns = Columns.Read(node) ?? 24;
        _round = Round.Read(node);
        _crowd = Crowd.Read(node);
        _shares = ReadShares(node, rows);
        _arc = ReadArc(Arc, node);
        _top = Top.Find(node) is FileNode top ? new AngleTable(top) : null;
        _bottom = Bottom.Find(node) is FileNode bottom ? new AngleTable(bottom) : null;
        _bend = Choice(Edges, node, "cut", "bend");
        _lids = Lids.Read(node) && _arc is null;
    }

    public override long Points => Surface.CountOf(_shares.Length, _columns, _lids);

    public override bool IsClosed => _lids;

    public override int RowPoints => _columns;

    public override Surface Make(Others others, CancellationToken cancellationToken)
    {
        double[] angles = Angles();
        var places = new Spot[_shares.Length * _columns];
        for (int i = 0; i < _shares.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double given = _first + ((_last - _first) * _shares[i]);
            for (int j = 0; j < _columns; j++)
            {
                double top = _top?.At(angles[j]) ?? _first;
                double bottom = _bottom?.At(angles[j]) ?? _last;
                double row = top + ((bottom - top) * _shares[i]);
                places[(i * _columns) + j] = OvalAt(_bend ? given : row, row, angles[j]);
            }
        }

        var surface = Surface.OfGrid(
            places,
            _columns,
            _arc is null,
            _lids,
            _shares,
            _arc is null ? [.. angles.Select(angle => angle / 360)] : null,
            cancellationToken
        );
        if (_arc is not null && FacesInwards(surface))
            surface.Turn();
        return surface;
    }

    /// <summary>Whether a piece of the round faces the ovals' middles: along y, or with the edges the other way round, it does.</summary>
    private bool FacesInwards(Surface surface)
    {
        double outwards = 0;
        foreach ((int a, int b, int c) in surface.Triangles())
        {
            // The middle of the oval the point was made from, beside the point.
            Spot place = surface.Places[a];
            double row = _alongY ? place.Y : place.R;
            Spot middle = MiddleAt(_bend ? _first + ((_last - _first) * _shares[a / _columns]) : row);
            middle = _alongY ? new Spot(middle.X, row, middle.Y) : middle with { R = row };
            outwards += Spot.Dot(Spot.Outward(place, surface.Places[b], surface.Places[c]), place - middle);
        }

        return outwards < 0;
    }

    /// <summary>The first row it was given.</summary>
    public double First => _first;

    /// <summary>The last row it was given.</summary>
    public double Last => _last;

    /// <summary>Whether its rows are rows of the picture.</summary>
    public bool IsUpright => !_alongY;

    /// <summary>The middle between right and left and the widest place's depth in a row.</summary>
    public Spot MiddleAt(double row)
    {
        double front = _measures[Front]!.At(row);
        double back = _measures[Back]!.At(row);
        double widest = _measures[Widest]?.At(row) ?? ((front + back) / 2);
        return new Spot(
            (_measures[Right]!.At(row) + _measures[Left]!.At(row)) / 2,
            Math.Clamp(widest, Math.Min(front, back), Math.Max(front, back)),
            row
        );
    }

    /// <summary>Whether a point lies inside the oval of a row.</summary>
    public bool Holds(double x, double y, double row)
    {
        Spot middle = MiddleAt(row);
        double half = (_measures[Left]!.At(row) - _measures[Right]!.At(row)) / 2;
        bool isFront = y < middle.Y;
        double deep = Math.Abs(_measures[isFront ? Front : Back]!.At(row) - middle.Y);
        double round = _measures[isFront ? RoundFront : RoundBack]?.At(row) ?? _round;
        return half > 0
            && deep > 0
            && Math.Pow(Math.Abs(x - middle.X) / half, round) + Math.Pow(Math.Abs(y - middle.Y) / deep, round) < 1;
    }

    /// <summary>The row where the shape's top lies over a point that <paramref name="row"/> holds.</summary>
    public double TopAt(double x, double y, double row)
    {
        (double above, double below) = (_first, row);
        for (int i = 0; i < 40; i++)
        {
            double half = (above + below) / 2;
            if (Holds(x, y, half))
                below = half;
            else
                above = half;
        }

        return below;
    }

    /// <summary>The point at an angle of the oval of row <paramref name="given"/>, put at <paramref name="row"/>.</summary>
    public Spot OvalAt(double given, double row, double degrees)
    {
        (double sin, double cos) = Math.SinCos(degrees * Math.PI / 180);
        double right = _measures[Right]!.At(given);
        double left = _measures[Left]!.At(given);
        double front = _measures[Front]!.At(given);
        double back = _measures[Back]!.At(given);
        (double middle, double widest, _) = MiddleAt(given);
        double round = _measures[cos > 0 ? RoundFront : RoundBack]?.At(given) ?? _round;
        double across = middle + ((left - right) / 2 * Math.Sign(sin) * Math.Pow(Math.Abs(sin), 2 / round));
        double depth = widest + (((cos > 0 ? front : back) - widest) * Math.Pow(Math.Abs(cos), 2 / round));
        return _alongY ? new Spot(across, row, depth) : new Spot(across, depth, row);
    }

    private double[] Angles()
    {
        var angles = new double[_columns];
        for (int j = 0; j < _columns; j++)
        {
            if (_arc is (double from, double to))
            {
                angles[j] = from + ((to - from) * j / (_columns - 1));
                continue;
            }

            double round = (double)j / _columns;
            double half = round <= 0.5 ? 2 * round : 2 - (2 * round);
            double degrees = 180 * Math.Pow(half, _crowd);
            angles[j] = round <= 0.5 ? degrees : 360 - degrees;
        }

        return angles;
    }

    /// <summary>A piece of the round in degrees, or null when the key is missing.</summary>
    internal static (double From, double To)? ReadArc(FormatKey key, FileNode owner)
    {
        if (key.Find(owner) is not FileNode arc)
            return null;
        FileNode[] ends = arc.Items(2, 2);
        (double from, double to) = (ends[0].Number(-360, 360), ends[1].Number(-360, 360));
        return to > from && to - from < 360
            ? (from, to)
            : throw arc.Refuse("the second angle has to be the greater one, by less than 360");
    }

    private double[] ReadRows(FileNode table)
    {
        var rows = new List<(double Row, double?[] Values)>();
        foreach ((string key, FileNode value) in ReadTable(table))
        {
            double row = value.KeyNumber(key, "a row", -Far, Far);
            FileNode[] numbers = value.Items(Measures.Length, 4);
            var values = new double?[Measures.Length];
            for (int m = 0; m < numbers.Length; m++)
                if (!numbers[m].IsNull)
                    values[m] = m < RoundFront ? numbers[m].Number(-Far, Far) : numbers[m].Number(0.5, 20);
            if (values[Right] > values[Left])
                throw value.Refuse("the right end (first) lies left of the left end (second)");
            if (values[Front] > values[Back])
                throw value.Refuse("the front (third) lies behind the back (fourth)");
            if (rows.Any(other => other.Row == row))
                throw value.Refuse("this row is given twice");
            rows.Add((row, values));
        }

        if (rows.Count < 2)
            throw table.Refuse("at least two rows are needed");
        rows.Sort((a, b) => a.Row.CompareTo(b.Row));
        for (int m = 0; m < Measures.Length; m++)
        {
            (double Row, double?[] Values)[] given = [.. rows.Where(row => row.Values[m] is not null)];
            if (given.Length > 0)
                _measures[m] = new SoftCurve([.. given.Select(row => row.Row)], [.. given.Select(row => row.Values[m]!.Value)]);
            else if (m <= Back)
                throw table.Refuse($"no row gives the {Measures[m]}");
        }

        return [.. rows.Select(row => row.Row)];
    }

    /// <summary>How far down each row of points lies, from 0 to 1.</summary>
    private double[] ReadShares(FileNode node, double[] rows)
    {
        int? steps = Steps.Read(node);
        var shares = new SortedSet<double>();
        for (int i = 0; i <= (steps ?? 0) && steps is not null; i++)
            shares.Add((double)i / steps.Value);
        if (At.Find(node) is FileNode at)
        {
            foreach (FileNode row in at.Items(MostSteps, 1))
                shares.Add((row.Number(_first, _last) - _first) / (_last - _first));
            if (shares.Count < 2)
                throw at.Refuse("at least two rows are needed");
        }
        else if (steps is null)
        {
            for (int i = 0; i < rows.Length; i++)
            {
                shares.Add((rows[i] - _first) / (_last - _first));
                if (i > 0)
                    shares.Add((((rows[i] + rows[i - 1]) / 2) - _first) / (_last - _first));
            }
        }

        return [.. shares];
    }

    /// <summary>Whether a key chooses the second of two words.</summary>
    private static bool Choice(FormatKey key, FileNode owner, string usual, string other)
    {
        if (key.Find(owner) is not FileNode node)
            return false;
        string word = node.String();
        return word == other || (word == usual ? false : throw node.Refuse($"\"{usual}\" or \"{other}\" is expected here"));
    }

    /// <summary>A row for every angle, or another number.</summary>
    internal sealed class AngleTable
    {
        private readonly SoftCurve _curve;
        private readonly bool _bothSides;

        /// <param name="node">One number, or one for each of some angles.</param>
        /// <param name="most">How far from 0 a number may be.</param>
        public AngleTable(FileNode node, double most = Far)
        {
            if (!node.IsObject)
            {
                _curve = new SoftCurve([0], [node.Number(-most, most)]);
                return;
            }

            var given = new SortedList<double, double>();
            foreach ((string key, FileNode value) in ReadTable(node))
                if (!given.TryAdd(value.KeyNumber(key, "an angle", 0, 360) % 360, value.Number(-most, most)))
                    throw value.Refuse("this angle is given twice");
            if (given.Count == 0)
                throw node.Refuse("at least one angle is needed");
            _bothSides = given.Keys[^1] <= 180;
            _curve = new SoftCurve([.. given.Keys], [.. given.Values], _bothSides ? 0 : 360);
        }

        public double At(double degrees)
        {
            degrees = ((degrees % 360) + 360) % 360;
            return _curve.At(_bothSides && degrees > 180 ? 360 - degrees : degrees);
        }

        /// <summary>The number as a turn towards greater angles, which a table for both sides makes the other way on the right.</summary>
        public double TurnAt(double degrees) => _bothSides && ((degrees % 360) + 360) % 360 > 180 ? -At(degrees) : At(degrees);
    }
}
