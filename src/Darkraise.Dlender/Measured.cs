using System.Globalization;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Comparing;
using Darkraise.Models.Rigging;

namespace Darkraise.Dlender;

/// <summary>A model held against its pictures, or against none, with its pictures written: what compare and build have in common.</summary>
internal sealed class Measured
{
    /// <summary>A smaller difference of two colours is not seen, so it is not told.</summary>
    private const double Seen = 1;

    private const int MostWorst = 8;
    private const int MostNotes = 8;

    /// <summary>The small places lie all over a figure, and a small one may be the one that is seen.</summary>
    private const int MostSpecks = 30;

    /// <summary>The share of a face that a part alone has to cover to be measured as that face.</summary>
    private const double Covering = 0.9;

    public required IReadOnlyList<ModelPart> Parts { get; init; }

    public required MeshFaults Faults { get; init; }

    /// <summary>Null without pictures.</summary>
    public required OutlineComparison? Comparison { get; init; }

    /// <summary>Null when <see cref="NotMeasured"/> says why.</summary>
    public required FigureColours? Colours { get; init; }

    /// <summary>Null when <see cref="NotMeasured"/> says why.</summary>
    public required FaceColours? Face { get; init; }

    /// <summary>What the model's first clip does to it; null when <see cref="NotMeasured"/> says why.</summary>
    public required MotionFaults? Motion { get; init; }

    /// <summary>Where a part comes through another at rest; null when <see cref="NotMeasured"/> says why.</summary>
    public required PartSpecks? Specks { get; init; }

    public required IReadOnlyDictionary<string, string> NotMeasured { get; init; }

    public ColoursAnswer? ColoursAnswer =>
        Colours is null
            ? null
            : new ColoursAnswer(
                Colours.Views.ToDictionary(view => view.Name, view => Math.Round(view.Difference, 2)),
                [.. Colours.Parts.Where(part => part.Difference >= Seen).Take(MostWorst).Select(part => part.ToString())]
            );

