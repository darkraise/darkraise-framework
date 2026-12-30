using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Gltf;
using Darkraise.Models.Painting;
using Darkraise.Models.Rigging;

namespace Darkraise.Dlender;

/// <summary><c>dlender build</c>: a parts file made to a model, measured and counted as a round.</summary>
internal static class BuildCommand
{
    public static BuildAnswer Run(Arguments arguments, TextWriter progress, CancellationToken cancellationToken)
    {
        double? over = arguments.Number("--over", 0, 100);
        bool strict = arguments.Flag("--strict");
        string? only = arguments.Text("--only");
        IReadOnlyDictionary<string, string> set = arguments.Set();
        var zooms = Zooms.Of(arguments);
        var steps = new Steps();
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
            set,
            null,
            cancellationToken
        );
        if (over is not null && (file.References is null || only is not null))
            throw new ArgumentsException("--over is for a whole figure whose file names pictures");
        if (zooms.Any && file.References is null)
            throw new ArgumentsException("--zoom is for a file that names pictures");
        if (file.References is not null)
            zooms.Check(file.References);
        if (only is not null && !file.PartNames.Contains(only))
            throw new MalformedFileException(
                $"the figure has no part '{only}'; the nearest is '{Arguments.Nearest(only, file.PartNames)}'"
            );
        RoundLog rounds = RoundLog.Read(folder);
        steps.Done("read");

        BuiltFigure figure = FigureBuilder.Build(file, only, cancellationToken);
        steps.Done("shapes");
        if (file.IsPainted)
            figure = FigurePainter.Paint(file, figure, steps.Done, cancellationToken);
        if (file.IsRigged)
        {
            figure = FigureRig.Bind(file, figure, cancellationToken);
            steps.Done("rig");
        }

        // One part alone keeps its bones and stands still.
        if (file.IsWalking && only is null)
        {
            figure = WalkClip.Make(file, figure, cancellationToken);
            steps.Done("walk");
        }

        using var files = new OutputFiles(folder);
        string suffix = only is null ? "" : "." + OutputFiles.NameOf(only);
        files.Write(
            "model",
            $"{OutputFiles.NameOf(file.Name)}{suffix}.glb",
            stream => GlbWriter.Write(figure.Model, stream, null, cancellationToken)
        );
        steps.Done("model");
        var wanted = new Wanted
        {
            Part = only,
            NoColours = file.IsPainted ? null : "the figure is not painted: its file has no 'paint'",
            Face = file.Face,
            FaceFrom = "paint.face",
            NoFace = file.IsPainted
                ? "'face' in the file's 'paint' says where it is, and is missing"
                : "the figure is not painted",
            NoMotion = file.IsRigged
                ? "the figure has no walk: its file has no 'walk'"
                : "the figure has no bones: its file has no 'rig'",
            MetresPerDot = file.MetresPerDot,
            Zooms = zooms,
        };
        Measured measured = Measured.Of(figure.Model, file.References, wanted, files, steps, cancellationToken);
        BuiltPart most = figure.Parts.Concat(figure.Guides).MaxBy(part => part.Numbers)!;
        FigureBars bars = FigureBars.Default;
        Dictionary<string, FigureGate> gates = Gates.Of(
            measured,
            bars with
            {
                OutlineMean = over ?? bars.OutlineMean,
            },
            isWhole: only is null
        );
        if (strict)
        {
            gates["rawPercent"] = FigureGate.AtMost(bars.RawPercent, figure.RawShare * 100);
            gates["partNumbers"] = FigureGate.AtMost(bars.PartNumbers, most.Numbers);
            gates["fileNumbers"] = FigureGate.AtMost(bars.FileNumbers, figure.Numbers);

            // The bar is a share of the whole figure's surface; an eye alone may well be copied in full.
            if (figure.Sheet is PaintedSheet painted)
                gates["copiedPercent"] = only is null
                    ? FigureGate.AtMost(bars.CopiedPercent, painted.CopiedShare * 100)
                    : FigureGate.Told(painted.CopiedShare * 100);
            if (file.IsPainted || file.IsRigged)
                gates["paintRigNumbers"] = FigureGate.AtMost(bars.PaintRigNumbers, figure.PaintNumbers + figure.RigNumbers);
        }

        cancellationToken.ThrowIfCancellationRequested();
        AddedRound round = rounds.Add(
            new Round
            {
                At = DateTimeOffset.UtcNow,
                Only = only,
                Mean = measured.Mean,
                Views = measured.Views?.ToDictionary(view => view.View, view => view.Agreement) ?? [],
                BadEdges = measured.Faults.BadEdges,
                Gates = gates,
                ViewsHash = file.References?.Hash,
                Set = set.Count == 0 ? null : set,
            },
            parts,
            () => files.Commit(cancellationToken),
            cancellationToken
        );
        files.Keep();
        steps.Done("files");

        return new BuildAnswer
        {
            Ok = gates.Values.All(gate => gate.Ok),
            Gates = gates,
            NotMeasured = measured.NotMeasured,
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
            Paint = figure.Sheet is PaintedSheet sheet
                ? new Raw(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{{ \"sheet\": {sheet.Size}, \"pieces\": {sheet.Pieces}, \"usedPercent\": {sheet.Used * 100:0.#}, \"texelsPerDot\": {sheet.TexelsPerDot:0.###}, \"copiedPercent\": {sheet.CopiedShare * 100:0.##}, \"creasedPercent\": {sheet.CreasedShare * 100:0.##}, \"numbers\": {figure.PaintNumbers} }}"
                    )
                )
                : null,
            Rig = file.IsRigged
                ? new Raw(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{{ \"bones\": {figure.Bones.Count}, \"numbers\": {figure.RigNumbers} }}"
                    )
                )
                : null,
            Colours = measured.ColoursAnswer,
            Face = measured.FaceAnswer,
            Motion = measured.DescribeMotion(file.MetresPerDot, file.GroundRow),
            Specks = measured.DescribeSpecks(file.MetresPerDot, file.GroundRow),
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
            Steps = steps.Seconds,
        };
    }
}
