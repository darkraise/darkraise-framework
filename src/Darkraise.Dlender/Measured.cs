using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Comparing;

namespace Darkraise.Dlender;

/// <summary>A model held against its pictures, or against none, with its pictures written: what compare and build have in common.</summary>
internal sealed class Measured
{
    /// <summary>A smaller difference of two colours is not seen, so it is not told.</summary>
    private const double Seen = 1;

    private const int MostWorst = 8;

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

        string? noColours =
            references is null ? "there are no pictures to compare with"
            : wanted.NoColours is not null ? wanted.NoColours
            : isColoured ? null
            : "the model has none: its materials are grey, and neither they nor its points carry colours";
        if (noColours is null)
        {
            colours = ColoursOf(model, references!, wanted, cancellationToken);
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
        steps.Done("pictures");
        var measured = new Measured
        {
            Parts = ModelParts.Of(model, cancellationToken),
            Faults = MeshFaults.Find(model, cancellationToken),
            Comparison = comparison,
            Colours = colours,
            Face = face,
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

    private static FigureColours ColoursOf(
        Model model,
        ReferenceSet references,
        Wanted wanted,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return FigureColours.Compare(
                wanted.IsTakenApart ? ModelPieces.TakeApart(model, cancellationToken) : model,
                references,
                wanted.Face,
                cancellationToken
            );
        }
        catch (ArgumentException error) when (wanted.Face is not null && error.ParamName == "face")
        {
            throw new MalformedFileException(
                $"{wanted.FaceFrom}: {wanted.Face} holds nothing of the figure in that picture",
                error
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
