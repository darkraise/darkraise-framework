using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>How strongly something works at each point: up to three tables and a way between two points, whose numbers are multiplied.</summary>
[Experimental("DRMODEL001")]
internal sealed class Strength
{
    private static readonly FormatKey Rows = new(
        "rows",
        "{ \"<row>\": strength, … }",
        "How strongly it works at each row of the picture, from 0, not at all, to 1; softly in between, and the first and last strength hold beyond them. { \"120\": 0, \"150\": 1 } begins at row 120 and is full from 150 on."
    );
    private static readonly FormatKey Along = new(
        "along",
        "{ \"<share>\": strength, … }",
        "The same by the place along the shape: 0 at its first row or the path's beginning, 1 at its last. A loft counts it by its rows' height, a tube by the points of its path and outlines by their lines: each stretch between two of them alike, however long it is."
    );
    private static readonly FormatKey Across = new(
        "across",
        "{ \"<share>\": strength, … }",
        "The same by the place in a row, from 0 to 1. In a loft that goes all round it is the angle: 0 and 1 are the front, 0.25 the own left side, 0.5 the back; with an arc 0 is its first angle and 1 its last. In a tube 0 and 0.5 are the two edges of its width and 0.25 is the middle of the side up points to, which on another part is the outer one."
    );
    private static readonly FormatKey Between = new(
        "between",
        "[[x, y, r], [x, y, r]]",
        "The same by the way from one point to another: nothing at the first and before it, full at the second and beyond, evenly in between."
    );

    /// <summary>The keys of a modifier.</summary>
    public static readonly FormatKey[] Keys = [Rows, Along, Across];

    /// <summary>The keys of a layer of paint.</summary>
    public static readonly FormatKey[] PlaceKeys = [.. Keys, Between];

    /// <summary>Why along and across cannot be used on a melt.</summary>
    public const string NoPlaces = "along and across begin anew at each of its pieces";

    private readonly SoftCurve? _rows;
    private readonly SoftCurve? _along;
    private readonly SoftCurve? _across;
    private readonly (Spot From, Spot Way)? _between;

    /// <param name="node">What works so strongly.</param>
    /// <param name="grows">Whether it grows from nothing at the beginning to full at the end when no table says otherwise.</param>
    public Strength(FileNode node, bool grows = false)
    {
        _rows = Read(Rows, node, "a row", -ReferenceSet.FarthestDot, ReferenceSet.FarthestDot);
        _along = Read(Along, node, "a share of the length", 0, 1);
        _across = Read(Across, node, "a share of the row", 0, 1);
        if (grows && _rows is null && _along is null)
            _along = new SoftCurve([0, 1], [0, 1]);
        if (Between.Find(node) is not FileNode between)
            return;
        FileNode[] ends = between.Items(2, 2);
        Spot from = Shape.ReadSpot(ends[0]);
        Spot way = Shape.ReadSpot(ends[1]) - from;
        double length = way.Length;
        _between =
            length > 1e-6 ? (from, way * (1 / (length * length))) : throw ends[1].Refuse("this is the same point as the first");
    }

    /// <summary>Whether nothing says where, so that it works everywhere alike.</summary>
    public bool IsEverywhere => _rows is null && _along is null && _across is null && _between is null;

    /// <summary>Whether a table by rows or along the shape gives it a beginning and an end.</summary>
    public bool HasEnds => _rows is not null || _along is not null;

    /// <summary>Refuses along and across, on a melt.</summary>
    public static void RefusePlaces(FileNode node)
    {
        foreach (FormatKey key in (FormatKey[])[Along, Across])
            if (key.Find(node) is FileNode table)
                throw table.Refuse($"this is not for a melt: {NoPlaces}; say where with 'rows' or 'between' instead");
    }

    /// <summary>The strength at a point of a surface, from 0 to 1.</summary>
    public double At(Surface surface, int point) => At(surface.Places[point], surface.Along[point], surface.Across[point]);

    /// <summary>The strength at a place, from 0 to 1.</summary>
    /// <param name="place">Where it lies on the figure.</param>
    /// <param name="along">How far down its shape it lies.</param>
    /// <param name="across">How far through its row it lies.</param>
    /// <param name="ends">
    /// How far up the shape the first and the last strength of rows and along are moved there, as shares of the way from
    /// the one to the other: at most half of it.
    /// </param>
    public double At(Spot place, double along, double across, (double First, double Last) ends = default)
    {
        double strength = At(_rows, place.R, ends) * At(_along, along, ends) * (_across?.At(across) ?? 1);
        return _between is (Spot from, Spot way) ? strength * Math.Clamp(Spot.Dot(place - from, way), 0, 1) : strength;
    }

    private static double At(SoftCurve? table, double at, (double First, double Last) ends)
    {
        if (table is null)
            return 1;
        (double from, double length) = table.Span;
        double share = length > 0 ? Math.Clamp((at - from) / length, 0, 1) : 0;
        return table.At(at + (length * double.Lerp(ends.First, ends.Last, share)));
    }

    private static SoftCurve? Read(FormatKey key, FileNode owner, string what, double least, double most)
    {
        if (key.Find(owner) is not FileNode table)
            return null;
        var given = new SortedList<double, double>();
        foreach ((string place, FileNode value) in Shape.ReadTable(table))
            if (!given.TryAdd(value.KeyNumber(place, what, least, most), value.Number(0, 1)))
                throw value.Refuse("this place is given twice");
        return given.Count == 0
            ? throw table.Refuse("at least one strength is needed")
            : new SoftCurve([.. given.Keys], [.. given.Values]);
    }
}
