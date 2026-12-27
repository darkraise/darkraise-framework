using System.Globalization;
using Darkraise.Imaging.Pixels;
using Darkraise.Models.Comparing;

namespace Darkraise.Dlender;

/// <summary><c>dlender look</c>: what the reference pictures say, measured.</summary>
internal static class LookCommand
{
    /// <summary>Not the folder of build and compare: that one counts the rounds of a figure.</summary>
    internal const string UsualFolder = "dlender-look";

    private const double UsualHeight = 1.7;
    private const int UsualStep = 20;

    public static LookAnswer Run(Arguments arguments, CancellationToken cancellationToken)
    {
        double? height = arguments.Number("--height", 0.001, 1000);
        int step = (int)(arguments.Number("--rows", 1, 10_000) ?? UsualStep);
        var zooms = Zooms.Of(arguments);
        string? views = arguments.Text("--views");
        using var files = new OutputFiles(OutputFiles.FolderOf(arguments.Text("--out"), UsualFolder));
        arguments.RefuseOthers();
        if (arguments.Files.Count > (views is null ? 1 : 0))
            throw new ArgumentsException("one file with the views is expected: dlender look <file>");
        References pictures = References.Of(arguments, views ?? arguments.Files.FirstOrDefault());
        if (height is not null && !pictures.NeedHeight)
            throw new ArgumentsException("--height is for pictures; a file with views has its scale in metresPerDot");

        ReferenceSet references = pictures.Read(height ?? UsualHeight, cancellationToken);
        PictureMeasures measures = PictureMeasures.Of(references, cancellationToken);
        zooms.Check(references);
        foreach (ReferenceView view in references.Views)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using PixelBuffer cutout = view.DrawCutout();
            files.WritePicture($"cutout.{view.Name}", $"cutout.{OutputFiles.NameOf(view.Name)}.png", cutout, cancellationToken);
        }

        zooms.Write(references, files, "", (view, area) => PictureZoom.Draw(view, area, cancellationToken), cancellationToken);
        files.Commit(cancellationToken);
        files.Keep();
        return new LookAnswer
        {
            Ok = true,
            ViewsHash = references.Hash,
            Ceiling = Math.Round(measures.Ceiling, 2),
            Opposites =
            [
                .. measures.Opposites.Select(pair => new OppositeAnswer(
                    $"{pair.View} and {pair.Other}",
                    Math.Round(pair.Share, 2),
                    Math.Round(pair.Ceiling, 2)
                )),
            ],
            Disagreements = measures.Disagreements,
            Pictures = [.. references.Views.Zip(measures.Views, (view, measured) => Describe(references, view, measured, step))],
            Views = new Raw(references.ToJson().Replace("\n", "\n  ", StringComparison.Ordinal)),
            Files = files.Written,
            Notes =
                pictures.NeedHeight && height is null
                    ?
                    [
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"the figure is taken to be {UsualHeight} m tall; --height <metres> says otherwise"
                        ),
                    ]
                    : null,
        };
    }

    private static PictureAnswer Describe(ReferenceSet references, ReferenceView view, PictureViewMeasures measured, int step) =>
        new()
        {
            View = view.Name,
            Turn = view.Turn,
            Centre = view.Centre,
            Size = Raw.Of(view.Width, view.Height),
            Box = Raw.Of(measured.Left, measured.Top, measured.Right, measured.Bottom),
            Width = measured.Width,
            Height = measured.Height,
            HeightInMetres = Math.Round(measured.Height * references.MetresPerDot, 3),
            Colours =
            [
                .. measured.Colours.Select(colour =>
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"#{colour.Colour.R:X2}{colour.Colour.G:X2}{colour.Colour.B:X2} {colour.Share:0.#} %, rows {colour.FromRow} to {colour.ToRow}"
                    )
                ),
            ],
            RowsCount = measured.Direction switch
            {
                PictureDirection.OwnLeft => "x: dots from the middle towards the figure's own left",
                PictureDirection.Back => "y: dots from the middle towards the figure's back",
                _ => "dots from the middle to the right in the picture",
            },
            Rows = measured
                .Rows.Where(row => row.Row % step == 0 || row.Row == measured.Top || row.Row == measured.Bottom)
                .ToDictionary(
                    row => row.Row.ToString(CultureInfo.InvariantCulture),
                    row => Raw.Of(row.Spans.Select(span => Raw.Of(span.From, span.To)))
                ),
        };
}
