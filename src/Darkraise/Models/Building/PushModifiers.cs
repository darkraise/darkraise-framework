using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>A change that moves each point by a depth, out of the skin or all of them one way.</summary>
[Experimental("DRMODEL001")]
internal abstract class PushModifier : Modifier
{
    private static readonly FormatKey Towards = new(
        "towards",
        "[x, y, r]",
        "Moves everything in this direction instead of out of the skin, so that both walls of a flat sleeve go the same way."
    );

    /// <summary>The keys all of them have.</summary>
    protected static readonly FormatKey[] Shared = [Towards, .. Strength.Keys];

    private readonly Spot? _towards;
    private readonly Strength _strength;

    protected PushModifier(FileNode node)
    {
        _towards = Towards.Find(node) is FileNode towards ? Shape.ReadDirection(towards) : null;
        _strength = new Strength(node);
    }

    /// <summary>How far a point moves at full strength, in dots.</summary>
    protected abstract double DepthAt(Spot place);

    public override Surface Change(Surface surface, Others others, CancellationToken cancellationToken)
    {
        Spot[]? outward = _towards is null ? surface.Normals(cancellationToken) : null;
        var places = new Spot[surface.Places.Length];
        for (int i = 0; i < places.Length; i++)
        {
            if (i % 1024 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            Spot place = surface.Places[i];
            places[i] = place + ((outward?[i] ?? _towards!.Value) * (DepthAt(place) * _strength.At(surface, i)));
        }

        return surface.With(places);
    }

    /// <summary>A soft hill: 1 in its middle, 0.37 at a distance of 1, nothing beyond 2.5.</summary>
    protected static double Hill(double squaredDistance) => Math.Exp(-squaredDistance);
}

/// <summary>A soft bump or hollow at one place.</summary>
[Experimental("DRMODEL001")]
internal sealed class BumpModifier : PushModifier
{
    private static readonly FormatKey At = new("at", "[x, y, r]", "Its middle.");
    private static readonly FormatKey Size = new(
        "size",
        "[x, y, r]",
        "How far it reaches from its middle each way, in dots; there it still has a third of its height. A great number takes in all of that way."
    );
    private static readonly NumberKey By = new("by", -1000, 1000, null, "Its height, in dots; below 0 it is a hollow.");
    private static readonly FlagKey Both = new(
        "both",
        false,
        "Whether there is one at the same place on the figure's other side too."
    );

    public static readonly ModifierKind Kind = new(
        new FormatPage(
            "bump",
            "Pushes the skin out, or in, softly round one place: a nose, cheeks, an eye socket, a chest.",
            [At, Size, By, Both, .. Shared],
            """
            { "name": "head", "shape": "loft", "columns": 40, "steps": 24, "crowd": 1.4,
              "rows": { "20": [-3, 3, -3, 3], "28": [-15, 15, -15, 15], "44": [-20, 20, -19, 20], "60": [-13, 13, -15, 13], "70": [-6, 6, -6, 7] },
              "modifiers": [{ "kind": "bump", "at": [0, -19, 48], "size": [2.5, 9, 4], "by": 4 },
                            { "kind": "bump", "at": [9, -16, 52], "size": [5, 9, 4], "by": 1, "both": true }] }
            """
        ),
        node => new BumpModifier(node)
    );

    private readonly Spot _at;
    private readonly Spot _size;
    private readonly double _by;
    private readonly bool _both;

    private BumpModifier(FileNode node)
        : base(node)
    {
        _at = Shape.ReadSpot(At.Need(node));
        FileNode[] size = Size.Need(node).Items(3, 3);
        _size = new Spot(Reach(size[0]), Reach(size[1]), Reach(size[2]));
        _by = By.Read(node);
        _both = Both.Read(node);

        static double Reach(FileNode number) => number.Number(0.1, ReferenceSet.FarthestDot);
    }

    protected override double DepthAt(Spot place)
    {
        double hill = HillAt(place, _at);
        if (_both)
            hill = Math.Max(hill, HillAt(place, _at with { X = -_at.X }));
        return _by * hill;
    }

    private double HillAt(Spot place, Spot middle)
    {
        Spot off = place - middle;
        (double x, double y, double r) = (off.X / _size.X, off.Y / _size.Y, off.R / _size.R);
        return Hill((x * x) + (y * y) + (r * r));
    }
}

/// <summary>A line pressed in or raised.</summary>
[Experimental("DRMODEL001")]
internal sealed class CreaseModifier : PushModifier
{
    private static readonly FormatKey Line = new(
        "line",
        "[[x, y, r], …]",
        "The points it runs softly through, two or more. null leaves a measure out, the same one in every point: [x, null, r] is a line as you see it from the front, which then shows in front and behind."
    );
    private static readonly NumberKey Width = new(
        "width",
        0.1,
        1000,
        null,
        "How far it reaches to either side, in dots; there it still has a third of its depth. The points of the shape have to lie closer than that to show it."
    );
    private static readonly NumberKey By = new("by", -1000, 1000, null, "Its height, in dots; below 0 it is pressed in.");

