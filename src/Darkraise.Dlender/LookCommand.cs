using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Models.Comparing;

namespace Darkraise.Dlender;

/// <summary><c>dlender look</c>: what the reference pictures say, measured.</summary>
internal static class LookCommand
{
    private const double UsualHeight = 1.7;
    private const int UsualStep = 20;

    public static LookAnswer Run(Arguments arguments, CancellationToken cancellationToken)
    {
        double? height = arguments.Number("--height", 0.001, 1000);
        int step = (int)(arguments.Number("--rows", 1, 10_000) ?? UsualStep);
        (string View, RectI Area)[] zooms = [.. arguments.All("--zoom").Select(ZoomOf)];
        string? views = arguments.Text("--views");
        using var files = new OutputFiles(OutputFiles.FolderOf(arguments.Text("--out")));
        arguments.RefuseOthers();
        if (arguments.Files.Count > (views is null ? 1 : 0))
            throw new ArgumentsException("one file with the views is expected: dlender look <file>");
        References pictures = References.Of(arguments, views ?? arguments.Files.FirstOrDefault());
        if (height is not null && !pictures.NeedHeight)
            throw new ArgumentsException("--height is for pictures; a file with views has its scale in metresPerDot");

        ReferenceSet references = pictures.Read(height ?? UsualHeight, cancellationToken);
        PictureMeasures measures = PictureMeasures.Of(references, cancellationToken);
        foreach ((string name, _) in zooms)
            if (!references.Views.Any(view => view.Name == name))
                throw new MalformedFileException(
                    $"--zoom: there is no view '{name}'; the nearest is '{Arguments.Nearest(name, references.Views.Select(view => view.Name))}'"
                );
        foreach (ReferenceView view in references.Views)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using PixelBuffer cutout = view.DrawCutout();
            files.WritePicture($"cutout.{view.Name}", $"cutout.{OutputFiles.NameOf(view.Name)}.png", cutout, cancellationToken);
        }

        for (int i = 0; i < zooms.Length; i++)
        {
            (string name, RectI area) = zooms[i];
            ReferenceView view = references.Views.First(view => view.Name == name);
            if (RectI.Intersect(area, new RectI(0, 0, view.Width, view.Height)).IsEmpty)
                throw new MalformedFileException(
                    $"--zoom: the area lies outside the picture of {name}, which has {view.Width} columns and {view.Height} rows"
                );
            // The second piece of a view gets a number, so that it does not replace the first.
            int earlier = zooms.Take(i).Count(zoom => zoom.View == name);
            string number = earlier == 0 ? "" : $".{earlier + 1}";
            using PixelBuffer piece = PictureZoom.Draw(view, area, cancellationToken);
            files.WritePicture($"zoom.{name}{number}", $"zoom.{OutputFiles.NameOf(name)}{number}.png", piece, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        files.Commit();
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

    private static (string, RectI) ZoomOf(string text)
    {
        int colon = text.LastIndexOf(':');
        double?[] numbers = [.. text[(colon + 1)..].Split(',').Select(Arguments.NumberOf)];
        if (
            colon <= 0
            || numbers is not [double left, double top, double right, double bottom]
            || !(right > left && bottom > top)
            || numbers.Any(number => Math.Abs(number!.Value) > 100_000)
        )
            throw new ArgumentsException(
                $"--zoom is '{text}', expected is <view>:<left>,<top>,<right>,<bottom> in columns and rows of the picture"
            );
        return (
            text[..colon],
            new RectI((int)left, (int)top, (int)Math.Ceiling(right - (int)left), (int)Math.Ceiling(bottom - (int)top))
        );
    }
}
