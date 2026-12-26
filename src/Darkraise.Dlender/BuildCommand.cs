using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Gltf;

namespace Darkraise.Dlender;

/// <summary><c>dlender build</c>: a parts file made to a model, measured and counted as a round.</summary>
internal static class BuildCommand
{
    public static BuildAnswer Run(Arguments arguments, CancellationToken cancellationToken)
    {
        double? over = arguments.Number("--over", 0, 100);
        bool strict = arguments.Flag("--strict");
        string? only = arguments.Text("--only");
        string folder = OutputFiles.FolderOf(arguments.Text("--out"));
        arguments.RefuseOthers();
        if (arguments.Files.Count != 1 || arguments.Pictures.Count > 0)
            throw new ArgumentsException("one parts file is expected, which names its pictures: dlender build <parts file>");
        string path = arguments.Files[0];

        // The round keeps the file it read, also when the file is written to meanwhile.
        byte[] parts = InputFile.ReadAll(path, BuildLimits.Default.MaxFileBytes);
        string beside = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        FigureFile file = FigureFile.Read(
            parts,
            name => IO.ByteSource.FromFile(Path.Combine(beside, name)),
            null,
            cancellationToken
        );
        if (over is not null && (file.References is null || only is not null))
            throw new ArgumentsException("--over is for a whole figure whose file names pictures");
        if (only is not null && !file.PartNames.Contains(only))
            throw new MalformedFileException(
                $"the figure has no part '{only}'; the nearest is '{Arguments.Nearest(only, file.PartNames)}'"
            );
        RoundLog rounds = RoundLog.Read(folder);

        BuiltFigure figure = FigureBuilder.Build(file, only, cancellationToken);
        using var files = new OutputFiles(folder);
        string suffix = only is null ? "" : "." + OutputFiles.NameOf(only);
        files.Write(
            "model",
            $"{OutputFiles.NameOf(file.Name)}{suffix}.glb",
            stream => GlbWriter.Write(figure.Model, stream, null, cancellationToken)
        );
        Measured measured = Measured.Of(figure.Model, file.References, files, suffix, cancellationToken);
        BuiltPart most = figure.Parts.Concat(figure.Guides).MaxBy(part => part.Numbers)!;
        Gates gates = Gates.Of(measured, only is null ? over ?? Gates.UsualBar : null) with
        {
            RawPercent = strict ? Gate.AtMost(Gates.MostRawPercent, Math.Round(figure.RawShare * 100, 2)) : null,
            PartNumbers = strict ? Gate.AtMost(Gates.MostPartNumbers, most.Numbers) : null,
            FileNumbers = strict ? Gate.AtMost(Gates.MostFileNumbers, figure.Numbers) : null,
        };
        cancellationToken.ThrowIfCancellationRequested();
        AddedRound round = rounds.Add(
            new Round
            {
                At = DateTimeOffset.UtcNow,
                Only = only,
                Mean = measured.Mean,
                Views = measured.Views?.ToDictionary(view => view.View, view => view.Agreement) ?? [],
                BadEdges = measured.Faults.BadEdges,
                Triangles = figure.Triangles,
                Missed = gates.Missed(),
                ViewsHash = file.References?.Hash,
            },
            parts,
            () => files.Commit(cancellationToken),
            cancellationToken
        );
        files.Keep();

        return new BuildAnswer
        {
            Ok = gates.Hold(),
            Gates = gates,
            Round = new RoundAnswer(round.Round.Number, round.Tries, round.Verdict),
            Input = new InputAnswer(
                Math.Round(figure.RawShare * 100, 2),
                [
                    .. figure
                        .Parts.Where(part => part.IsRaw)
                        .Concat(figure.Guides.Where(guide => guide.IsRaw))
                        .Select(part => part.Name),
                ],
                figure.Numbers,
                string.Create(CultureInfo.InvariantCulture, $"{most.Name}: {most.Numbers}")
            ),
            Mean = measured.Mean,
            Ceiling = measured.Ceiling,
            ViewsHash = file.References?.Hash,
            Views = measured.Views,
            MeshFaults = measured.DescribeFaults(file.MetresPerDot, file.GroundRow),
            EmptyTriangles = measured.Faults.EmptyTriangles,
            Parts = figure.Parts.ToDictionary(
                part => part.Name,
                part => new Raw(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{{ \"triangles\": {part.Triangles}, \"numbers\": {part.Numbers} }}"
                    )
                )
            ),
            Files = files.Written,
        };
    }
}
