using System.Text;
using System.Xml.Linq;
using Darkraise.Documents.Djvu;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

/// <summary>
/// The <c>djvu-read</c> target: the input is a DjVu document in one file. Its pages have the size they say and look the same
/// when they are drawn again, the pieces of their text lie in it, and links and contents lead to pages it has.
/// </summary>
public static class DjvuReadTarget
{
    /// <summary>A larger file returns before the reader.</summary>
    public const int MaxFileBytes = 65_536;

    private const int MaxPages = 6;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "djvu-read",
            ["Darkraise.Documents.Djvu"],
            [
                "src/Darkraise/Documents/Djvu",
                "tests/Darkraise.Imaging.Testing/Fuzzing/DjvuReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1 << 23, IdentifyBudget: 1 << 28, BufferBudget: 1 << 28, HeapCeiling: 1 << 28),
            "djvu-read.dict",
            false,
            Run,
            error => error is FileFormatException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        var options = new DjvuOptions { MaxPixels = 1 << 18, MaxPartBytes = 1 << 20 };
        using DjvuDocument document = DjvuDocument.Open(ByteSource.FromMemory(input), options);
        context.MarkIdentifyDone();
        Try(() => CheckOutline(document.GetOutline(), document.Pages.Count));
        foreach (DjvuPage page in document.Pages.Take(MaxPages))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            Try(() =>
            {
                foreach (DjvuLink link in page.GetLinks())
                    CheckPage(link.PageIndex, document.Pages.Count);
            });
            Try(() =>
            {
                DjvuPageText text = page.GetText();
                if (text.Root is { } root)
                    CheckZone(text, root);
            });
            Try(() => Draw(page, context.CancellationToken));
        }

        Try(() => CheckBook(new DjvuBook(document), document, context.CancellationToken));
    }

    // What is damaged in one place spoils nothing else.
    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (FileFormatException) { }
    }

    private static void Draw(DjvuPage page, CancellationToken cancellationToken)
    {
        using PixelBuffer picture = page.Render(null, cancellationToken);
        if (picture.Width != page.Width || picture.Height != page.Height)
            throw new InvalidOperationException("A page has another size than it says.");
        using PixelBuffer again = page.Render(null, cancellationToken);
        for (int y = 0; y < picture.Height; y++)
        {
            if (!picture.GetRow(0, y).SequenceEqual(again.GetRow(0, y)))
                throw new InvalidOperationException("A page looks different when it is drawn again.");
        }

        using PixelBuffer small = page.Render(new DjvuRenderOptions { Scale = 0.3 }, cancellationToken);
    }

    // Each page is a document that parses, with no more letters than its text has.
    private static void CheckBook(DjvuBook book, DjvuDocument document, CancellationToken cancellationToken)
    {
        for (int i = 0; i < Math.Min(MaxPages, document.Pages.Count); i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int index = i;
            Try(() =>
            {
                string html = Encoding.UTF8.GetString(book.ReadResource(book.Sections[index].Path));
                XElement body = XDocument.Parse(html).Root!.Elements().Last();
                if (body.Value.Length > document.Pages[index].GetText().Text.Length)
                    throw new InvalidOperationException("A page of the book has more text than that of the document.");
            });
        }
    }

    private static void CheckZone(DjvuPageText text, DjvuTextZone zone)
    {
        text.GetText(zone);
        foreach (DjvuTextZone child in zone.Children)
            CheckZone(text, child);
    }

    private static void CheckOutline(IReadOnlyList<DjvuOutlineItem> items, int pages)
    {
        foreach (DjvuOutlineItem item in items)
        {
            CheckPage(item.PageIndex, pages);
            CheckOutline(item.Children, pages);
        }
    }

    private static void CheckPage(int? index, int pages)
    {
        if (index < 0 || index >= pages)
            throw new InvalidOperationException("A link leads to a page that is not there.");
    }
}
