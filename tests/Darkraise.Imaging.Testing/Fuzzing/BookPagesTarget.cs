using Darkraise.Documents;
using Darkraise.Documents.Conversion;
using Darkraise.Documents.Rendering;
using Darkraise.Pdf;
using Darkraise.Text.FontCollections;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>book-pages</c> target: the input is an XHTML page of a book with its own style sheets. It is laid out on small pages,
/// once by the book's own <c>@page</c> rules. The first and the last page are drawn, and the book is written as a PDF file, which has as
/// many pages as were said. The pages of a book with <c>dir="rtl"</c> follow each other from right to left.
/// </summary>
public static class BookPagesTarget
{
    /// <summary>A larger file returns before the reader.</summary>
    public const int MaxFileBytes = 8_192;

    // Pages of 200 by 140 units have five lines each.
    private const double Width = 200;
    private const double Height = 140;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "book-pages",
            ["Darkraise.Documents.Rendering", "Darkraise.Documents.Conversion", "Darkraise.Layout", "Darkraise.Text.Hyphenation"],
            [
                "src/Darkraise/Documents/Rendering",
                "src/Darkraise/Documents/Conversion",
                "src/Darkraise/Documents/LooseXml.cs",
                "src/Darkraise/Documents/XmlText.cs",
                "src/Darkraise/Layout/Paging",
                "src/Darkraise/Text/Hyphenation",
                "src/Darkraise/Web/WebPage.Paging.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/BookPagesTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1 << 23, IdentifyBudget: 1 << 25, BufferBudget: 1 << 27, HeapCeiling: 1 << 29),
            "book-pages.dict",
            false,
            Run,
            error => error is FileFormatException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is 0 or > MaxFileBytes)
            return;
        context.MarkIdentifyDone();
        using var book = new PageBook(input.ToArray());
        var options = new BookPageOptions
        {
            Width = Width,
            Height = Height,
            Margin = 20,
            Fonts = Shared.Fonts,
        };
        using (BookPages pages = new BookRenderer(book, options with { UsesPageRules = true }).Open(0, context.CancellationToken))
        {
            for (int page = 0; page < pages.Count; page += Math.Max(1, pages.Count - 1))
            {
                (double width, double height) = pages.GetSize(page);
                using Imaging.Pixels.PixelBuffer picture = pages.Render(page, Math.Min(1, 300 / Math.Max(width, height)));
                foreach (BookLink link in pages.GetLinks(page))
                    if (!double.IsFinite(link.Area.X + link.Area.Y + link.Area.Width + link.Area.Height))
                        throw new InvalidOperationException("A link is nowhere.");
            }
        }

        using var file = new MemoryStream();
        BookPdfResult result = BookPdf.Write(book, file, options, cancellationToken: context.CancellationToken);
        using PdfDocument pdf = PdfDocument.Open(file.ToArray(), cancellationToken: context.CancellationToken);
        if (pdf.Pages.Count != result.PageCount)
            throw new InvalidOperationException($"The file has {pdf.Pages.Count} pages in place of {result.PageCount}.");
    }

    // Made with the first run, not by a static field of the target, which would run before SharpFuzz has its memory.
    private static class Shared
    {
        internal static readonly FontCollection Fonts = new FontCollectionBuilder().Add(ReadFont()).Build();

        private static byte[] ReadFont()
        {
            using Stream stream = typeof(BookPagesTarget).Assembly.GetManifestResourceStream("svg-draw.ttf")!;
            byte[] font = new byte[stream.Length];
            stream.ReadExactly(font);
            return font;
        }
    }

    private sealed class PageBook(byte[] page) : IBook
    {
        private const string Path = "page.xhtml";

        private static ReadOnlySpan<byte> Picture =>
            "<svg xmlns='http://www.w3.org/2000/svg' width='30' height='20'><rect width='20' height='10' fill='red'/></svg>"u8;

        public BookMetadata Metadata { get; } = new() { Title = "Page", Languages = ["en"] };

        public IReadOnlyList<BookSection> Sections { get; } = [new(Path, "application/xhtml+xml")];

        public IReadOnlyList<BookResource> Resources { get; } =
        [new(Path, "application/xhtml+xml"), new("p.svg", "image/svg+xml")];

        public IReadOnlyList<BookNavigationItem> Navigation { get; } = [new("Top", Path, "top", [])];

        public string? CoverPath => null;

        public bool IsRightToLeft { get; } = page.AsSpan().IndexOf("dir=\"rtl\""u8) >= 0;

        public byte[] ReadResource(string path) => path == Path ? page : Picture.ToArray();

        public void Dispose() => GC.SuppressFinalize(this);
    }
}
