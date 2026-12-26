using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>An oval drawn along a path.</summary>
[Experimental("DRMODEL001")]
internal sealed class TubeShape : Shape
{
    private static readonly FormatKey Path = new(
        "path",
        "[[x, y, r, half width, half thickness], …]",
        "Two points or more, with the size there. Without a half thickness it is round. A last point of size 0 ends it in a tip."
    );
    private static readonly FormatKey Up = new(
        "up",
        "[x, y, r], or one for each point of path",
        "The direction of the thickness; the width lies across it and across the path. When missing: [0, 1, 0], front to back; on another part, away from its skin."
    );
    private static readonly FormatKey Above = new(
        "above",
        "a number from -1000 to 1000, or one for each point of path; 0 when missing",
        "With on: how far its middle lies above the skin, in dots. Below 0 it goes in, as the root of a lock should."
    );
    private static readonly CountKey Columns = new("columns", 3, MostSteps, "8", "The points round it.");
    private static readonly CountKey Steps = new(
        "steps",
        1,
        MostSteps,
        "3",
        "The rows of faces from one point of path to the next."
    );
    private static readonly NumberKey Ridge = new(
        "ridge",
        0,
        5,
        0,
        "Above 0 its thickness runs up to an edge like a roof, for a lock of hair."
    );
    private static readonly FlagKey Lids = new("lids", true, "Whether the two ends are closed.");

    public static readonly ShapeKind Kind = new(
        new FormatPage(
            "tube",
            "An oval drawn along a path, softly through all its points. For an arm, a finger, a lock of hair, a strap, an ear. With on it lies on other parts, as a lock on the head.",
            [Path, Up, LyingKeys.On, LyingKeys.From, Above, Columns, Steps, Ridge, Lids],
            """
            { "name": "arm.L", "shape": "tube", "colour": "#E8C09A", "columns": 12, "up": [0, 1, 0],
              "path": [[20, 0, 75, 7, 6], [34, 2, 95, 6, 6], [42, 0, 120, 5, 4], [44, -4, 140, 3]],
              "modifiers": [{ "kind": "mirror" }] }
            """
        ),
        node => new TubeShape(node)
    );

    private readonly double[][] _path;
    private readonly Spot[]? _up;
    private readonly FileNode[] _points;
    private readonly List<PartRef> _on = [];
    private readonly (string Word, Spot Direction)? _from;
    private readonly double[] _above = [];
    private readonly int _columns;
    private readonly int _steps;
    private readonly double _ridge;
    private readonly bool _lids;

    private TubeShape(FileNode node)
    {
        _points = Path.Need(node).Items(MostSteps, 2);
        _path = [.. _points.Select(ReadPoint)];
        _columns = Columns.Read(node) ?? 8;
        _steps = Steps.Read(node) ?? 3;
        _ridge = Ridge.Read(node);
        _lids = Lids.Read(node);
        if (LyingKeys.On.Find(node) is FileNode on)
        {
            _on = LyingKeys.ReadOn(on);
            _from = LyingKeys.ReadFrom(node);
            _above = ReadAbove(node);
        }
        else if ((LyingKeys.From.Find(node) ?? Above.Find(node)) is FileNode alone)
        {
            throw alone.Refuse("this needs 'on', the parts it lies on");
        }

        _up = _on.Count == 0 ? [new Spot(0, 1, 0)] : null;
        if (Up.Find(node) is not FileNode up)
            return;
        FileNode[] items = up.Items(MostSteps, 1);
        _up = items[0].IsArray ? [.. items.Select(ReadDirection)] : [ReadDirection(up)];
        if (_up.Length != 1 && _up.Length != _path.Length)
            throw up.Refuse($"one direction is expected, or as many as path has points ({_path.Length})");
    }

    private int RowCount => ((_path.Length - 1) * _steps) + 1;

    public override long Points => Surface.CountOf(((_path.Length - 1L) * _steps) + 1, _columns, _lids);

    public override bool IsClosed => _lids;

    public override int RowPoints => _columns;

    public override IReadOnlyList<PartRef> Needs => _on;

