using Darkraise.Imaging.Primitives;
using Darkraise.Ocr;
using Darkraise.Pdf.Writing;

namespace Darkraise.Pdf.Ocr;

/// <summary>Makes scanned pages searchable: puts the text that was recognised in their pictures over these, where it is not seen.</summary>
public static class PdfScans
{
    private const double PointsPerInch = 72;

    /// <summary>Adds a page that shows a picture, with the text that was recognised in it.</summary>
    /// <param name="writer">The file.</param>
    /// <param name="picture">The picture, which the file holds already.</param>
    /// <param name="text">What <see cref="TextRecognizer"/> read in it.</param>
    /// <param name="dotsPerInch">How many pixels of the picture are an inch on the page.</param>
    /// <returns>The page, to draw more on.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dotsPerInch"/> is not a positive finite number.</exception>
    public static PdfPageWriter AddScan(this PdfWriter writer, PdfPicture picture, RecognizedPage text, double dotsPerInch = 300)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(text);
        if (!(dotsPerInch > 0 && double.IsFinite(dotsPerInch)))
            throw new ArgumentOutOfRangeException(nameof(dotsPerInch), dotsPerInch, "The dots per inch are a positive number.");
        double scale = PointsPerInch / dotsPerInch;
        var place = new RectD(0, 0, picture.Width * scale, picture.Height * scale);
        PdfPageWriter page = writer.AddPage(place.Width, place.Height);
        page.DrawPicture(picture, place);
        page.AddHiddenText(text, picture.Width, picture.Height, place);
        return page;
    }

    /// <summary>Puts recognised text over a page that shows its picture already, as one of <see cref="PdfWriter.DrawOn"/>.</summary>
    /// <param name="page">The page.</param>
    /// <param name="text">What <see cref="TextRecognizer"/> read in the picture.</param>
    /// <param name="pictureWidth">How many pixels the picture was wide.</param>
    /// <param name="pictureHeight">How many pixels the picture was high.</param>
    /// <param name="place">Where the picture is on the page.</param>
    /// <exception cref="ArgumentException">The picture or its place is empty.</exception>
    public static void AddHiddenText(
        this PdfPageWriter page,
        RecognizedPage text,
        int pictureWidth,
        int pictureHeight,
        RectD place
    )
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pictureWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pictureHeight);
        if (!(place is { Width: > 0, Height: > 0 } && double.IsFinite(place.X + place.Y + place.Width + place.Height)))
            throw new ArgumentException("The place of the picture is not empty.", nameof(place));
        page.Save();
        page.Transform(new Matrix3x2D(place.Width / pictureWidth, 0, 0, place.Height / pictureHeight, place.X, place.Y));
        foreach (RecognizedLine line in text.Blocks.SelectMany(block => block.Lines))
            AddLine(page, line, text.Rotation);
        page.Restore();
    }

    // Turns the page about the middle of the line, so that the line is level, and gives each word the height of the line.
    private static void AddLine(PdfPageWriter page, RecognizedLine line, double rotation)
    {
        // Programs that take the text out put level lines together better than others, and none sees so small an angle.
        const double Level = 2;
        double turn = 90 * Math.Round(rotation / 90);
        bool isLevel = Math.Abs(rotation - turn) < Level;
        if (!isLevel)
            turn = rotation;
        double height = Straighten(line.Bounds, rotation).Height;
        var middle = new PointD(line.Bounds.X + line.Bounds.Width / 2, line.Bounds.Y + line.Bounds.Height / 2);
        (double sine, double cosine) = Math.SinCos(turn * Math.PI / 180);
        page.Save();
        page.Transform(new Matrix3x2D(cosine, -sine, sine, cosine, middle.X, middle.Y));
        List<Part> parts = FindParts(line, rotation, middle, turn, height);
        if (isLevel && turn == 0)
        {
            foreach (Part part in parts)
                page.AddHiddenText(part.Text, new RectD(part.Left, part.Middle - height / 2, part.Right - part.Left, height));
        }
        else
        {
            page.AddHiddenText(
                [.. parts.OrderBy(part => part.Left).Select(part => (part.Text, part.Left, part.Right - part.Left))],
                -height / 2,
                height
            );
        }

        page.Restore();
    }

    /// <summary>A word or a space on a level line.</summary>
    private readonly record struct Part(string Text, double Left, double Right, double Middle);

    private static List<Part> FindParts(RecognizedLine line, double rotation, PointD middle, double turn, double height)
    {
        const double LeastSpace = 0.05;
        (double sine, double cosine) = Math.SinCos(turn * Math.PI / 180);
        double slope = Math.Tan((rotation - turn) * Math.PI / 180);
        var parts = new List<Part>();
        foreach (RecognizedWord word in line.Words)
        {
            double width = Straighten(word.Bounds, rotation).Width,
                x = word.Bounds.X + word.Bounds.Width / 2 - middle.X,
                y = word.Bounds.Y + word.Bounds.Height / 2 - middle.Y,
                center = cosine * x + sine * y;
            var own = new Part(word.Text, center - width / 2, center + width / 2, center * slope);
            if (parts.Count > 0)
            {
                // It is on the right of the word before, or on the left where the line is read from there.
                Part last = parts[^1];
                bool isOnRight = own.Left >= last.Left;
                (double start, double end) = isOnRight ? (last.Right, own.Left) : (own.Right, last.Left);
                if (word.IsAfterSpace)
                    parts.Add(new Part(" ", start, Math.Max(end, start + LeastSpace * height), (last.Middle + own.Middle) / 2));
                else if (end > start && end - start < height)
                {
                    // Where there is white between them, programs find a space.
                    double between = (start + end) / 2;
                    parts[^1] = isOnRight ? last with { Right = between } : last with { Left = between };
                    own = isOnRight ? own with { Left = between } : own with { Right = between };
                }
            }

            parts.Add(own);
        }

        return parts;
    }

    // The size of a rectangle that was turned, by that of the upright one around it.
    private static RectD Straighten(RectD around, double rotation)
    {
        const double Least = 1;
        double quarters = Math.Round(rotation / 90);
        (double sine, double cosine) = Math.SinCos(Math.Abs(rotation - 90 * quarters) * Math.PI / 180);
        (double width, double height) = quarters % 2 == 0 ? (around.Width, around.Height) : (around.Height, around.Width);
        // Has no answer at 45 degrees, which no page is turned by.
        double both = Math.Max(cosine * cosine - sine * sine, 0.1);
        return new RectD(
            0,
            0,
            Math.Max((width * cosine - height * sine) / both, Least),
            Math.Max((height * cosine - width * sine) / both, Least)
        );
    }
}
