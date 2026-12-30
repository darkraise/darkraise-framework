using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>Points as they were typed.</summary>
[Experimental("DRMODEL001")]
internal sealed class GridShape : Shape
{
    private static readonly FormatKey PointRows = new(
        "points",
        "[[[x, y, r], …], …]",
        "Two rows or more of points, each with as many as the others; nothing is put between them."
    );
    private static readonly FlagKey Ring = new("ring", false, "Whether the last point of each row meets the first.");
    private static readonly FlagKey Lids = new("lids", true, "For rings: whether the two ends are closed.");

    public static readonly ShapeKind Kind = new(
        new FormatPage(
            "grid",
            "Raw points, for the rare piece no other shape can say. It counts as raw input, of which a figure may have little: use outlines first.",
            [PointRows, Ring, Lids],
            """
            { "name": "roof", "shape": "grid", "ring": true,
              "points": [ [[-10, -10, 60], [10, -10, 60], [10, 10, 60], [-10, 10, 60]],
                          [[-20, -20, 80], [20, -20, 80], [20, 20, 80], [-20, 20, 80]] ] }
            """
        ),
        node => new GridShape(node)
    );

    private readonly Spot[] _places;
    private readonly int _columns;
    private readonly bool _ring;
    private readonly bool _lids;

    private GridShape(FileNode node)
    {
        _ring = Ring.Read(node);
        _lids = _ring && Lids.Read(node);
        var places = new List<Spot>();
        foreach (FileNode row in PointRows.Need(node).Items(1_000_000, 2))
        {
            FileNode[] points = row.Items(1_000_000, _ring ? 3 : 2);
            if (_columns == 0)
                _columns = points.Length;
            else if (_columns != points.Length)
                throw row.Refuse(
                    $"every row needs as many points as the first, which has {_columns}; this one has {points.Length}"
                );
            places.AddRange(points.Select(ReadSpot));
        }

        _places = [.. places];
    }

    public override long Points => Surface.CountOf(_places.Length / _columns, _columns, _lids);

    public override bool IsClosed => _lids;

    public override int RowPoints => _columns;

    public override bool IsRaw => true;

    public override Surface Make(Others others, CancellationToken cancellationToken) =>
        Surface.OfGrid(_places, _columns, _ring, _lids, null, null, cancellationToken);
}
