using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Dlender;

/// <summary><c>dlender compare</c>: a model from anywhere against the reference pictures.</summary>
internal static class CompareCommand
{
    public static CompareAnswer Run(Arguments arguments, CancellationToken cancellationToken)
    {
        double? over = arguments.Number("--over", 0, 100);
        string? only = arguments.Text("--part");
        if (over is not null && only is not null)
            throw new ArgumentsException("--over is for a whole figure: no picture shows a part alone");
        string? views = arguments.Text("--views");
        FaceBox? face = arguments.Text("--face") is string box ? FaceOf(box) : null;
        var zooms = Zooms.Of(arguments);
        var steps = new Steps();
        using var files = new OutputFiles(OutputFiles.FolderOf(arguments.Text("--out")));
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

        float size = ModelFacts.Of(model, cancellationToken).Bounds.Size.Length();
        if (!(size is > 1e-6f and < 1e6f))
            throw new MalformedFileException(
                $"{arguments.Files[0]}: the model is {(size <= 1e-6f ? "a mere point" : "too large to draw")}, its size is told in metres"
            );
        ReferenceSet references = pictures.Read(height, cancellationToken);
        zooms.Check(references);
        if (face is not null)
            Zooms.ViewOf(references, face.View, "--face");
        steps.Done("read");
        var wanted = new Wanted
        {
            Part = only,
            IsTakenApart = true,
            Face = face,
            FaceFrom = "--face",
            NoFace = "no --face says where it is",
            NoMotion = "the model has no clip",
            MetresPerDot = references.MetresPerDot,
            Zooms = zooms,
        };
        Measured measured = Measured.Of(model, references, wanted, files, steps, cancellationToken);
        FigureBars bars = FigureBars.Default;
        Dictionary<string, FigureGate> gates = Gates.Of(
            measured,
            bars with
            {
                OutlineMean = over ?? bars.OutlineMean,
            },
            isWhole: only is null
        );
        files.Commit(cancellationToken);
        files.Keep();
        steps.Done("files");
        return new CompareAnswer
        {
            Ok = gates.Values.All(gate => gate.Ok),
            Gates = gates,
            NotMeasured = measured.NotMeasured,
            Mean = measured.Mean,
            Ceiling = measured.Ceiling,
            ViewsHash = references.Hash,
            Views = measured.Views,
            Colours = measured.ColoursAnswer,
            Face = measured.FaceAnswer,
            Motion = measured.DescribeMotion(references.MetresPerDot, references.GroundRow),
            Specks = measured.DescribeSpecks(references.MetresPerDot, references.GroundRow),
            MeshFaults = measured.DescribeFaults(references.MetresPerDot, references.GroundRow),
            EmptyTriangles = measured.Faults.EmptyTriangles,
            Parts = parts.GroupBy(part => part.Name).ToDictionary(same => same.Key, same => same.Sum(part => part.Triangles)),
            Files = files.Written,
            Steps = steps.Seconds,
        };
    }

    private static FaceBox FaceOf(string text)
    {
        (string view, double left, double top, double right, double bottom) = Arguments.AreaOf(
            "--face",
            text,
            "dots from the figure's middle and rows of the picture"
        );
        return new FaceBox(view, left, top, right, bottom);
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
