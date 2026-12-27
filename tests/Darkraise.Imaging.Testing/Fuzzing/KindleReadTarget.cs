using System.Xml;
using Darkraise.Documents;
using Darkraise.Documents.Kindle;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>kindle-read</c> target: the input is a Kindle book. Its documents are well formed and the same when they are read
/// again, its files can be read or are refused, and its table of contents leads to documents it has.
/// </summary>
public static class KindleReadTarget
{
    /// <summary>A larger file returns before the reader.</summary>
    public const int MaxFileBytes = 65_536;

    private const int MaxBytes = 1 << 20;
    private const int MaxRead = 40;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "kindle-read",
            ["Darkraise.Documents.Kindle"],
            [
                "src/Darkraise/Documents/Kindle",
                "tests/Darkraise.Imaging.Testing/Fuzzing/KindleReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1 << 23, IdentifyBudget: 1 << 28, BufferBudget: 1 << 28, HeapCeiling: 1 << 28),
            "kindle-read.dict",
            false,
            Run,
            error => error is FileFormatException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        using KindleBook book = KindleBook.Open(ByteSource.FromMemory(input), new KindleOptions(MaxBytes, MaxBytes));
        context.MarkIdentifyDone();
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (BookResource resource in book.Resources)
        {
            if (!paths.Add(resource.Path))
                throw new InvalidOperationException($"The book has \"{resource.Path}\" twice.");
        }

        if (book.CoverPath is { } cover && !paths.Contains(cover))
            throw new InvalidOperationException("The cover is no file of the book.");
        CheckNavigation(book.Navigation, paths);
        foreach (BookSection section in book.Sections.Take(MaxRead))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            byte[] page = book.ReadResource(section.Path);
            CheckWellFormed(page);
            if (!page.AsSpan().SequenceEqual(book.ReadResource(section.Path)))
                throw new InvalidOperationException($"\"{section.Path}\" has other bytes when it is read again.");
        }

        foreach (BookResource resource in book.Resources.Skip(book.Sections.Count).Take(MaxRead))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            try
            {
                book.ReadResource(resource.Path);
            }
            catch (FileFormatException)
            {
                // A damaged font spoils nothing else.
            }
        }
    }

    private static void CheckNavigation(IReadOnlyList<BookNavigationItem> items, HashSet<string> paths)
    {
        foreach (BookNavigationItem item in items)
        {
            if (item.Path is { } path && !paths.Contains(path))
                throw new InvalidOperationException($"The contents lead to \"{path}\", which is not there.");
            CheckNavigation(item.Children, paths);
        }
    }

    private static void CheckWellFormed(byte[] page)
    {
        try
        {
            using var reader = XmlReader.Create(
                new MemoryStream(page),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null }
            );
            while (reader.Read()) { }
        }
        catch (XmlException error)
        {
            throw new InvalidOperationException($"A document is not well formed: {error.Message}", error);
        }
    }
}
