using Darkraise.Models.Comparing;

namespace Darkraise.Dlender;

/// <summary>What a figure has to hold, each with its number; <c>ok</c> of an answer is true when all of them are.</summary>
internal sealed class Gates
{
    public const int MostTriangles = 40_000;

    /// <summary>The outline mean above which a figure looks the same as its pictures.</summary>
    public const double UsualBar = 95;

    public required Gate BadEdges { get; init; }

    public required Gate Triangles { get; init; }

    /// <summary>Null when only a piece of the figure is measured, which no picture shows alone.</summary>
    public Gate? OutlineMean { get; init; }

    public bool Hold() => BadEdges.Ok && Triangles.Ok && OutlineMean?.Ok != false;

    /// <summary>Judges a figure; <paramref name="over"/> is the bar of the outline mean, null for none.</summary>
    public static Gates Of(IReadOnlyList<ModelPart> parts, MeshFaults faults, OutlineComparison comparison, double? over)
    {
        int triangles = parts.Sum(part => part.Triangles);
        return new Gates
        {
            BadEdges = new Gate(faults.BadEdges == 0, faults.BadEdges) { Most = 0 },
            Triangles = new Gate(triangles <= MostTriangles, triangles) { Most = MostTriangles },
            OutlineMean = over is double bar
                ? new Gate(comparison.Mean > bar, Math.Round(comparison.Mean, 2)) { Over = bar }
                : null,
        };
    }
}

/// <summary>One condition: whether it holds, the number, and what is allowed.</summary>
internal sealed record Gate(bool Ok, double Is)
{
    public double? Most { get; init; }

    public double? Over { get; init; }
}
