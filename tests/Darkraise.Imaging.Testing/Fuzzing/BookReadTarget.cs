using System.Text;
using Darkraise.Documents;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Documents.FictionBook;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>book-read</c> target: the input is an EPUB, a FictionBook, packed or not, or one XHTML page, which is taken for a
/// book of its own. What is read is written as an EPUB and as a FictionBook. An EPUB made of a FictionBook or of a FictionBook
/// made here has no faults in its package and its text, and a FictionBook made here is well formed.
/// </summary>
public static class BookReadTarget
{
    /// <summary>A larger file returns before the reader.</summary>
    public const int MaxFileBytes = 65_536;

    private const int MaxBytes = 1 << 20;
    private const int MaxSections = 100;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "book-read",
            ["Darkraise.Documents"],
            [
                "src/Darkraise/Documents/BookMetadata.cs",
                "src/Darkraise/Documents/BookSection.cs",
                "src/Darkraise/Documents/IBook.cs",
                "src/Darkraise/Documents/LooseXml.cs",
                "src/Darkraise/Documents/XmlText.cs",
                "src/Darkraise/Documents/Epub",
                "src/Darkraise/Documents/FictionBook",
                "tests/Darkraise.Imaging.Testing/Fuzzing/BookReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1 << 23, IdentifyBudget: 1 << 25, BufferBudget: 1 << 27, HeapCeiling: 1 << 28),
            "book-read.dict",
            false,
            Run,
            error => error is FileFormatException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        byte[] bytes = input.ToArray();
        CancellationToken cancellationToken = context.CancellationToken;
        if (bytes.AsSpan().StartsWith("PK"u8))
        {
            var options = new EpubPackageOptions(100, MaxBytes, MaxBytes, 1000);
            EpubValidator.Validate(new MemoryStream(bytes), new EpubValidationOptions { Package = options }, cancellationToken);
            context.MarkIdentifyDone();
            using EpubPackage epub = EpubPackage.Open(new MemoryStream(bytes), false, options);
            CheckFictionBook(epub, cancellationToken);
            EpubWriter.Write(epub, new MemoryStream(), cancellationToken);
            return;
        }

        if (bytes.AsSpan().IndexOf("<html"u8) >= 0)
        {
            context.MarkIdentifyDone();
            using var page = new PageBook(bytes);
            CheckFictionBook(page, cancellationToken);
            EpubWriter.Write(page, new MemoryStream(), cancellationToken);
            return;
        }

        using FictionBookFile book = FictionBookFile.Read(bytes, new FictionBookOptions(MaxBytes), cancellationToken);
        context.MarkIdentifyDone();
        book.SetMetadata(book.Metadata with { Title = "New" });
        if (book.Metadata.Title != "New")
            throw new InvalidOperationException("The new title is not there.");
        CheckEpub(book, cancellationToken);
        CheckFictionBook(book, cancellationToken);
    }

    private static void CheckFictionBook(IBook book, CancellationToken cancellationToken)
    {
        if (book.Sections.Count > MaxSections)
            return;
        using FictionBookFile made = FictionBookFile.From(book, cancellationToken);
        using var saved = new MemoryStream();
        made.Save(saved);
        using FictionBookFile again = FictionBookFile.Read(saved.ToArray(), null, cancellationToken);
        if (again.IsRepaired)
            throw new InvalidOperationException("A book that was made is not well formed.");
        CheckEpub(again, cancellationToken);
    }

    private static void CheckEpub(FictionBookFile book, CancellationToken cancellationToken)
    {
        if (book.Sections.Count > MaxSections)
            return;
        using var file = new MemoryStream();
        EpubWriter.Write(book, file, cancellationToken);
        file.Position = 0;
        EpubValidationReport report = EpubValidator.Validate(file, null, cancellationToken);
        // The pictures are the book's own, and may be of a kind that an EPUB should not have.
        EpubFinding? fault = report.Findings.FirstOrDefault(finding =>
            finding.Severity is EpubSeverity.Error or EpubSeverity.Fatal
            && finding.Path?.StartsWith("EPUB/images/", StringComparison.Ordinal) != true
            && finding.Id != "RSC-032"
        );
        if (fault is not null)
            throw new InvalidOperationException($"The EPUB has a fault: {fault}");
    }

    private sealed class PageBook(byte[] page) : IBook
    {
        private const string Path = "page.xhtml";

        public BookMetadata Metadata { get; } = new() { Title = "Page" };

        public IReadOnlyList<BookSection> Sections { get; } = [new(Path, "application/xhtml+xml")];

        public IReadOnlyList<BookResource> Resources { get; } = [new(Path, "application/xhtml+xml"), new("p.png", "image/png")];

        public IReadOnlyList<BookNavigationItem> Navigation => [];

        public string? CoverPath => null;

        public byte[] ReadResource(string path) => path == Path ? page : [0x89, (byte)'P', (byte)'N', (byte)'G'];

        public void Dispose() => GC.SuppressFinalize(this);
    }
}
