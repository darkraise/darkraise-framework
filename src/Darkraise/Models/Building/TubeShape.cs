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
        "The direction of the thickness; the width lies across it and across the path. [0, 1, 0], front to back, when missing."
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
            "An oval drawn along a path, softly through all its points. For an arm, a finger, a lock of hair, a strap, an ear.",
            [Path, Up, Columns, Steps, Ridge, Lids],
            """
            { "name": "arm.L", "shape": "tube", "colour": "#E8C09A", "columns": 12, "up": [0, 1, 0],
              "path": [[20, 0, 75, 7, 6], [34, 2, 95, 6, 6], [42, 0, 120, 5, 4], [44, -4, 140, 3]],
              "modifiers": [{ "kind": "mirror" }] }
            """
        ),
        node => new TubeShape(node)
    );

    private readonly double[][] _path;
    private readonly Spot[] _up;
    private readonly int _columns;
    private readonly int _steps;
    private readonly double _ridge;
    private readonly bool _lids;

    private TubeShape(FileNode node)
    {
        _path = [.. Path.Need(node).Items(MostSteps, 2).Select(ReadPoint)];
        _columns = Columns.Read(node) ?? 8;
        _steps = Steps.Read(node) ?? 3;
        _ridge = Ridge.Read(node);
        _lids = Lids.Read(node);
        _up = [new Spot(0, 1, 0)];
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

    public override Surface Make(CancellationToken cancellationToken)
    {
        double[] at = [.. Enumerable.Range(0, _path.Length).Select(i => (double)i)];
        SoftCurve[] curves = [.. Enumerable.Range(0, 5).Select(m => new SoftCurve(at, [.. _path.Select(point => point[m])]))];
        var middles = new Spot[RowCount];
        for (int i = 0; i < middles.Length; i++)
            middles[i] = new Spot(curves[0].At(PlaceOf(i)), curves[1].At(PlaceOf(i)), curves[2].At(PlaceOf(i)));

        var places = new Spot[middles.Length * _columns];
        Spot across = default;
        for (int i = 0; i < middles.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Spot on = (middles[Math.Min(i + 1, middles.Length - 1)] - middles[Math.Max(i - 1, 0)]).Unit();
            Spot up = UpAt(PlaceOf(i));
            Spot side = Spot.Cross(on, up);
            if (side.Length < 1e-3)
                side = across != default ? across - (on * Spot.Dot(across, on)) : Spot.Cross(on, LeastAlong(on));
            else if (_up.Length == 1 && Spot.Dot(side, across) < 0)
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

        return Surface.OfGrid(places, _columns, isRing: true, _lids, null, cancellationToken);
    }

    /// <summary>The place on the path of a row of points, counted in given points.</summary>
    private double PlaceOf(int row) => (double)row / _steps;

    private Spot UpAt(double place)
    {
        if (_up.Length == 1)
            return _up[0];
        int from = Math.Min((int)place, _up.Length - 2);
        double share = place - from;
        return ((_up[from] * (1 - share)) + (_up[from + 1] * share)).Unit();
    }

    /// <summary>The axis that lies farthest from a direction.</summary>
    private static Spot LeastAlong(Spot on)
    {
        (double x, double y, double r) = (Math.Abs(on.X), Math.Abs(on.Y), Math.Abs(on.R));
        return x <= y && x <= r ? new Spot(1, 0, 0) : (y <= r ? new Spot(0, 1, 0) : new Spot(0, 0, 1));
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

    private static Spot ReadDirection(FileNode node)
    {
        Spot direction = ReadSpot(node).Unit();
        return direction == default ? throw node.Refuse("a direction needs a length") : direction;
    }
}
