using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Imaging;
using Darkraise.IO;
using static Darkraise.Documents.FictionBook.FictionBookNames;

namespace Darkraise.Documents.FictionBook;

/// <summary>
/// A FictionBook 2 (<c>.fb2</c>, and <c>.fbz</c> or <c>.fb2.zip</c>), read, changed and written. Its text is shown as XHTML
/// documents that are made when they are asked for. An instance is used by one thread at a time.
/// </summary>
public sealed class FictionBookFile : IBook
{
    private readonly XElement _root;
    private FictionBookPages? _pages;
    private BookMetadata? _metadata;

    private FictionBookFile(XElement root, bool isRepaired) => (_root, IsRepaired) = (root, isRepaired);

    /// <summary>Whether the file is not well-formed XML, so that parts of it were guessed.</summary>
    public bool IsRepaired { get; }

    /// <inheritdoc/>
    public BookMetadata Metadata => _metadata ??= FictionBookMetadata.Read(_root);

    /// <inheritdoc/>
    public IReadOnlyList<BookSection> Sections => Pages.Sections;

    /// <inheritdoc/>
    public IReadOnlyList<BookResource> Resources => Pages.Resources;

    /// <inheritdoc/>
    public IReadOnlyList<BookNavigationItem> Navigation => Pages.Navigation;

    /// <inheritdoc/>
    public string? CoverPath => Pages.CoverPath;

    private FictionBookPages Pages => _pages ??= new FictionBookPages(_root, Metadata, CancellationToken.None);

    /// <summary>Reads a book from a file.</summary>
    /// <param name="path">The path of the file, an archive or not.</param>
    /// <param name="options">The limits; null for the default ones.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <exception cref="FileFormatException">The file is no FictionBook, or it is over a limit.</exception>
    public static FictionBookFile Read(
        string path,
        FictionBookOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        using FileStream file = File.OpenRead(path);
        return Read(file, options, cancellationToken);
    }

    /// <summary>Reads a book.</summary>
    /// <param name="stream">The file from where the stream is.</param>
    /// <param name="options">The limits; null for the default ones.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <exception cref="FileFormatException">The file is no FictionBook, or it is over a limit.</exception>
    public static FictionBookFile Read(
        Stream stream,
        FictionBookOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= new FictionBookOptions();
        using var bytes = new MemoryStream();
        byte[] buffer = new byte[1 << 16];
        while (stream.Read(buffer) is > 0 and var count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bytes.Write(buffer, 0, count);
            if (bytes.Length > options.MaxBytes)
                throw new LimitExceededException($"The book has more than {options.MaxBytes} bytes.");
        }

        return Read(bytes.ToArray(), options, cancellationToken);
    }

    /// <summary>Reads a book.</summary>
    /// <param name="bytes">The file.</param>
    /// <param name="options">The limits; null for the default ones.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <exception cref="FileFormatException">The file is no FictionBook, or it is over a limit.</exception>
    public static FictionBookFile Read(
        byte[] bytes,
        FictionBookOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(bytes);
        string text = FictionBookText.Read(bytes, options ?? new FictionBookOptions(), cancellationToken);
        XElement? root = LooseXml.Read(text, Book, isHtml: false, out bool isMended, cancellationToken);
        return root?.Name.LocalName == "FictionBook"
            ? new FictionBookFile(root, isMended)
            : throw new MalformedFileException("The file is no FictionBook: its first element is not \"FictionBook\".");
    }

    /// <summary>Makes a FictionBook of a book of any format.</summary>
    /// <param name="book">The book.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <exception cref="FileFormatException">A document of the book cannot be read.</exception>
    /// <remarks>
    /// Styles, sounds, scripts and drawings inside a document have no place in the format and are left out; lists become
    /// paragraphs.
    /// </remarks>
    public static FictionBookFile From(IBook book, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(book);
        return new FictionBookFile(new FictionBookBuilder(book, cancellationToken).Build(), isRepaired: false);
    }

    /// <inheritdoc/>
    public byte[] ReadResource(string path) => Pages.Read(path);

    /// <summary>Changes what the book says about itself.</summary>
    /// <param name="metadata">All that it says. Of the contributors only authors, translators and makers of the file are kept.</param>
    public void SetMetadata(BookMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        SetDescription(metadata, null);
    }

    /// <summary>Gives the book another cover picture. The one before is removed, unless the book shows it elsewhere too.</summary>
    /// <param name="picture">The file of the picture, a JPEG or a PNG for readers that know no more.</param>
    /// <param name="mediaType">Its media type, such as <c>image/jpeg</c>.</param>
    public void SetCover(byte[] picture, string mediaType)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaType);
        RemoveCover();
        var used = new IdentifierSet(StringComparer.Ordinal);
        foreach (XAttribute known in _root.DescendantsAndSelf().Attributes("id"))
            used.TryTake(known.Value);
        string extension = MediaTypes.ExtensionsOf(MediaTypes.Clean(mediaType)) is [var first, ..] ? $".{first}" : "";
        string id = Identify($"cover{extension}", "cover", used);
        _root.Add(WritePicture(id, mediaType, picture));
        SetDescription(Metadata, id);
    }

    /// <summary>Writes the book.</summary>
    /// <param name="stream">Gets the file.</param>
    /// <param name="isPacked">Whether the file is an archive with the book in it.</param>
    public void Save(Stream stream, bool isPacked = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!isPacked)
        {
            WriteXml(stream);
            return;
        }

        using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        using Stream entry = archive.CreateEntry("book.fb2", CompressionLevel.Optimal).Open();
        WriteXml(entry);
    }

    /// <summary>Does nothing: a book holds no file.</summary>
    public void Dispose() { }

    internal static XElement WritePicture(string id, string mediaType, byte[] bytes) =>
        new(
            Book + "binary",
            new XAttribute("id", id),
            new XAttribute("content-type", LooseXml.Clean(mediaType)),
            Convert.ToBase64String(bytes)
        );

    private void RemoveCover()
    {
        if (_root.First("description").First("title-info").First("coverpage") is not { } cover)
            return;
        cover.Remove();
        HashSet<string> shown = [.. PicturesIn(_root)];
        foreach (string id in PicturesIn(cover).Where(id => !shown.Contains(id)))
            _root.Named("binary").Where(data => (string?)data.Attribute("id") == id).Remove();

        static IEnumerable<string> PicturesIn(XElement element) =>
            element.Descendants().Select(one => one.Link()?.TrimStart('#')).OfType<string>();
    }

    private void SetDescription(BookMetadata metadata, string? coverId)
    {
        XElement? before = _root.First("description");
        XElement after = FictionBookMetadata.Write(before, metadata, Metadata, coverId);
        if (before is not null)
            before.ReplaceWith(after);
        else if (_root.First("body") is { } body)
            body.AddBeforeSelf(after);
        else
            _root.AddFirst(after);
        (_pages, _metadata) = (null, null);
    }

    private void WriteXml(Stream stream)
    {
        var root = new XElement(_root);
        root.SetAttributeValue(XNamespace.Xmlns + "l", LooseXml.XLink.NamespaceName);
        foreach (XElement element in root.DescendantsAndSelf())
        {
            element.Name = Book + element.Name.LocalName;
            // A link without its prefix is no link for other programs.
            if (element.Name.LocalName is "a" or "image" && element.Attribute("href") is { } link)
            {
                element.SetAttributeValue(LooseXml.XLink + "href", link.Value);
                link.Remove();
            }
        }

        using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
        root.Save(writer);
    }
}
