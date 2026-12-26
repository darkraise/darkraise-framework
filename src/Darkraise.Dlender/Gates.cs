using Darkraise.Models.Comparing;

namespace Darkraise.Dlender;

/// <summary>What a figure has to hold, each with its number; <c>ok</c> of an answer is true when all of them are.</summary>
internal sealed record Gates
{
    public const int MostTriangles = 40_000;

    /// <summary>The outline mean above which a figure looks the same as its pictures.</summary>
    public const double UsualBar = 95;

    /// <summary>With <c>--strict</c>: the most triangles from raw points, in percent.</summary>
    public const double MostRawPercent = 5;

    /// <summary>With <c>--strict</c>: the most numbers typed for one part.</summary>
    public const int MostPartNumbers = 300;

    /// <summary>With <c>--strict</c>: the most numbers of a whole parts file.</summary>
    public const int MostFileNumbers = 4_000;

    public required Gate BadEdges { get; init; }

    public required Gate Triangles { get; init; }

    /// <summary>Null when only a piece of the figure is measured, which no picture shows alone, or when there are no pictures.</summary>
    public Gate? OutlineMean { get; init; }

    public Gate? RawPercent { get; init; }

    public Gate? PartNumbers { get; init; }

    public Gate? FileNumbers { get; init; }

    public bool Hold() => Missed().Count == 0;

    /// <summary>The names of the gates that do not hold, as the answer has them.</summary>
    public IReadOnlyList<string> Missed()
    {
        (string Name, Gate? Gate)[] all =
        [
            ("badEdges", BadEdges),
            ("triangles", Triangles),
            ("outlineMean", OutlineMean),
            ("rawPercent", RawPercent),
            ("partNumbers", PartNumbers),
            ("fileNumbers", FileNumbers),
        ];
        return [.. all.Where(gate => gate.Gate?.Ok == false).Select(gate => gate.Name)];
    }

    /// <summary>Judges a figure; <paramref name="over"/> is the bar of the outline mean, null for none.</summary>
    public static Gates Of(Measured measured, double? over) =>
        new()
        {
            BadEdges = Gate.AtMost(0, measured.Faults.BadEdges),
            Triangles = Gate.AtMost(MostTriangles, measured.Parts.Sum(part => part.Triangles)),
            OutlineMean =
                over is double bar && measured.Comparison is OutlineComparison comparison
                    ? new Gate(comparison.Mean > bar, Math.Round(comparison.Mean, 2)) { Over = bar }
                    : null,
        };
}

/// <summary>One condition: whether it holds, the number, and what is allowed.</summary>
internal sealed record Gate(bool Ok, double Is)
{
    public double? Most { get; init; }

    public double? Over { get; init; }

    public static Gate AtMost(double most, double number) => new(number <= most, number) { Most = most };
}
