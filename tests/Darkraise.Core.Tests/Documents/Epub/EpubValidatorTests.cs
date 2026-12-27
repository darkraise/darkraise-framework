using System.IO.Compression;
using System.Text;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Validation;

namespace Darkraise.Tests.Documents.Epub;

public sealed class EpubValidatorTests
{
    private const string Head =
        """<html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops"><head><title>T</title></head><body>""";

    [Fact]
    public void A_book_the_writer_made_breaks_no_rule()
    {
        var writer = new EpubWriter();
        writer.SetTitle("A book");
        writer.AddAuthor("Someone");
        writer.AddLanguage("en");
        writer.AddChapter("One", Head + "<p>One</p></body></html>");
        using var stream = new MemoryStream();
        writer.Write(stream);
        stream.Position = 0;

        EpubValidationReport report = EpubValidator.Validate(stream);

        Assert.Empty(report.Findings.Where(finding => finding.Severity > EpubSeverity.Usage));
        Assert.True(report.IsValid);
        Assert.True(report.IsComplete);
    }

    [Fact]
    public void A_finding_says_where_it_is()
    {
        EpubValidationReport report = EpubValidator.ValidateFile(
            "chapter.xhtml",
            Encoding.UTF8.GetBytes(Head + "\n  <p><div>x</div></p></body></html>"),
            isEpub2: false,
            isNavigation: false
        );

        EpubFinding finding = Assert.Single(report.Findings);
        Assert.Equal(
            ("RSC-005", EpubSeverity.Error, "chapter.xhtml", 2, 7),
            (finding.Id, finding.Severity, finding.Path, finding.Line, finding.Column)
        );
        Assert.False(report.IsValid);
    }

    [Fact]
    public void The_check_ends_at_the_most_findings()
    {
        byte[] page = Encoding.UTF8.GetBytes(
            Head + string.Concat(Enumerable.Repeat("<p><div>x</div></p>", 20)) + "</body></html>"
        );
        byte[] book = Replace(EpubPackageFixture.Create(), "OEBPS/chapter.xhtml", page);

        EpubValidationReport all = EpubValidator.Validate(new MemoryStream(book));
        EpubValidationReport some = EpubValidator.Validate(new MemoryStream(book), new EpubValidationOptions { MaxFindings = 5 });

        Assert.True(all.IsComplete);
        Assert.True(all.Findings.Count > 20);
        Assert.False(some.IsComplete);
        Assert.False(some.IsValid);
        Assert.Equal(all.Findings.Take(5), some.Findings);
    }

    [Fact]
    public void An_archive_over_a_limit_is_refused()
    {
        byte[] book = EpubPackageFixture.Create();
        EpubPackageOptions[] limits =
        [
            new(MaxEntries: 3),
            new(MaxEntryBytes: 256),
            new(MaxExpandedBytes: 512),
            new(MaxCompressionRatio: 1.01),
        ];

        foreach (EpubPackageOptions limit in limits)
        {
            EpubValidationReport report = EpubValidator.Validate(
                new MemoryStream(book),
                new EpubValidationOptions { Package = limit }
            );
            Assert.Contains(report.Findings, finding => finding is { Id: "PKG-008", Severity: EpubSeverity.Fatal });
        }
    }

    [Fact]
    public void Bytes_that_are_no_archive_are_a_finding_and_no_exception()
    {
        byte[] book = EpubPackageFixture.Create();
        byte[][] damaged =
        [
            [],
            [1, 2, 3],
            book[..(book.Length / 2)],
            book[..^10],
        ];

        Assert.All(damaged, bytes => Assert.False(EpubValidator.Validate(new MemoryStream(bytes)).IsValid));
    }

    [Fact]
    public void A_check_can_be_cancelled()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            EpubValidator.Validate(new MemoryStream(EpubPackageFixture.Create()), cancellationToken: source.Token)
        );
    }

    [Theory]
    [InlineData("""<head><base href="//"/><title>T</title></head><body><a href="x">x</a></body>""")]
    [InlineData("""<head><base href="ftp://["/><title>T</title></head><body><a href="x">x</a></body>""")]
    [InlineData("""<head><title>T</title></head><body><a href="a%EF%BF%BE.xhtml">x</a></body>""")]
    public void A_link_that_cannot_be_resolved_is_no_failure(string content)
    {
        byte[] page = Encoding.UTF8.GetBytes($"""<html xmlns="http://www.w3.org/1999/xhtml">{content}</html>""");
        byte[] book = Replace(EpubPackageFixture.Create(), "OEBPS/chapter.xhtml", page);

        Assert.True(EpubValidator.Validate(new MemoryStream(book)).IsComplete);
    }

    [Theory]
    [InlineData("elements in each other", "<div>", "</div>", 240, 200)]
    [InlineData("lists in each other", "<ol><li>", "</li></ol>", 120, 200)]
    [InlineData("tables in each other", "<table><tr><td headers=\"x\">", "</td></tr></table>", 80, 200)]
    [InlineData("many maps", "<map name=\"m\">", "</map>", 1, 40_000)]
    [InlineData("many navigations", "<nav epub:type=\"toc\"><ol><li><a href=\"#x\">a</a></li></ol>", "</nav>", 1, 10_000)]
    public void Many_elements_take_little_work(string kind, string open, string close, int depth, int count)
    {
        _ = kind;
        string one = string.Concat(Enumerable.Repeat(open, depth)) + string.Concat(Enumerable.Repeat(close, depth));
        byte[] page = Encoding.UTF8.GetBytes(Head + string.Concat(Enumerable.Repeat(one, count)) + "</body></html>");

        long before = GC.GetAllocatedBytesForCurrentThread();
        EpubValidator.ValidateFile("a.xhtml", page, isEpub2: false, isNavigation: true);

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 256L << 20);
    }

    [Fact]
    public void A_long_chain_and_a_long_circle_are_followed_once()
    {
        const int Count = 60_000;
        string chain = string.Concat(
            Enumerable.Range(0, Count).Select(i => $"""<meta id="m{i}" refines="#m{i + 1}" property="title-type">main</meta>""")
        );
        string items = string.Concat(
            Enumerable
                .Range(0, Count)
                .Select(i => $"""<item id="i{i}" href="f{i}" media-type="a/b" fallback="i{(i + 1) % Count}"/>""")
        );
        byte[] package = Encoding.UTF8.GetBytes(
            EpubPackageFixture
                .DefaultOpfXml.Replace("</metadata>", chain + "</metadata>")
                .Replace("</manifest>", items + "</manifest>")
        );

        EpubValidationReport report = EpubValidator.ValidateFile("a.opf", package, isEpub2: false, isNavigation: false);

        Assert.Single(report.Findings, finding => finding.Id == "OPF-045");
    }

    private static byte[] Replace(byte[] book, string name, byte[] content)
    {
        using var output = new MemoryStream();
        output.Write(book);
        using (var archive = new ZipArchive(output, ZipArchiveMode.Update, leaveOpen: true))
        {
            archive.GetEntry(name)!.Delete();
            EpubPackageFixture.Write(archive, name, content);
        }

        return output.ToArray();
    }
}
