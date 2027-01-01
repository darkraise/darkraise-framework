using System.Globalization;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Models;
using Darkraise.Models.Comparing;

namespace Darkraise.Dlender;

/// <summary><c>variants.png</c>: the figures of one call beside each other, each from the front and at 45°, all at one scale and
/// numbered in their order.</summary>
/// <param name="count">How many there will be, so that all of them fit on one picture.</param>
internal sealed class VariantPictures(int count) : IDisposable
{
    internal const string FileName = "variants.png";

    // The least that a model is drawn at.
    private const int LeastHeight = 64;
    private static readonly double[] s_turns = [0, 45];

    // The figures themselves are let go: only their pictures stay until the last is there.
    private readonly List<(PixelBuffer Picture, double PixelsPerMetre)> _pictures = [];
    private readonly int _side = SideOf(count);

    /// <summary>Draws a figure.</summary>
    public void Add(Model model, CancellationToken cancellationToken)
    {
        int height = _side;
        PixelBuffer picture = Draw(height, out double pixelsPerMetre);
        // One that is wider than high is drawn smaller, not cut off.
        while (picture.Width > _side && height > LeastHeight)
        {
            height = Math.Max(LeastHeight, (int)((double)height * _side / picture.Width) - 1);
            picture.Dispose();
            picture = Draw(height, out pixelsPerMetre);
        }

        _pictures.Add((picture, pixelsPerMetre));

        PixelBuffer Draw(int at, out double scale) =>
            ModelSheet.Draw(model, s_turns, at, FigureColours.Has(model), out scale, cancellationToken);
    }

    /// <summary>Writes the picture, and a further one for what does not fit.</summary>
    public void Write(OutputFiles files, CancellationToken cancellationToken)
    {
        // The largest figure sets the scale, for the others can only be made smaller.
        double scale = _pictures.Min(one => one.PixelsPerMetre);
        for (int i = 0; i < _pictures.Count; i++)
        {
            (PixelBuffer picture, double own) = _pictures[i];
            // One that is tiny beside the others stays large enough to be seen.
            double share = Math.Max(scale / own, (double)LeastHeight / picture.Height);
            if (share >= 1)
                continue;
            var size = new SizeI(Math.Max(1, (int)(picture.Width * share)), Math.Max(1, (int)(picture.Height * share)));
            _pictures[i] = (Resampler.Resize(picture, size, null, cancellationToken), scale);
            picture.Dispose();
        }

        IReadOnlyList<PictureSheet> sheets = PictureSheet.Place([
            .. _pictures.Select(one => new SizeI(one.Picture.Width, one.Picture.Height)),
        ]);
        for (int i = 0; i < sheets.Count; i++)
        {
            using PictureSheet sheet = sheets[i];
            for (int number = sheet.First; number < sheet.First + sheet.Cells.Count; number++)
                sheet.Show(number, _pictures[number - 1].Picture);
            string further = (i + 1).ToString(CultureInfo.InvariantCulture);
            files.WritePicture(
                i == 0 ? "sheet" : $"sheet.{further}",
                i == 0 ? FileName : OutputFiles.PathOf(FileName, further),
                sheet.Picture,
                cancellationToken
            );
        }
    }

    public void Dispose()
    {
        foreach ((PixelBuffer picture, _) in _pictures)
            picture.Dispose();
        _pictures.Clear();
    }

    /// <summary>The side of the squares of which so many go on a sheet, with a little between them.</summary>
    private static int SideOf(int count)
    {
        int columns = (int)Math.Ceiling(Math.Sqrt(count));
        return Math.Min(ModelSheet.UsualHeight, ((PictureSheet.MostSide + PictureSheet.Gap) / columns) - PictureSheet.Gap);
    }
}
