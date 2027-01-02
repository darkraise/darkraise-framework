using System.Diagnostics;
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
    // A painted figure takes 20 to 30 seconds.
    private const int MostVariants = 16;

    // What lies in the folder of --out beside those of the variants.
    private static readonly string[] s_taken = ["rounds", "rounds.jsonl", "dlender.lock", VariantPictures.FileName];

    public static Answer Run(Arguments arguments, TextWriter progress, CancellationToken cancellationToken)
    {
        double? over = arguments.Number("--over", 0, 100);
        bool strict = arguments.Flag("--strict");
        string? only = arguments.Text("--only");
        IReadOnlyDictionary<string, string> set = arguments.Set();
        IReadOnlyList<Variant> variants = Variants.Of(arguments, MostVariants);
        var zooms = Zooms.Of(arguments);
        var steps = new Steps();
        string folder = OutputFiles.FolderOf(arguments.Text("--out"));
        arguments.RefuseOthers();
        if (arguments.Files.Count != 1 || arguments.Pictures.Count > 0)
            throw new ArgumentsException("one parts file is expected, which names its pictures: dlender build <parts file>");
        if (variants.FirstOrDefault(one => s_taken.Contains(one.Name, StringComparer.OrdinalIgnoreCase)) is Variant taken)
            throw new ArgumentsException(
                $"{Variants.Option}: '{taken.Name}' lies in the folder of --out already, so no variant can be called so"
            );
        string path = arguments.Files[0];

        // The round keeps the file it read, also when the file is written to meanwhile.
        byte[] parts = InputFile.ReadAll(path, BuildLimits.Default.MaxFileBytes);
        string beside = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        IReadOnlyList<Variant> works = variants.Count == 0 ? [new Variant("", set)] : variants;
        // All are read before the first is built, so that one that is wrong costs no work; what they hold is let go again.
        FigureFile? alone = null;
        foreach (Variant variant in works)
        {
            FigureFile file = Read(variant);
            Variants.CheckSeeds(arguments, file.UsesSeed);
            alone = works.Count == 1 ? file : null;
        }

        RoundLog rounds = RoundLog.Read(folder);
        steps.Done("read");

        using var files = new OutputFiles(folder);
        using VariantPictures? pictures = variants.Count == 0 ? null : new VariantPictures(variants.Count);
        var built = new List<(Round Round, BuildAnswer Answer)>();
        foreach (Variant variant in works)
        {
            long started = Stopwatch.GetTimestamp();
            files.Variant = variant.Name;
            built.Add(
                Variants.In(
                    variant,
                    () =>
                        Make(
                            alone ?? Read(variant),
                            variant.Set,
                            only,
                            over,
                            strict,
                            zooms,
                            files,
                            pictures,
                            steps,
                            cancellationToken
                        )
                )
            );
            if (variants.Count > 0)
                Variants.Tell(progress, built.Count, works.Count, variant.Name, Stopwatch.GetElapsedTime(started).TotalSeconds);
        }

        files.Variant = "";
        pictures?.Write(files, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<AddedRound> added = rounds.Add(
            [.. built.Select(one => one.Round)],
            parts,
            () => files.Commit(cancellationToken),
            cancellationToken
        );
        files.Keep();
        steps.Done("files");
        foreach (((_, BuildAnswer answer), AddedRound round) in built.Zip(added))
            answer.Round = new RoundAnswer(round.Round.Number, round.Tries, round.Verdict);
        return variants.Count == 0
            ? built[0].Answer
            : AnswerOf([.. variants.Zip(built, (variant, one) => (variant.Name, one.Answer))], files, steps);

        FigureFile Read(Variant variant) =>
            Variants.In(
                variant,
                () =>
                {
                    FigureFile file = FigureFile.Read(
                        parts,
                        name => IO.ByteSource.FromFile(Path.Combine(beside, name)),
                        variant.Set,
                        null,
                        cancellationToken
                    );
                    Check(file, only, over, zooms);
                    return file;
                }
            );
    }

    /// <summary>Refuses options that a file has nothing for.</summary>
    private static void Check(FigureFile file, string? only, double? over, Zooms zooms)
    {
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
    }

    /// <summary>The one answer for all variants, short for each.</summary>
    private static BuildVariantsAnswer AnswerOf(
        IReadOnlyList<(string Name, BuildAnswer Made)> variants,
        OutputFiles files,
        Steps steps
    )
    {
        var notMeasured = new OrderedDictionary<string, string>();
        foreach ((string name, BuildAnswer made) in variants)
        foreach ((string what, string why) in made.NotMeasured)
            if (!notMeasured.TryAdd(what, why) && notMeasured[what] != why)
                notMeasured[$"{name}: {what}"] = why;
        return new BuildVariantsAnswer
        {
            Ok = variants.All(one => one.Made.Ok),
            Variants =
            [
                .. variants.Select(one => new BuildVariantAnswer(
                    one.Name,
                    one.Made.Ok,
                    one.Made.Gates.Where(gate => !gate.Value.Ok).ToDictionary(gate => gate.Key, gate => gate.Value),
                    one.Made.Round!,
                    one.Made.Triangles,
                    Variants.FilesOf(files.Written, one.Name + Variants.Parts)
                )),
            ],
            NotMeasured = notMeasured,
            Sheet = variants
                .Index()
                .ToDictionary(one => (one.Index + 1).ToString(CultureInfo.InvariantCulture), one => one.Item.Name),
            Files = Variants.FilesOf(files.Written, ""),
            Steps = steps.Seconds,
        };
    }

    /// <summary>Builds and measures a figure and writes its files; to put them in place and to count the round is left to the caller.</summary>
    private static (Round Round, BuildAnswer Answer) Make(
        FigureFile file,
        IReadOnlyDictionary<string, string> set,
        string? only,
        double? over,
        bool strict,
        Zooms zooms,
        OutputFiles files,
        VariantPictures? pictures,
        Steps steps,
        CancellationToken cancellationToken
    )
    {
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

        pictures?.Add(figure.Model, cancellationToken);
        var round = new Round
        {
            At = DateTimeOffset.UtcNow,
            Only = only,
            Mean = measured.Mean,
            Views = measured.Views?.ToDictionary(view => view.View, view => view.Agreement) ?? [],
            BadEdges = measured.Faults.BadEdges,
            Gates = gates,
            ViewsHash = file.References?.Hash,
            Set = set.Count == 0 ? null : set,
        };
        var answer = new BuildAnswer
        {
            Ok = gates.Values.All(gate => gate.Ok),
            Gates = gates,
            NotMeasured = measured.NotMeasured,
            Triangles = measured.Parts.Sum(part => part.Triangles),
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
        return (round, answer);
    }
}
