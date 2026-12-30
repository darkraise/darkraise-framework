using System.Globalization;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Models.Comparing;
using Darkraise.Models.Polygons;

namespace Darkraise.Dlender;

/// <summary>
/// <c>--sheet</c>: all pictures of a call on as few files as they need, numbered in their order. A sheet is written as soon as its
/// last picture is there, so that few are held at once.
/// </summary>
internal sealed class Sheets : IDisposable
{
    internal const string Option = "--sheet";

    private readonly IReadOnlyList<PictureSheet> _sheets;

    /// <summary>Places the pictures, before any is drawn.</summary>
    /// <param name="path">The file of the first sheet; the others have their number behind its name.</param>
    /// <param name="views">What is shown, in its order.</param>
    /// <exception cref="ArgumentsException">A view is larger than a sheet.</exception>
    public Sheets(string path, IReadOnlyList<PolygonView> views)
    {
        if (views.FirstOrDefault(view => view.Size > PictureSheet.MostSide) is PolygonView large)
            throw new ArgumentsException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{Option}: the view '{large.Name}' has a \"size\" of {large.Size}, and a sheet takes one of {PictureSheet.MostSide} at the most; --picture alone writes it so large"
                )
            );
        _sheets = PictureSheet.Place([.. views.SelectMany(view => view.ShotNames.Select(_ => new SizeI(view.Size, view.Size)))]);
        Files = [.. _sheets.Select((_, i) => i == 0 ? Path.GetFullPath(path) : Numbered(Path.GetFullPath(path), i + 1))];
        var shown = new OrderedDictionary<string, string>();
        foreach (PolygonView view in views)
            for (int i = 0; i < view.ShotNames.Count; i++)
                shown.Add(
                    (shown.Count + 1).ToString(CultureInfo.InvariantCulture),
                    view.Clip is null
                        ? view.ShotNames[i]
                        : string.Create(CultureInfo.InvariantCulture, $"{view.ShotNames[i]} at {view.Moments[i].At:0.###} s")
                );
        Shown = shown;
    }

    /// <summary>The whole paths of the sheets.</summary>
    public IReadOnlyList<string> Files { get; }

    /// <summary>What each number is: the view, or a moment of it.</summary>
    public IReadOnlyDictionary<string, string> Shown { get; }

    /// <summary>Shows a picture, and writes its sheet when that was the last one missing on it.</summary>
    /// <param name="number">Its number, from 1.</param>
    /// <param name="picture">The picture.</param>
    /// <param name="files">Where the sheet goes.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public void Show(int number, PixelBuffer picture, OutputFiles files, CancellationToken cancellationToken)
    {
        int i = _sheets.Count - 1;
        while (_sheets[i].First > number)
            i--;
        PictureSheet sheet = _sheets[i];
        sheet.Show(number, picture);
        if (!sheet.IsFull)
            return;
        string name = i == 0 ? "sheet" : string.Create(CultureInfo.InvariantCulture, $"sheet.{i + 1}");
        files.WritePicture(name, Files[i], sheet.Picture, cancellationToken);
        sheet.Dispose();
    }

    public void Dispose()
    {
        foreach (PictureSheet sheet in _sheets)
            sheet.Dispose();
    }

    private static string Numbered(string path, int number) =>
        Path.Combine(
            Path.GetDirectoryName(path)!,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{Path.GetFileNameWithoutExtension(path)}-{number}{Path.GetExtension(path)}"
            )
        );
}
