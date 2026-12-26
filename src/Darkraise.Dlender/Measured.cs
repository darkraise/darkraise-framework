using System.Globalization;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Comparing;

namespace Darkraise.Dlender;

/// <summary>A model held against its pictures, or against none, with its pictures written: what compare and build have in common.</summary>
internal sealed class Measured
{
    public required IReadOnlyList<ModelPart> Parts { get; init; }

    public required MeshFaults Faults { get; init; }

    /// <summary>Null without pictures.</summary>
    public required OutlineComparison? Comparison { get; init; }

    public IReadOnlyList<ViewAnswer>? Views =>
        Comparison is null
            ? null
            :
            [
                .. Comparison.Views.Select(view => new ViewAnswer(
                    view.Name,
                    Math.Round(view.Agreement, 2),
                    view.Extra,
                    view.Missing,
                    [.. view.Faults.Select(fault => fault.ToString())]
                )),
            ];

    public double? Mean => Comparison is null ? null : Math.Round(Comparison.Mean, 2);

    public double? Ceiling => Comparison is null ? null : Math.Round(Comparison.Ceiling, 2);

    /// <summary>Measures a model and writes its pictures.</summary>
    /// <param name="model">The model.</param>
    /// <param name="references">The pictures, or null.</param>
    /// <param name="files">Where the pictures go.</param>
    /// <param name="suffix">What the files' names get before their ending, for a part alone.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public static Measured Of(
        Model model,
        ReferenceSet? references,
        OutputFiles files,
        string suffix,
        CancellationToken cancellationToken
    )
    {
        OutlineComparison? comparison = null;
        if (references is not null)
        {
            comparison = OutlineComparison.Compare(model, references, cancellationToken);
            using PixelBuffer sheet = ComparisonSheet.Draw(model, references, comparison, cancellationToken: cancellationToken);
            files.WritePicture("sheet", $"compare{suffix}.png", sheet, cancellationToken);
        }

        using (PixelBuffer figure = ModelSheet.Draw(model, cancellationToken: cancellationToken))
            files.WritePicture("figure", $"figure{suffix}.png", figure, cancellationToken);
        return new Measured
        {
            Parts = ModelParts.Of(model, cancellationToken),
            Faults = MeshFaults.Find(model, cancellationToken),
            Comparison = comparison,
        };
    }

    /// <summary>One line for each part and kind of fault, with the place of the first.</summary>
    public IReadOnlyList<string> DescribeFaults(double metresPerDot, double groundRow)
    {
        var lines = new List<string>();
        foreach (IGrouping<(string, MeshFaultKind), MeshFault> same in Faults.All.GroupBy(fault => (fault.Part, fault.Kind)))
        {
            (string part, MeshFaultKind kind) = same.Key;
            string what = kind switch
            {
                MeshFaultKind.OpenEdge => "open edges",
                MeshFaultKind.CrowdedEdge => "edges of more than two triangles",
                MeshFaultKind.TurnedNeighbours => "edges between triangles turned against each other",
                _ => "triangles without area",
            };
            FigurePlace place = FigurePlace.Of(same.First().Place, metresPerDot, groundRow);
            lines.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{part}: {same.Count()} {what}, the first at x {place.X:0.#}, y {place.Y:0.#}, row {place.Row:0.#}"
                )
            );
        }

        return lines;
    }
}
