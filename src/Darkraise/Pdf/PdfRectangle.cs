using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf;

/// <summary>A rectangle of a page in points, a 72nd of an inch, whose vertical axis goes up.</summary>
/// <param name="Left">Its left side.</param>
/// <param name="Bottom">Its lower side.</param>
/// <param name="Right">Its right side, not less than <paramref name="Left"/>.</param>
/// <param name="Top">Its upper side, not less than <paramref name="Bottom"/>.</param>
public readonly record struct PdfRectangle(double Left, double Bottom, double Right, double Top)
{
    /// <summary>How wide it is.</summary>
    public double Width => Right - Left;

    /// <summary>How high it is.</summary>
    public double Height => Top - Bottom;

    /// <summary>Whether nothing lies in it.</summary>
    public bool IsEmpty => !(Width > 0 && Height > 0);

    internal PdfRectangle Intersect(PdfRectangle other) =>
        new(Math.Max(Left, other.Left), Math.Max(Bottom, other.Bottom), Math.Min(Right, other.Right), Math.Min(Top, other.Top));

    /// <summary>The box around those that are not empty, or else around all.</summary>
    internal static PdfRectangle Union(IEnumerable<PdfRectangle> rectangles)
    {
        PdfRectangle? around = null;
        foreach (PdfRectangle next in rectangles)
        {
            if (around is not { } before || (before.IsEmpty && !next.IsEmpty))
                around = next;
            else if (!next.IsEmpty || before.IsEmpty)
                around = new PdfRectangle(
                    Math.Min(before.Left, next.Left),
                    Math.Min(before.Bottom, next.Bottom),
                    Math.Max(before.Right, next.Right),
                    Math.Max(before.Top, next.Top)
                );
        }

        return around ?? default;
    }

    // Any two opposite corners.
    internal static PdfRectangle? Read(PdfArray? array)
    {
        if (array is not { Count: >= 4 })
            return null;
        double x0 = Get(0),
            y0 = Get(1),
            x1 = Get(2),
            y1 = Get(3);
        return new PdfRectangle(Math.Min(x0, x1), Math.Min(y0, y1), Math.Max(x0, x1), Math.Max(y0, y1));

        double Get(int index) => (array[index] as PdfNumber)?.Value ?? 0;
    }
}
