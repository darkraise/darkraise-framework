using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>How strongly a modifier works at each point: up to three tables whose numbers are multiplied.</summary>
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
        "The same by the place along the shape: 0 at its first row or the path's beginning, 1 at its last."
    );
    private static readonly FormatKey Across = new(
        "across",
        "{ \"<share>\": strength, … }",
        "The same by the place in a row, from 0 to 1. In a loft 0 and 1 are the front, 0.25 the own left side, 0.5 the back."
    );

    public static readonly FormatKey[] Keys = [Rows, Along, Across];

    private readonly SoftCurve? _rows;
    private readonly SoftCurve? _along;
    private readonly SoftCurve? _across;

    /// <param name="node">The modifier.</param>
    /// <param name="grows">Whether it grows from nothing at the beginning to full at the end when no table says otherwise.</param>
    public Strength(FileNode node, bool grows = false)
    {
        _rows = Read(Rows, node, "a row", -ReferenceSet.FarthestDot, ReferenceSet.FarthestDot);
        _along = Read(Along, node, "a share of the length", 0, 1);
        _across = Read(Across, node, "a share of the row", 0, 1);
        if (grows && _rows is null && _along is null)
            _along = new SoftCurve([0, 1], [0, 1]);
    }

    /// <summary>The strength at a point of a surface, from 0 to 1.</summary>
    public double At(Surface surface, int point) =>
        (_rows?.At(surface.Places[point].R) ?? 1)
        * (_along?.At(surface.Along[point]) ?? 1)
        * (_across?.At(surface.Across[point]) ?? 1);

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
