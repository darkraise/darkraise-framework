using System.Text;
using Darkraise.Documents.Rendering;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Writing;
using Darkraise.Text.Unicode;

namespace Darkraise.Documents.Conversion;

/// <summary>Makes a PDF file of a book: its pages with text that can be found, its links and its table of contents.</summary>
public static class BookPdf
{
    // CSS counts 96 pixels to the inch, PDF 72 points.
    private const double Points = 72 / 96.0;

    // Pictures that are made for the page, as SVG drawings, have 300 pixels to the inch.
    private const double PictureScale = 300 / 96.0;
    private const int MaxDepth = 32;
    private const int MaxBookmarks = 20_000;

    /// <summary>Writes a book as a PDF file.</summary>
    /// <param name="book">The book, of any format.</param>
    /// <param name="output">Where the file is written; it stays open.</param>
    /// <param name="options">How the pages look; null for the defaults.</param>
    /// <param name="progress">Told after each section how much of the book is written, from 0 to 1.</param>
    /// <param name="cancellationToken">Stops the work; what was written is then no PDF file.</param>
    /// <returns>How many pages the file has, and which sections of the book are not whole in it.</returns>
    /// <exception cref="FileFormatException">A section of the book is missing or damaged.</exception>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="InvalidOperationException">There is no font to set text in.</exception>
    public static BookPdfResult Write(
        IBook book,
        Stream output,
        BookPageOptions? options = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentNullException.ThrowIfNull(output);
        if (book.Sections.Count == 0)
            throw new MalformedFileException("The book has no sections.");
        var renderer = new BookRenderer(book, options);
        BookMetadata about = book.Metadata;
        using var writer = new PdfWriter(
            output,
            new PdfWriterOptions
            {
                Title = about.Title,
                Author =
                    about.Contributors.Count > 0
                        ? string.Join(
                            ", ",
                            about.Contributors.Where(one => one.Role is null or BookContributor.Author).Select(one => one.Name)
                        )
                        : null,
                Subject = about.Description,
                Keywords = about.Subjects.Count > 0 ? string.Join(", ", about.Subjects) : null,
                Language = about.Languages.Count > 0 ? about.Languages[0] : null,
            },
            cancellationToken
        );
        var pictures = new PdfPictures(writer, renderer.JpegAt);
        var places = new Dictionary<(string Path, string? Fragment), (int Page, double? Top)>();
        var incomplete = new List<string>();
        long lean = 0;
        for (int section = 0; section < renderer.SectionCount; section++)
        {
            string path = book.Sections[section].Path;
            int first = writer.PageCount;
            using BookPages pages = renderer.Open(section, startsVerso: first % 2 == 1, cancellationToken);
            places.TryAdd((path, null), (first, null));
            foreach ((string name, (int page, double? top)) in pages.Anchors)
                places.TryAdd((path, name), (first + page, top * Points));
            for (int page = 0; page < pages.Count; page++)
            {
                (double width, double height) = pages.GetSize(page);
                using PdfPageWriter sheet = writer.AddPage(width * Points, height * Points);
                sheet.Save();
                sheet.Transform(Matrix3x2D.Scale(Points, Points));
                pages.Draw(page, new PdfSurface(sheet, pictures, cancellationToken), PictureScale);
                foreach (BookLink link in pages.GetLinks(page))
                    if (link.Address is { } address)
                        sheet.AddLink(link.Area, address);
                    else
                        sheet.AddLink(link.Area, () => PlaceOf(link.Path!, link.Fragment));
                sheet.Restore();
            }

            if (book.IsRightToLeft)
                lean += pages.TextRuns.Sum(LeanOf);
            if (!pages.IsComplete)
                incomplete.Add(path);
            progress?.Report((section + 1.0) / renderer.SectionCount);
        }

        int left = MaxBookmarks;
        foreach (PdfBookmark bookmark in BookmarksOf(book.Navigation, 0))
            writer.Bookmarks.Add(bookmark);
        // Readers of a file that says so take its lines for ones from right to left too, which would put those of a Japanese
        // book or of an English one in a wrong order.
        writer.IsRightToLeft = book.IsRightToLeft && lean >= 0;
        int count = writer.PageCount;
        writer.Finish();
        return new BookPdfResult(count, incomplete);

        (int, double?)? PlaceOf(string path, string? fragment) =>
            places.TryGetValue((path, fragment), out (int, double?) place) || places.TryGetValue((path, null), out place)
                ? place
                : null;

        // An entry without a place of its own leads to where its first part does.
        List<PdfBookmark> BookmarksOf(IReadOnlyList<BookNavigationItem> items, int depth)
        {
            var bookmarks = new List<PdfBookmark>();
            foreach (BookNavigationItem item in items)
            {
                if (--left < 0)
                    break;
                List<PdfBookmark> parts = depth < MaxDepth ? BookmarksOf(item.Children, depth + 1) : [];
                (int Page, double? Top)? place = item.Path is { } path ? PlaceOf(path, item.Fragment) : null;
                if (place is null && parts.Count > 0)
                    place = (parts[0].PageIndex, parts[0].Top);
                if (place is { } at)
                    bookmarks.Add(new PdfBookmark(item.Title, at.Page, at.Top) { Items = parts, IsOpen = depth == 0 });
            }

            return bookmarks;
        }
    }

    // How many more letters a text has that run to the left than ones that run to the right.
    private static long LeanOf(string text)
    {
        long lean = 0;
        foreach (Rune letter in text.EnumerateRunes())
            lean += UnicodeProperties.GetBidiClass(letter.Value) switch
            {
                BidiClass.R or BidiClass.AL => 1,
                BidiClass.L => -1,
                _ => 0,
            };
        return lean;
    }
}

/// <summary>What <see cref="BookPdf.Write"/> made.</summary>
/// <param name="PageCount">How many pages the file has.</param>
/// <param name="IncompleteSections">
/// The paths of the sections that passed a limit or took too long, of which something is not in the file.
/// </param>
public sealed record BookPdfResult(int PageCount, IReadOnlyList<string> IncompleteSections);
