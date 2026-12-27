using System.Globalization;
using Darkraise.Documents.Djvu.Coding;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Documents.Djvu.Content;

/// <summary>Reads the links in the notes of a page (DjVu 3 specification, 8.3.4).</summary>
internal static class LinkReader
{
    // How much the notes of a page may have together.
    private const int MaxNoteBytes = 1 << 24;

    internal static IReadOnlyList<DjvuLink> Read(DjvuPage page, DjvuDocument document)
    {
        var links = new List<DjvuLink>();
        var places = new PagePlaces(page.Info);
        long left = Math.Min(MaxNoteBytes, page.Options.MaxPartBytes);
        int expressions = 0;
        foreach (DjvuPart part in page.GetParts().Where(part => part.Name is "ANTa" or "ANTz"))
        {
            byte[] data = part.Name == "ANTz" ? BzzDecoder.Decode(part.Read(), left) : part.Read();
            left -= data.Length;
            if (left < 0)
                throw new ImageLimitExceededException("The notes on a page of the DjVu file are too long.");
            foreach (Expression note in Expression.Read(data, ref expressions))
            {
                if (note is not { Head: "maparea", Items: [_, var address, var description, { Head: { } shape } area, ..] })
                    continue;
                string target = (address.Head == "url" ? address.Items.ElementAtOrDefault(1) : address)?.Text ?? "";
                if (target.Length == 0 || ReadNumbers(area) is not { } numbers)
                    continue;
                if (Place(shape, numbers, places) is var (bounds, points))
                    links.Add(
                        new DjvuLink(target, document.FindPage(target, page.Index), description.Text ?? "", bounds, points)
                    );
            }
        }

        return links;
    }

    private static List<int>? ReadNumbers(Expression area)
    {
        var numbers = new List<int>();
        foreach (Expression item in area.Items.Skip(1))
        {
            if (!int.TryParse(item.Text, CultureInfo.InvariantCulture, out int number))
                return null;
            numbers.Add(number);
        }

        return numbers;
    }

    private static (RectI Bounds, IReadOnlyList<PointI> Points)? Place(string shape, List<int> numbers, PagePlaces places)
    {
        switch (shape)
        {
            case "rect" or "oval" or "text" when numbers.Count >= 4:
                return (places.Turn(numbers[0], numbers[1], numbers[2], numbers[3]), []);
            case "poly" or "line" when numbers.Count >= 4:
                var points = new List<PointI>();
                for (int i = 0; i + 1 < numbers.Count; i += 2)
                    points.Add(places.Turn(numbers[i], numbers[i + 1]));
                (int left, int top) = (points.Min(point => point.X), points.Min(point => point.Y));
                return (new RectI(left, top, points.Max(point => point.X) - left, points.Max(point => point.Y) - top), points);
            default:
                return null;
        }
    }
}