    public FaceAnswer? FaceAnswer =>
        Face is null
            ? null
            : new FaceAnswer(
                Face.Box.ToString(),
                [.. Face.Worst.Where(worst => worst.Difference >= Seen).Select(worst => worst.ToString())]
            );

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
    /// <param name="wanted">What is measured besides the outlines.</param>
    /// <param name="files">Where the pictures go.</param>
    /// <param name="steps">Gets the time of each step.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public static Measured Of(
        Model model,
        ReferenceSet? references,
        Wanted wanted,
        OutputFiles files,
        Steps steps,
        CancellationToken cancellationToken
    )
    {
        var notMeasured = new Dictionary<string, string>();
        string suffix = wanted.Part is null ? "" : "." + OutputFiles.NameOf(wanted.Part);
        bool isColoured = FigureColours.Has(model);
        OutlineComparison? comparison = null;
        FigureColours? colours = null;
        if (references is null)
        {
            notMeasured["outlines"] = "the file names no pictures";
        }
        else
        {
            comparison = OutlineComparison.Compare(model, references, cancellationToken);
            steps.Done("outlines");
        }

        // A model from elsewhere may be one mesh: its parts are the pieces that hang together.
        var inParts = new Lazy<Model>(() => wanted.IsTakenApart ? ModelPieces.TakeApart(model, cancellationToken) : model);
        string? noColours =
            references is null ? "there are no pictures to compare with"
            : wanted.NoColours is not null ? wanted.NoColours
            : isColoured ? null
            : "the model has none: its materials are grey, and neither they nor its points carry colours";
        if (noColours is null)
        {
            if (wanted.Face is not null && FigureColours.CheckFace(references!, wanted.Face) is string wrong)
                throw new MalformedFileException($"{wanted.FaceFrom}: {wrong}");
            colours = FigureColours.Compare(inParts.Value, references!, wanted.Face, cancellationToken);
            steps.Done("colours");
        }
        else
        {
            notMeasured["colours"] = noColours;
        }

        FaceColours? face = colours?.Face;
        if (wanted.Face is null)
            notMeasured["face"] = references is null ? noColours! : wanted.NoFace;
        else if (noColours is not null)
            notMeasured["face"] = noColours;
        else if (wanted.Part is not null && face!.Covered < Covering)
        {
            notMeasured["face"] = string.Create(
                CultureInfo.InvariantCulture,
                $"'{wanted.Part}' covers only {face.Covered * 100:0} % of its box"
            );
            face = null;
        }
        else if (!face!.CanTellMarks)
        {
            notMeasured["faceMarks"] =
                $"a side of the face's box is under {FaceColours.LeastBoxForMarks} dots, so an eye is too small to be missed in the face's number: look at the face enlarged";
        }

        MotionFaults? motion = null;
        ModelAnimation? clip = model.Animations.FirstOrDefault(clip => clip.Channels.Count > 0);
        string? noMotion =
            wanted.Part is not null ? "one part alone does not walk"
            : clip is not null ? null
            : wanted.NoMotion;
        if (noMotion is null)
        {
            motion = MotionFaults.Find(inParts.Value, clip!, wanted.MetresPerDot, cancellationToken);
            // One clip answers for the model, and which one it was has to be known.
            if (model.Animations.Count > 1)
                notMeasured["otherClips"] =
                    $"the model has {model.Animations.Count} clips, and motion is that of {(clip!.Name is string name ? $"'{name}'" : "the first")} alone: dlender mesh looks at any other with the step check";
            if (motion.Parts < 2)
                notMeasured["poking"] = "the model is one piece: no part can come through another";
            steps.Done("motion");
        }
        else
        {
            notMeasured["motion"] = noMotion;
        }

        PartSpecks? specks = null;
        if (wanted.Part is not null)
        {
            notMeasured["specks"] = "one part alone has no other to come through";
        }
        else
        {
            specks = PartSpecks.Find(inParts.Value, cancellationToken: cancellationToken);
            if (specks.NotJudged.Count > 0)
                notMeasured["specks"] =
                    $"the material of {string.Join(", ", specks.NotJudged.Take(MostNotes).Select(part => $"'{part}'"))}"
                    + (specks.NotJudged.Count > MostNotes ? $" and {specks.NotJudged.Count - MostNotes} more" : "")
                    + " cuts holes into it: neither what comes through there is told nor where it comes through others";
            steps.Done("specks");
        }

        // What was left out while the model was read or drawn; cameras show nothing of it.
        string[] leftOut =
        [
            .. model
                .Report.Notes.Concat(colours?.NotDrawn.Notes ?? [])
                .Where(note => note.Kind != ModelLoadNoteKind.SkippedCamera)
                .Select(note => note.Message)
                .Distinct(),
        ];
        if (leftOut.Length > 0)
            notMeasured["model"] =
                string.Join(" ", leftOut.Take(MostNotes))
                + (leftOut.Length > MostNotes ? $" And {leftOut.Length - MostNotes} more." : "");

        if (references is not null)
        {
            Write(
                "sheet",
                "compare",
                inColour =>
                    ComparisonSheet.Draw(model, references, comparison!, inColour: inColour, cancellationToken: cancellationToken)
            );
            wanted.Zooms.Write(
                references,
                files,
                suffix,
                (view, area) => PictureZoom.DrawBeside(model, references, view, area, cancellationToken),
                cancellationToken
            );
        }

        Write("figure", "figure", inColour => ModelSheet.Draw(model, inColour: inColour, cancellationToken: cancellationToken));
        if (motion is not null)
        {
            using PixelBuffer moments = MotionSheet.Draw(model, clip!, cancellationToken: cancellationToken);
            files.WritePicture("walk", "walk.png", moments, cancellationToken);
        }

        steps.Done("pictures");
        var measured = new Measured
        {
            Parts = ModelParts.Of(model, cancellationToken),
            Faults = MeshFaults.Find(model, cancellationToken),
            Comparison = comparison,
            Colours = colours,
            Face = face,
            Motion = motion,
            Specks = specks,
            NotMeasured = notMeasured,
        };
        steps.Done("faults");
        return measured;

        // The shape is judged in grey, the paint in colour.
        void Write(string name, string file, Func<bool, PixelBuffer> draw)
        {
            using (PixelBuffer picture = draw(isColoured))
                files.WritePicture(name, $"{file}{suffix}.png", picture, cancellationToken);
            if (!isColoured)
                return;
            using PixelBuffer grey = draw(false);
            files.WritePicture($"{name}.grey", $"{file}.grey{suffix}.png", grey, cancellationToken);
        }
    }

    /// <summary>What the clip does to the model, with places in dots; null when it was not measured.</summary>
    public MotionAnswer? DescribeMotion(double metresPerDot, double groundRow)
    {
        if (Motion is not MotionFaults motion)
            return null;
        bool hasParts = motion.Parts > 1;
        return new MotionAnswer(
            Math.Round(motion.LongestStretch, 2),
            [
                .. motion
                    .Torn.Take(MostWorst)
                    .Select(torn =>
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"{torn.Part}: {torn.Edges} edges at {torn.Time:0.00} s, the worst {torn.Stretch:0.#} times as long as at rest, {PlaceOf(torn.Place)}"
                        )
                    ),
            ],
            string.Create(
                CultureInfo.InvariantCulture,
                $"from {motion.Lowest.Metres * 1000:0.#} mm at {motion.Lowest.Time:0.00} s to {motion.Highest.Metres * 1000:0.#} mm at {motion.Highest.Time:0.00} s"
            ),
            hasParts ? [.. motion.Poking.Take(MostWorst).Select(met => Told(met, "through", "out"))] : null,
            hasParts ? Math.Round(motion.SinkingShare * 100, 3) : null,
            hasParts ? [.. motion.Sinking.Take(MostWorst).Select(met => Told(met, "into", "deep"))] : null
        );

        string Told(PartMeeting met, string way, string far) =>
            string.Create(
                CultureInfo.InvariantCulture,
                $"{met.Part} {way} {met.Other}: {met.Share * 100:0.###} % of the surface, up to {met.Depth / metresPerDot:0.#} dots {far} at {met.Time:0.00} s, {PlaceOf(met.Place)}"
            );

        string PlaceOf(Vector3 point)
        {
            FigurePlace place = FigurePlace.Of(point, metresPerDot, groundRow);
            return string.Create(
                CultureInfo.InvariantCulture,
                $"at rest at x {place.X:0.#}, y {place.Y:0.#}, row {place.Row:0.#}"
            );
        }
    }

    /// <summary>The small places where a part comes through another, in dots; null when they were not looked for.</summary>
    public SpecksAnswer? DescribeSpecks(double metresPerDot, double groundRow)
    {
        return Specks is null ? null : new SpecksAnswer(Specks.All.Count, [.. Specks.All.Take(MostSpecks).Select(Told)]);

        string Told(PartSpeck speck)
        {
            FigurePlace place = FigurePlace.Of(speck.Place, metresPerDot, groundRow);
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{speck.Part} through {speck.Around}: {speck.Area / (metresPerDot * metresPerDot):0.#} dots² large, seen from turn {speck.Turn:0.#}, at x {place.X:0.#}, y {place.Y:0.#}, row {place.Row:0.#}"
            );
        }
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
