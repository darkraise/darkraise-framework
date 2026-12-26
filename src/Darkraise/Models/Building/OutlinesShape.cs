using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>A skin through lines given by points.</summary>
[Experimental("DRMODEL001")]
internal sealed class OutlinesShape : Shape
{
    private static readonly FormatKey Lines = new(
        "lines",
        "[[[x, y, r], …], …]",
        "Two lines or more, each with as many points as the others. The skin runs softly through every point, along the lines and from line to line."
    );
    private static readonly FlagKey Ring = new(
        "ring",
        false,
        "Whether each line closes to a ring, as the cuts through a sleeve; its first point is not repeated."
    );
    private static readonly CountKey Columns = new(
        "columns",
        2,
        MostSteps,
        "4 for each piece between two points",
        "The points along each line."
    );
    private static readonly CountKey Steps = new("steps", 1, MostSteps, "3", "The rows of faces from one line to the next.");
    private static readonly FlagKey Lids = new(
        "lids",
        true,
        "For rings: whether the two ends are closed. Give false for cloth that gets a thickness."
    );

    public static readonly ShapeKind Kind = new(
        new FormatPage(
            "outlines",
            "A skin through lines you give by their points: rings for a sleeve or a bag, open lines for a collar, a ribbon, a flap. Open lines have open edges until thickness closes them; the thickness goes away from the one who sees the lines from above to below and their points from left to right. A few points a line are enough: a part that has hardly more points than were typed counts as raw.",
            [Lines, Ring, Columns, Steps, Lids],
            """
            { "name": "sleeve.L", "shape": "outlines", "colour": "#D8E0E8", "ring": true, "columns": 20, "lids": false,
              "lines": [ [[30, -12, 80], [40, 0, 84], [30, 12, 88], [24, 0, 84]],
                         [[52, -14, 110], [62, 0, 112], [52, 16, 118], [40, 0, 116]],
                         [[58, -16, 140], [72, 0, 140], [58, 18, 160], [44, 0, 160]] ],
              "modifiers": [{ "kind": "thickness", "by": 1.5 }, { "kind": "mirror" }] }
            """
        ),
        node => new OutlinesShape(node)
    );

    private readonly Spot[][] _lines;
    private readonly bool _ring;
    private readonly int _columns;
    private readonly int _steps;
    private readonly bool _lids;

    private OutlinesShape(FileNode node)
    {
        _ring = Ring.Read(node);
        int least = _ring ? 3 : 2;
        FileNode[] lines = Lines.Need(node).Items(MostSteps, 2);
        _lines = new Spot[lines.Length][];
        for (int i = 0; i < lines.Length; i++)
        {
            _lines[i] = [.. lines[i].Items(MostSteps, least).Select(ReadSpot)];
            if (_lines[i].Length != _lines[0].Length)
                throw lines[i]
                    .Refuse(
                        $"every line needs as many points as the first, which has {_lines[0].Length}; this one has {_lines[i].Length}"
                    );
        }

        int typed = _lines[0].Length;
        _columns = Columns.Read(node) ?? Math.Min(MostSteps, _ring ? 4 * typed : (4 * (typed - 1)) + 1);
        if (_columns < least)
            throw node.Refuse("a ring needs at least 3 columns");
        _steps = Steps.Read(node) ?? 3;
        _lids = _ring && Lids.Read(node);
    }

    public override long Points => Surface.CountOf(((_lines.Length - 1L) * _steps) + 1, _columns, _lids);

    public override bool IsClosed => _lids;

    public override int RowPoints => _columns;

    public override bool IsRaw => 4L * _lines.Length * _lines[0].Length > Points;

    public override Surface Make(Others others, CancellationToken cancellationToken)
    {
        Spot[][] lines = [.. _lines.Select(line => Through(line, _columns, _ring))];
        int rows = ((lines.Length - 1) * _steps) + 1;
        var places = new Spot[rows * _columns];
        for (int column = 0; column < _columns; column++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Spot[] down = Through([.. lines.Select(line => line[column])], rows, isRing: false);
            for (int row = 0; row < rows; row++)
                places[(row * _columns) + column] = down[row];
        }

        return Surface.OfGrid(places, _columns, _ring, _lids, null, null, cancellationToken);
    }
}
