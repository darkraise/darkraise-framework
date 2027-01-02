using Darkraise.IO;

namespace Darkraise.Documents.Rendering;

/// <summary>
/// Lays a book of any format out on pages, with its style sheets, pictures and fonts, on any system. Scripts of the book are
/// not run, and nothing is read from outside of it.
/// </summary>
/// <remarks>Used by one thread at a time. The book stays the caller's to dispose.</remarks>
public sealed class BookRenderer
{
    private readonly IBook _book;
    private readonly BookCache _files;

    /// <summary>Creates a renderer.</summary>
    /// <param name="book">The book.</param>
    /// <param name="options">How the pages look; null for the defaults.</param>
    public BookRenderer(IBook book, BookPageOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(book);
        _book = book;
        _files = new BookCache(book);
        Options = options ?? new BookPageOptions();
    }

    /// <summary>How the pages look.</summary>
    public BookPageOptions Options { get; }

    /// <summary>How many sections the book has, in reading order.</summary>
    public int SectionCount => _book.Sections.Count;

    /// <summary>Finds the section that is a file of the book.</summary>
    /// <param name="path">The file, as <see cref="BookLink.Path"/> or the book's navigation names it.</param>
    /// <returns>The section, from 0; null when the file is none.</returns>
    public int? FindSection(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        for (int i = 0; i < _book.Sections.Count; i++)
            if (_book.Sections[i].Path == path)
                return i;
        return null;
    }

    /// <summary>Lays a section out on pages.</summary>
    /// <param name="section">The section, from 0.</param>
    /// <param name="cancellationToken">Stops this, and the drawing of the pages it gives.</param>
    /// <returns>The pages, which the caller disposes.</returns>
    /// <exception cref="ArgumentOutOfRangeException">There is no such section.</exception>
    /// <exception cref="Darkraise.Imaging.FileFormatException">The book has no file for the section, or it is damaged.</exception>
    /// <exception cref="InvalidOperationException">There is no font to set text in.</exception>
    public BookPages Open(int section, CancellationToken cancellationToken = default) =>
        Open(section, startsVerso: false, cancellationToken);

    internal BookPages Open(int section, bool startsVerso, CancellationToken cancellationToken)
    {
        if (section < 0 || section >= _book.Sections.Count)
            throw new ArgumentOutOfRangeException(nameof(section), section, "There is no such section.");
        return new BookPages(
            new BookFiles(_files),
            _book.Sections[section],
            Options,
            _book.Metadata.Languages.Count > 0 ? _book.Metadata.Languages[0] : null,
            startsVerso,
            _book.IsRightToLeft,
            cancellationToken
        );
    }

    internal byte[]? JpegAt(string location)
    {
        if (BookFiles.PathOf(location) is not { } path || new BookFiles(_files).Read(path) is not [0xFF, 0xD8, 0xFF, ..] bytes)
            return null;
        // One that has to be turned is written as it is shown.
        return Darkraise.Imaging.Codecs.CodecRegistry.CreateDefault() is { } codecs && IsUpright(codecs, bytes) ? bytes : null;
    }

    private static bool IsUpright(Darkraise.Imaging.Codecs.CodecRegistry codecs, byte[] bytes)
    {
        try
        {
            return codecs.Identify(ByteSource.FromMemory(bytes)).Orientation <= 1;
        }
        catch (Darkraise.Imaging.ImagingException)
        {
            return false;
        }
    }
}
