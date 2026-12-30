using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Models.Comparing;

namespace Darkraise.Dlender;

/// <summary>The pieces of the pictures asked for with <c>--zoom</c>.</summary>
internal sealed class Zooms
{
    private readonly (string View, RectI Area)[] _all;

    private Zooms((string, RectI)[] all) => _all = all;

    public bool Any => _all.Length > 0;

    public static Zooms Of(Arguments arguments) =>
        new([
            .. arguments
                .All("--zoom")
                .Select(text =>
                {
                    (string view, double left, double top, double right, double bottom) = Arguments.AreaOf(
                        "--zoom",
                        text,
                        "columns and rows of the picture"
                    );
                    var area = new RectI(
                        (int)left,
                        (int)top,
                        (int)Math.Ceiling(right - (int)left),
                        (int)Math.Ceiling(bottom - (int)top)
                    );
                    return (view, area);
                }),
        ]);

    /// <summary>Refuses a piece of a view that is not there, or beside its picture.</summary>
    /// <exception cref="MalformedFileException">There is one; the message names it.</exception>
    public void Check(ReferenceSet references)
    {
        foreach ((string name, RectI area) in _all)
        {
            ReferenceView view = ViewOf(references, name, "--zoom");
            if (RectI.Intersect(area, new RectI(0, 0, view.Width, view.Height)).IsEmpty)
                throw new MalformedFileException(
                    $"--zoom: the area lies outside the picture of {name}, which has {view.Width} columns and {view.Height} rows"
                );
        }
    }

    /// <summary>Writes each piece as <paramref name="draw"/> shows it.</summary>
    /// <param name="references">The pictures, which <see cref="Check"/> has seen.</param>
    /// <param name="files">Where the pieces go.</param>
    /// <param name="suffix">What the files' names get before their ending.</param>
    /// <param name="draw">Draws a piece of a view.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public void Write(
        ReferenceSet references,
        OutputFiles files,
        string suffix,
        Func<ReferenceView, RectI, PixelBuffer> draw,
        CancellationToken cancellationToken
    )
    {
        for (int i = 0; i < _all.Length; i++)
        {
            (string name, RectI area) = _all[i];
            // The second piece of a view gets a number, so that it does not replace the first.
            int earlier = _all.Take(i).Count(zoom => zoom.View == name);
            string number = earlier == 0 ? "" : $".{earlier + 1}";
            using PixelBuffer piece = draw(ViewOf(references, name, "--zoom"), area);
            files.WritePicture(
                $"zoom.{name}{number}",
                $"zoom.{OutputFiles.NameOf(name)}{number}{suffix}.png",
                piece,
                cancellationToken
            );
        }
    }

    /// <summary>The view of this name.</summary>
    /// <param name="references">The pictures.</param>
    /// <param name="name">The name.</param>
    /// <param name="option">The option that gave the name.</param>
    /// <exception cref="MalformedFileException">There is none; the message tells the nearest.</exception>
    public static ReferenceView ViewOf(ReferenceSet references, string name, string option) =>
        references.Views.FirstOrDefault(view => view.Name == name)
        ?? throw new MalformedFileException(
            $"{option}: there is no view '{name}'; the nearest is '{Arguments.Nearest(name, references.Views.Select(view => view.Name))}'"
        );
}