    public static readonly ModifierKind Kind = new(
        new FormatPage(
            "crease",
            "Raises or presses in the skin along a line: a fold at an elbow, a seam, the line between two muscles.",
            [Line, Width, By, .. Shared],
            """
            { "name": "sack", "shape": "loft", "columns": 40, "steps": 24,
              "rows": { "100": [-16, 16, -14, 14], "150": [-22, 22, -18, 18] },
              "modifiers": [{ "kind": "crease", "line": [[-20, null, 118], [0, null, 126], [20, null, 122]], "width": 3, "by": -2 }] }
            """
        ),
        node => new CreaseModifier(node)
    );

    private const int StepsBetween = 8;

    private readonly Spot[] _line;
    private readonly Spot _counts;
    private readonly double _width;
    private readonly double _by;

    private CreaseModifier(FileNode node)
        : base(node)
    {
        FileNode line = Line.Need(node);
        FileNode[] points = line.Items(1000, 2);
        bool[] isOut = [.. points[0].Items(3, 3).Select(number => number.IsNull)];
        if (isOut.Count(isNull => isNull) > 1)
            throw points[0].Refuse("at least two of the three measures are needed");
        var spots = new Spot[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            FileNode[] numbers = points[i].Items(3, 3);
            double[] at = new double[3];
            for (int m = 0; m < 3; m++)
            {
                if (numbers[m].IsNull != isOut[m])
                    throw numbers[m].Refuse("null has to leave out the same measure in every point");
                at[m] = isOut[m] ? 0 : numbers[m].Number(-ReferenceSet.FarthestDot, ReferenceSet.FarthestDot);
            }

            spots[i] = new Spot(at[0], at[1], at[2]);
        }

        _line = Shape.Through(spots, ((spots.Length - 1) * StepsBetween) + 1, isRing: false);
        _counts = new Spot(isOut[0] ? 0 : 1, isOut[1] ? 0 : 1, isOut[2] ? 0 : 1);
        _width = Width.Read(node);
        _by = By.Read(node);
    }

    protected override double DepthAt(Spot place)
    {
        place = new Spot(place.X * _counts.X, place.Y * _counts.Y, place.R * _counts.R);
        double nearest = double.PositiveInfinity;
        for (int i = 0; i + 1 < _line.Length; i++)
        {
            Spot along = _line[i + 1] - _line[i];
            double length = Spot.Dot(along, along);
            double share = length > 0 ? Math.Clamp(Spot.Dot(place - _line[i], along) / length, 0, 1) : 0;
            Spot off = place - (_line[i] + (along * share));
            nearest = Math.Min(nearest, Spot.Dot(off, off));
        }

        return _by * Hill(nearest / (_width * _width));
    }
}

/// <summary>Waves that follow each other across the figure.</summary>
[Experimental("DRMODEL001")]
internal sealed class FoldsModifier : PushModifier
{
    private const int Waves = 3;

    private static readonly NumberKey Every = new(
        "every",
        0.5,
        10_000,
        null,
        "How far it is from one fold to the next, in dots."
    );
    private static readonly FormatKey Run = new(
        "run",
        "[x, y, r]",
        "The direction in which one fold follows the other: [1, 0, 0] gives folds that hang down side by side, [0, 0, 1] folds that go round, [1, 0, 0.3] slanting ones."
    );
    private static readonly NumberKey Depth = new("depth", 0, 1000, null, "How deep they are from top to ground, in dots.");
    private static readonly NumberKey Wobble = new(
        "wobble",
        0,
        1,
        0.3,
        "How much they bend and come closer, so that they do not look like a comb; 0 leaves them straight."
    );

    public static readonly ModifierKind Kind = new(
        new FormatPage(
            "folds",
            "Soft waves in cloth, at the same distance everywhere: a hanging sleeve, a sash that creases. For a skirt take pleats or gathers.",
            [Every, Run, Depth, Wobble, Dice.Seed, .. Shared],
            """
            { "name": "sash", "shape": "loft", "columns": 48, "steps": 24, "lids": false,
              "rows": { "110": [-19, 19, -15, 15], "150": [-20, 20, -16, 16] },
              "modifiers": [{ "kind": "folds", "every": 9, "run": [0.2, 0, 1], "depth": 2, "along": { "0": 0, "0.3": 1, "0.7": 1, "1": 0 } },
                            { "kind": "thickness", "by": 1.5 }] }
            """
        ),
        node => new FoldsModifier(node)
    );

    private readonly Spot _run;
    private readonly double _every;
    private readonly double _depth;
    private readonly double _wobble;
    private readonly (Spot Along, double Begin)[] _bends;

    private FoldsModifier(FileNode node)
        : base(node)
    {
        _every = Every.Read(node);
        _run = Shape.ReadDirection(Run.Need(node));
        _depth = Depth.Read(node);
        _wobble = Wobble.Read(node);
        var dice = new Dice(Dice.Seed.Read(node) ?? 1);
        _bends = new (Spot, double)[Waves];
        for (int i = 0; i < Waves; i++)
        {
            Spot along = new Spot(dice.Next(), dice.Next(), dice.Next()).Unit();
            _bends[i] = (along * (Math.Tau / (_every * (4 + (2 * i) + dice.Next()))), Math.PI * dice.Next());
        }
    }

    protected override double DepthAt(Spot place)
    {
        double bend = 0;
        foreach ((Spot along, double begin) in _bends)
            bend += Math.Sin(Spot.Dot(place, along) + begin);
        double at = (Spot.Dot(place, _run) / _every) + (_wobble * bend / Waves);
        return _depth / 2 * Math.Sin(Math.Tau * at);
    }
}
