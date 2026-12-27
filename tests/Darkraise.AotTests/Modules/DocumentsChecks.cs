using System.Text;
using Darkraise.Documents;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Documents.FictionBook;
using Darkraise.Documents.Kindle;
using Darkraise.IO;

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