    public override Surface Make(Others others, CancellationToken cancellationToken)
    {
        (double[][] path, Spot[] ups) = Lie(others, cancellationToken);
        double[] at = [.. Enumerable.Range(0, path.Length).Select(i => (double)i)];
        SoftCurve[] curves = [.. Enumerable.Range(0, 5).Select(m => new SoftCurve(at, [.. path.Select(point => point[m])]))];
        var middles = new Spot[RowCount];
        for (int i = 0; i < middles.Length; i++)
            middles[i] = new Spot(curves[0].At(PlaceOf(i)), curves[1].At(PlaceOf(i)), curves[2].At(PlaceOf(i)));

        var places = new Spot[middles.Length * _columns];
        Spot across = default;
        for (int i = 0; i < middles.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Spot on = (middles[Math.Min(i + 1, middles.Length - 1)] - middles[Math.Max(i - 1, 0)]).Unit();
            Spot up = UpAt(ups, PlaceOf(i));
            Spot side = Spot.Cross(on, up);
            if (side.Length < 1e-3)
                side = across != default ? across - (on * Spot.Dot(across, on)) : Spot.Cross(on, LeastAlong(on));
            else if (ups.Length == 1 && Spot.Dot(side, across) < 0)
                side *= -1; // The path ran through its own up: the side would jump over, and the tube turn inside out.
            across = side.Unit();
            Spot thick = Spot.Cross(across, on);
            double width = curves[3].At(PlaceOf(i));
            double thickness = curves[4].At(PlaceOf(i));
            for (int j = 0; j < _columns; j++)
            {
                (double sin, double cos) = Math.SinCos(Math.Tau * j / _columns);
                double high = _ridge == 0 ? sin : Math.Sign(sin) * Math.Pow(Math.Abs(sin), 1 + _ridge);
                places[(i * _columns) + j] = middles[i] + (across * (cos * width)) + (thick * (high * thickness));
            }
        }

        return Surface.OfGrid(places, _columns, isRing: true, _lids, null, null, cancellationToken);
    }

    /// <summary>The path as it lies on the other parts, if there are any, and the directions of its thickness.</summary>
    private (double[][] Path, Spot[] Ups) Lie(Others others, CancellationToken cancellationToken)
    {
        if (_on.Count == 0)
            return (_path, _up!);
        Ground ground = others.On(_on, cancellationToken);
        var path = new double[_path.Length][];
        var ups = new Spot[_path.Length];
        for (int i = 0; i < path.Length; i++)
        {
            var typed = new Spot(_path[i][0], _path[i][1], _path[i][2]);
            (Spot place, ups[i]) =
                (_from is (_, Spot direction) ? ground.First(typed, direction) : ground.Nearest(typed))
                ?? throw _points[i]
                    .Refuse(
                        _from is (string word, _)
                            ? $"looked at from {LayModifier.Side(word)}, this point does not lie over {ground.Names}"
                            : $"{ground.Names} has no skin to lie on"
                    );
            place += ups[i] * _above[i];
            path[i] = [place.X, place.Y, place.R, _path[i][3], _path[i][4]];
        }

        return (path, _up ?? ups);
    }

    /// <summary>The place on the path of a row of points, counted in given points.</summary>
    private double PlaceOf(int row) => (double)row / _steps;

    private static Spot UpAt(Spot[] ups, double place)
    {
        if (ups.Length == 1)
            return ups[0];
        int from = Math.Min((int)place, ups.Length - 2);
        double share = place - from;
        return ((ups[from] * (1 - share)) + (ups[from + 1] * share)).Unit();
    }

    /// <summary>The axis that lies farthest from a direction.</summary>
    private static Spot LeastAlong(Spot on)
    {
        (double x, double y, double r) = (Math.Abs(on.X), Math.Abs(on.Y), Math.Abs(on.R));
        return x <= y && x <= r ? new Spot(1, 0, 0) : (y <= r ? new Spot(0, 1, 0) : new Spot(0, 0, 1));
    }

    private double[] ReadAbove(FileNode node)
    {
        double[] above = new double[_path.Length];
        if (Above.Find(node) is not FileNode given)
            return above;
        if (!given.IsArray)
        {
            Array.Fill(above, given.Number(-1000, 1000));
            return above;
        }

        FileNode[] numbers = given.Items(MostSteps, 1);
        return numbers.Length == _path.Length
            ? [.. numbers.Select(number => number.Number(-1000, 1000))]
            : throw given.Refuse($"one number is expected, or as many as path has points ({_path.Length})");
    }

    private static double[] ReadPoint(FileNode node)
    {
        FileNode[] numbers = node.Items(5, 4);
        double width = numbers[3].Number(0, Far);
        return
        [
            numbers[0].Number(-Far, Far),
            numbers[1].Number(-Far, Far),
            numbers[2].Number(-Far, Far),
            width,
            numbers.Length == 5 ? numbers[4].Number(0, Far) : width,
        ];
    }
}
