using System.Security.Cryptography;
using System.Text;
using Darkraise.Documents;
using Darkraise.Documents.Conversion;
using Darkraise.Documents.Djvu;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Documents.FictionBook;
using Darkraise.Documents.Kindle;
using Darkraise.Documents.Markdown;
using Darkraise.Documents.Office;
using Darkraise.Documents.Office.Presentation;
using Darkraise.Documents.Office.Spreadsheet;
using Darkraise.Documents.Office.Word;
using Darkraise.Documents.Rendering;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Pdf;
using Darkraise.Text.FontCollections;
using Darkraise.Text.Hyphenation;

namespace Darkraise.AotTests.Modules;

internal static class DocumentsChecks
{
    private const string Book = """
        <FictionBook xmlns="http://www.gribuser.ru/xml/fictionbook/2.0" xmlns:l="http://www.w3.org/1999/xlink"><description>
        <title-info><genre>sf</genre><author><nickname>A</nickname></author><book-title>Native</book-title><lang>en</lang></title-info>
        <document-info><author><nickname>A</nickname></author><date>2026</date><id>1</id><version>1.0</version></document-info>
        </description><body><section><title><p>One</p></title><p>Text<a l:href="#n" type="note">1</a></p></section></body>
        <body name="notes"><section id="n"><p>Note</p></section></body></FictionBook>
        """;

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Documents", "A FictionBook becomes a valid EPUB and comes back", Convert));
        checks.Add(new("Documents", "Text for Palm devices is read", ReadPalmText));
        checks.Add(new("Documents", "A DjVu page is drawn", DrawDjvuPage));
        checks.Add(new("Documents", "Markdown becomes harmless HTML", WriteMarkdown));
        checks.Add(new("Documents", "Office files are written and read", WriteOfficeFiles));
        checks.Add(new("Layout/Paging", "A book is laid out on pages and becomes a PDF file", LayOutPages));
        checks.Add(new("Text/Hyphenation", "A word is parted by the patterns in the library", PartWords));
    }

    private static void LayOutPages(CheckContext context)
    {
        using FictionBookFile book = FictionBookFile.Read(Encoding.UTF8.GetBytes(Book));
        var options = new BookPageOptions
        {
            Width = 200,
            Height = 140,
            Margin = 20,
            Css = "p { line-height: 60px; margin: 0; orphans: 1; widows: 1 }",
            Fonts = new FontCollectionBuilder().Add(FontSamples.TrueType).Build(),
        };
        using BookPages pages = new BookRenderer(book, options).Open(0);
        context.Require(pages.Count > 1, $"the section has {pages.Count} pages");
        using PixelBuffer picture = pages.Render(0);
        context.Require(picture.Width == 200 && picture.Height == 140, $"the page has {picture.Width}x{picture.Height} pixels");

        using var file = new MemoryStream();
        BookPdfResult written = BookPdf.Write(book, file, options);
        using PdfDocument pdf = PdfDocument.Open(file.ToArray());
        context.Require(pdf.Pages.Count == written.PageCount, $"the file has {pdf.Pages.Count} pages of {written.PageCount}");
    }

    private static void PartWords(CheckContext context)
    {
        string? parted = Hyphenator.For("en-US")?.Hyphenate("hyphenation").Replace(Hyphenator.SoftHyphen, '-');
        context.Require(parted == "hy-phen-ation", $"the word is '{parted}'");
    }

    private static void WriteOfficeFiles(CheckContext context)
    {
        using var document = new WordDocument { Properties = new OfficeProperties { Title = "Native" } };
        document.Blocks.Add(new WordParagraph("One") { HeadingLevel = 1 });
        using var file = new MemoryStream();
        document.Save(file);
        using WordDocument words = WordDocument.Open(ByteSource.FromMemory(file.ToArray()));
        context.Require(words.Properties.Title == "Native", $"the title is '{words.Properties.Title}'");
        context.Require(words.ToHtml() == "<h1>One</h1>\n", $"the page is '{words.ToHtml()}'");

        using var workbook = new Workbook();
        Worksheet sheet = workbook.AddSheet("A");
        sheet["B2"].Value = 1234.5;
        sheet["B2"].Format = "#,##0.00";
        file.SetLength(0);
        workbook.Save(file);
        using Workbook cells = Workbook.Open(ByteSource.FromMemory(file.ToArray()));
        context.Require(cells.Sheets[0].GetText().Trim() == "1,234.50", $"the sheet is '{cells.Sheets[0].GetText()}'");

        using var show = new SlideShow();
        var slide = new Slide();
        slide.Shapes.Add(new SlideText("Two", SlideTextKind.Title, default));
        show.Slides.Add(slide);
        file.SetLength(0);
        show.Save(file);
        using SlideShow slides = SlideShow.Open(ByteSource.FromMemory(file.ToArray()));
        context.Require(slides.Slides[0].Title == "Two", $"the title is '{slides.Slides[0].Title}'");
    }

    private static void WriteMarkdown(CheckContext context)
    {
        string html = MarkdownDocument.Parse("# A &copy;\n\n- [x] *b* <i onclick=x()>c</i>\n\n|d|\n|-|\n").ToHtml();
        const string Expected =
            "<h1>A ©</h1>\n<ul>\n<li><input type=\"checkbox\" checked=\"\" disabled=\"\" /> <em>b</em> <i>c</i></li>\n</ul>\n"
            + "<table>\n<thead>\n<tr>\n<th>d</th>\n</tr>\n</thead>\n</table>\n";
        context.Require(html == Expected, $"the page is '{html}'");
    }

    private static void ReadPalmText(CheckContext context)
    {
        byte[] text = "A line & another."u8.ToArray();
        byte[] file = new byte[78 + 16 + 2 + 16 + text.Length];
        "Palm"u8.CopyTo(file);
        "TEXtREAd"u8.CopyTo(file.AsSpan(60));
        file[77] = 2;
        file[81] = 96;
        file[89] = 112;
        file[97] = 1;
        file[103] = (byte)text.Length;
        file[105] = 1;
        file[106] = 16;
        text.CopyTo(file, 112);

        using KindleBook book = KindleBook.Open(ByteSource.FromMemory(file));
        string page = Encoding.UTF8.GetString(book.ReadResource(book.Sections[0].Path));
        context.Require(page.Contains("<p>A line &amp; another.</p>", StringComparison.Ordinal), $"the page is '{page}'");
    }

    // photo-17x31.djvu of the fuzz target djvu-read.
    private const string Page =
        "QVQmVEZPUk0AAAC2REpWVUlORk8AAAAKABEAHxgAZAAWAUJHNDQAAAAqAEoBAgARAB+K8+6uUP5EuulfQ/3AYRAD1YnYTUuBjAXj"
        + "/Ca6qj7+t2KnQkc0NAAAABQBD/7d+bDwbrlfnM7bqHBaCT10q0JHNDQAAABKAgpBNci7hrGfORB6Vv86S2MP87EPIiN7jvGJ9iMY"
        + "XMJm04PldFrERBBDi4MLnOyWP8hBPRewgrbimGxK6/89oE1oJsTJzU8hVr8=";

    private static void DrawDjvuPage(CheckContext context)
    {
        using DjvuDocument document = DjvuDocument.Open(ByteSource.FromMemory(System.Convert.FromBase64String(Page)));
        using PixelBuffer picture = document.Pages[0].Render();
        context.Require(picture.Width == 17 && picture.Height == 31, $"the page has {picture.Width}x{picture.Height} pixels");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int y = 0; y < picture.Height; y++)
            hash.AppendData(picture.GetRow(0, y));
        string found = System.Convert.ToHexStringLower(hash.GetHashAndReset());
        context.Require(
            found == "9cf11215c05369f7fc0d57d83179e46cbdf6cc45d1aee5832cc7df9c78cfb11b",
            $"the hash of the page is {found}"
        );

        using var book = new DjvuBook(document);
        using var file = new MemoryStream();
        EpubWriter.Write(book, file);
        EpubValidationReport report = EpubValidator.Validate(new MemoryStream(file.ToArray()));
        context.Require(report.IsValid, $"the EPUB of the page has faults: {string.Join("; ", report.Findings)}");
    }

    private static void Convert(CheckContext context)
    {
        using FictionBookFile book = FictionBookFile.Read(Encoding.UTF8.GetBytes(Book));
        var file = new MemoryStream();
        EpubWriter.Write(book, file);
        EpubValidationReport report = EpubValidator.Validate(new MemoryStream(file.ToArray()));
        context.Require(report.IsValid, $"the EPUB has faults: {string.Join("; ", report.Findings)}");

        using EpubPackage epub = EpubPackage.Open(new MemoryStream(file.ToArray()), false);
        using FictionBookFile again = FictionBookFile.From(epub);
        context.Require(again.Metadata.Title == "Native", $"the title is '{again.Metadata.Title}'");
        BookSection[] notes = [.. again.Sections.Where(section => !section.IsLinear)];
        context.Require(notes.Length == 1, $"{notes.Length} documents of notes, expected 1");
    }
}
