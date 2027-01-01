using Darkraise.Archives;
using Darkraise.Documents.Comics;
using Darkraise.Documents.Djvu;
using Darkraise.Documents.Epub;
using Darkraise.Documents.FictionBook;
using Darkraise.Documents.Kindle;
using Darkraise.Documents.Kindle.Kfx;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Documents;

/// <summary>Opens a book of any format.</summary>
public static class BookFile
{
    /// <summary>Opens a book by what is in its file; its name does not matter.</summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="cancellationToken">Ends the opening of any book but an EPUB, of which little is read before it is asked for.</param>
    /// <returns>
    /// An <see cref="EpubPackage"/>, a <see cref="FictionBookFile"/>, a <see cref="KindleBook"/>, a <see cref="DjvuBook"/> or, for
    /// any other archive with pictures, a <see cref="ComicBook"/>.
    /// </returns>
    /// <exception cref="FileFormatException">The file is no book that can be read, or it is protected.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static IBook Open(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return FindKind(path, cancellationToken) switch
        {
            Kind.Kindle => KindleBook.Open(path, cancellationToken: cancellationToken),
            Kind.Djvu => DjvuBook.Open(path, cancellationToken: cancellationToken),
            Kind.Epub => EpubPackage.Open(path),
            Kind.Comic => ComicBook.Open(path, cancellationToken: cancellationToken),
            _ => FictionBookFile.Read(path, cancellationToken: cancellationToken),
        };
    }

    private enum Kind
    {
        FictionBook,
        Epub,
        Kindle,
        Djvu,
        Comic,
    }

    private static Kind FindKind(string path, CancellationToken cancellationToken)
    {
        using IByteSource source = ByteSource.FromFile(path);
        Span<byte> buffer = stackalloc byte[68];
        ReadOnlySpan<byte> start = buffer[..source.ReadAt(0, buffer)];
        if (start.Length == 68 && (start[60..].SequenceEqual("BOOKMOBI"u8) || start[60..].SequenceEqual("TEXtREAd"u8)))
            return Kind.Kindle;
        if (KfxContainer.IsContainer(start) || KfxContainer.IsProtected(start))
            return Kind.Kindle;
        // Some files lack the first mark.
        if (start.StartsWith("AT&TFORM"u8) || start.StartsWith("FORM"u8) && start.Length > 12 && start[8..].StartsWith("DJV"u8))
            return Kind.Djvu;
        try
        {
            using ArchiveFile archive = ArchiveFile.Open(path, cancellationToken: cancellationToken);
            string[] names = [.. archive.Entries.Where(entry => entry.Kind == ArchiveEntryKind.File).Select(entry => entry.Path)];
            if (Has("META-INF/container.xml") || Has("mimetype"))
                return Kind.Epub;
            if (Has("[Content_Types].xml"))
                throw new MalformedFileException("The file is an Office document and no book.");
            return names.Any(name => name.EndsWith(".fb2", StringComparison.OrdinalIgnoreCase)) ? Kind.FictionBook : Kind.Comic;

            bool Has(string path) => names.Contains(path, StringComparer.OrdinalIgnoreCase);
        }
        catch (UnsupportedFormatException)
        {
            return Kind.FictionBook;
        }
    }
}
