using System.Text;
using Darkraise.Documents.Kindle.Kf8;
using Darkraise.Documents.Kindle.Kfx;
using Darkraise.Documents.Kindle.Mobi;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Documents.Kindle;

/// <summary>
/// A Kindle book, read only: <c>.mobi</c>, <c>.prc</c>, <c>.azw</c>, <c>.azw3</c> and <c>.kfx</c>, and text for Palm devices. Its text is
/// shown as XHTML documents that are made when they are asked for. An instance is used by one thread at a time.
/// </summary>
public sealed class KindleBook : IBook
{
    private readonly IByteSource _source;
    private readonly IKindlePages _pages;

    // The files of the formats before KFX, which stand behind the text.
    private readonly MobiFiles? _files;

    private KindleBook(
        IByteSource source,
        PalmDatabase database,
        MobiHeader first,
        MobiHeader header,
        int start,
        KindleOptions options
    )
    {
        _source = source;
        if (header.IsEncrypted)
            throw Protected();

        Metadata = header.ReadMetadata(database.Name);
        Format =
            header.Version >= 8 ? KindleFormat.Kf8
            : header.IsMobi ? KindleFormat.Mobi
            : KindleFormat.PalmDoc;
        // Two books in a file share the pictures, which stand in the first one.
        _files = new MobiFiles(database, first, options);
        CoverPath =
            _files.Find(header.Cover) is { } cover && cover.MediaType.StartsWith("image/", StringComparison.Ordinal)
                ? cover.Path
                : null;
        IsRightToLeft = header.IsRightToLeft;
        byte[] text;
        try
        {
            text = MobiText.Read(database, start, header, options);
        }
        catch (MalformedFileException) when (header.MayBeEncrypted)
        {
            throw Protected();
        }

        if (text.AsSpan().StartsWith("%MOP"u8))
            throw PagesOfPdf();
        if (Format == KindleFormat.PalmDoc)
            text = MobiText.WithParagraphs(text);
        MobiIndex? contents = MobiNavigation.Open(database, start, header);
        _pages =
            Format == KindleFormat.Kf8
                ? new Kf8Pages(text, database, start, header, _files, contents, Metadata.Title ?? "Untitled", database.Opening)
                : new MobiPages(text, header, _files, contents, Metadata, database.Opening);
        Resources = [.. Documents, .. _pages.Resources, .. _files.Resources];
        database.Opening = default;
    }

    private KindleBook(IByteSource source, KfxContainer container, KindleOptions options, CancellationToken cancellationToken)
    {
        _source = source;
        var metadata = new KfxMetadata(container);
        var files = new KfxFiles(container);
        (Format, Metadata) = (KindleFormat.Kfx, metadata.Read());
        CoverPath = files.FindPicture(metadata.Cover)?.Path;
        IsRightToLeft = KfxPages.IsRightToLeft(container);
        _pages = new KfxPages(container, Metadata, files, options, cancellationToken);
        Resources = [.. Documents, .. _pages.Resources];
    }

    /// <summary>The format of the book; the newest one where a file has the book twice.</summary>
    public KindleFormat Format { get; }

    /// <inheritdoc/>
    public BookMetadata Metadata { get; }

    /// <inheritdoc/>
    public IReadOnlyList<BookSection> Sections => _pages.Sections;

    /// <inheritdoc/>
    public IReadOnlyList<BookResource> Resources { get; }

    /// <inheritdoc/>
    public IReadOnlyList<BookNavigationItem> Navigation => _pages.Navigation;

    /// <inheritdoc/>
    public string? CoverPath { get; }

    /// <inheritdoc/>
    public bool IsRightToLeft { get; }

    /// <summary>Opens a book.</summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="options">The limits; null for the default ones.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <exception cref="FileFormatException">The file is no Kindle book that can be read, or it is protected.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static KindleBook Open(string path, KindleOptions? options = null, CancellationToken cancellationToken = default) =>
        Open(ByteSource.FromFile(path), options, cancellationToken);

    /// <summary>Opens a book, which closes the source when it is disposed.</summary>
    /// <param name="source">The bytes of the file.</param>
    /// <param name="options">The limits; null for the default ones.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <exception cref="FileFormatException">The file is no Kindle book that can be read, or it is protected.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static KindleBook Open(
        IByteSource source,
        KindleOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        try
        {
            options ??= new KindleOptions();
            Span<byte> buffer = stackalloc byte[8];
            ReadOnlySpan<byte> mark = buffer[..source.ReadAt(0, buffer)];
            if (KfxContainer.IsProtected(mark))
                throw Protected();
            if (KfxContainer.IsContainer(mark))
                return new KindleBook(source, new KfxContainer(source, options, cancellationToken), options, cancellationToken);
            var database = new PalmDatabase(source, cancellationToken);
            if (database.Kind is not ("BOOKMOBI" or "TEXtREAd"))
                throw new UnsupportedFormatException("The file is no Kindle book of a kind that is known.");
            var first = new MobiHeader(database.Record(0));
            if (FindNewest(database, first) is { } second)
            {
                try
                {
                    return new KindleBook(source, database, first, second.Header, second.Start, options);
                }
                catch (MalformedFileException)
                {
                    // The old book is there all the same.
                }
            }

            return new KindleBook(source, database, first, first, 0, options);
        }
        catch
        {
            source.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public byte[] ReadResource(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return _pages.Read(path) ?? _files?.Read(path) ?? throw new MalformedFileException($"The book has no file \"{path}\".");
    }

    /// <summary>Closes the file.</summary>
    public void Dispose() => _source.Dispose();

    private IEnumerable<BookResource> Documents => Sections.Select(section => new BookResource(section.Path, section.MediaType));

    internal static UnsupportedFormatException Protected() =>
        new("The book has a copy protection, and only devices with its key can read it.");

    internal static UnsupportedFormatException PagesOfPdf() => new("The book is a PDF file in the container of a Kindle book.");

    // Many files have an old book and behind it the same one as KF8.
    private static (MobiHeader Header, int Start)? FindNewest(PalmDatabase database, MobiHeader first)
    {
        if (first.Version < 8 && first.SecondBook < database.Count)
        {
            try
            {
                int start = (int)first.SecondBook;
                var second = new MobiHeader(database.Record(start));
                if (second.Version >= 8 && second.Skeletons != MobiHeader.None)
                    return (second, start);
            }
            catch (MalformedFileException)
            {
                // There is only the old one.
            }
        }

        return null;
    }
}
