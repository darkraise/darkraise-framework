using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Comparing;

namespace Darkraise.Dlender;

/// <summary><c>dlender compare</c>: a model from anywhere against the reference pictures.</summary>
internal static class CompareCommand
{
    public static CompareAnswer Run(Arguments arguments, CancellationToken cancellationToken)
    {
        double over = arguments.Number("--over", 0, 100) ?? Gates.UsualBar;
        string? only = arguments.Text("--part");
        string? views = arguments.Text("--views");
        var files = new OutputFiles(arguments.Text("--out"));
        arguments.RefuseOthers();
        if (arguments.Files.Count != 1)
            throw new ArgumentsException("one model is expected: dlender compare <model> --views <file>");
        References pictures = References.Of(arguments, views);

        Model model = ModelReaderRegistry.CreateDefault().ReadFile(arguments.Files[0], null, cancellationToken);
        IReadOnlyList<ModelPart> parts = ModelParts.Of(model, cancellationToken);
        if (parts.Sum(part => (long)part.Triangles) == 0)
            throw new MalformedFileException($"{arguments.Files[0]}: the model draws nothing");
        double height = pictures.NeedHeight ? HeightOf(model, arguments.Files[0], cancellationToken) : 0;
        if (only is not null)
        {
            if (!parts.Any(part => part.Name == only))
                throw new MalformedFileException(
                    $"the model has no part '{only}'; the nearest is '{Arguments.Nearest(only, parts.Select(part => part.Name))}'"
                );
            model = ModelParts.Only(model, only);
            parts = [.. parts.Where(part => part.Name == only)];
        }

        ReferenceSet references = pictures.Read(height, cancellationToken);
        OutlineComparison comparison = OutlineComparison.Compare(model, references, cancellationToken);
        MeshFaults faults = MeshFaults.Find(model, cancellationToken);
        Gates gates = Gates.Of(parts, faults, comparison, only is null ? over : null);
        using (PixelBuffer sheet = ComparisonSheet.Draw(model, references, comparison, cancellationToken: cancellationToken))
            files.WritePicture("sheet", "compare.png", sheet);

        return new CompareAnswer
        {
            Ok = gates.Hold(),
            Gates = gates,
            Mean = Math.Round(comparison.Mean, 2),
            Ceiling = Math.Round(comparison.Ceiling, 2),
            ViewsHash = references.Hash,
            Views =
            [
                .. comparison.Views.Select(view => new ViewAnswer(
                    view.Name,
                    Math.Round(view.Agreement, 2),
                    view.Extra,
                    view.Missing,
                    [.. view.Faults.Select(fault => fault.ToString())]
                )),
            ],
            MeshFaults = [.. Describe(faults, references)],
            EmptyTriangles = faults.EmptyTriangles,
            Parts = parts.GroupBy(part => part.Name).ToDictionary(same => same.Key, same => same.Sum(part => part.Triangles)),
            Files = files.Written,
        };
    }

    /// <summary>One line for each part and kind of fault, with the place of the first.</summary>
    private static IEnumerable<string> Describe(MeshFaults faults, ReferenceSet references)
    {
        foreach (IGrouping<(string, MeshFaultKind), MeshFault> same in faults.All.GroupBy(fault => (fault.Part, fault.Kind)))
        {
            (string part, MeshFaultKind kind) = same.Key;
            int count = same.Count();
            string what = kind switch
            {
                MeshFaultKind.OpenEdge => "open edges",
                MeshFaultKind.CrowdedEdge => "edges of more than two triangles",
                MeshFaultKind.TurnedNeighbours => "edges between triangles turned against each other",
                _ => "triangles without area",
            };
            FigurePlace place = references.PlaceOf(same.First().Place);
            yield return string.Create(
                CultureInfo.InvariantCulture,
                $"{part}: {count} {what}, the first at x {place.X:0.#}, y {place.Y:0.#}, row {place.Row:0.#}"
            );
        }
    }

    private static double HeightOf(Model model, string path, CancellationToken cancellationToken)
    {
        float height = ModelFacts.Of(model, cancellationToken).Bounds.Size.Y;
        return height is > 0 and <= 1000
            ? height
            : throw new MalformedFileException(
                $"{path}: the model is not between 0 and 1000 m tall, so it gives the pictures no scale"
            );
    }
}
