using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Archives;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Documents.Comics;

/// <summary>
/// A comic: an archive of pictures, one a page (<c>.cbz</c>, <c>.cbr</c>, <c>.cb7</c>, <c>.cbt</c>). An instance is used by
/// one thread at a time.
/// </summary>
public sealed class ComicBook : IBook
{
    private const string InfoName = "ComicInfo.xml";
    private const int MaxInfoBytes = 1 << 22;

    private static readonly CodecRegistry s_codecs = CodecRegistry.CreateDefault();

    private static readonly Dictionary<string, string> s_types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".jpe"] = "image/jpeg",
        [".jfif"] = "image/jpeg",
        [".png"] = "image/png",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".avif"] = "image/avif",
        [".heic"] = "image/heic",
        [".heif"] = "image/heif",
        [".jxl"] = "image/jxl",
        [".jp2"] = "image/jp2",
        [".bmp"] = "image/bmp",
        [".tif"] = "image/tiff",
        [".tiff"] = "image/tiff",
    };

    private readonly ArchiveFile _archive;
    private readonly ArchiveEntry[] _entries;
    private readonly Dictionary<string, int> _byPath = new(StringComparer.Ordinal);
    private (int Page, byte[] Bytes)? _last;

    private ComicBook(ArchiveFile archive, string? title, CancellationToken cancellationToken)
    {
        _archive = archive;
        _entries =
        [
            .. archive
                .Entries.Where(entry =>
                    entry.Kind == ArchiveEntryKind.File
                    && !IsHidden(entry.Path)
                    && s_types.ContainsKey(Path.GetExtension(entry.Path))
                )
                .OrderBy(entry => entry.Path, NaturalOrder.Instance),
        ];
        if (_entries.Length == 0)
            throw new UnsupportedFormatException("The archive is no comic: it has no pictures.");
        Info = ReadInfo(archive, cancellationToken);
        Metadata = Info?.ToMetadata(title) ?? new BookMetadata { Title = title };

        var pages = new ComicPage[_entries.Length];
        var sections = new BookSection[pages.Length];
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < pages.Length; i++)
        {
            string path = PathOf(_entries[i].Path, names);
            ComicPageInfo? info = Info?.Pages.GetValueOrDefault(i);
            pages[i] = new ComicPage(path, s_types[Path.GetExtension(_entries[i].Path)], info);
            sections[i] = new BookSection(DocumentOf(i), "application/xhtml+xml") { IsFixedLayout = true };
            _byPath.Add(path, i);
            _byPath[sections[i].Path] = i;
        }

        (Pages, Sections) = (pages, sections);
        Resources =
        [
            .. sections.Select(section => new BookResource(section.Path, section.MediaType)),
            .. pages.Select(page => new BookResource(page.Path, page.MediaType)),
        ];
        Navigation = BuildNavigation();
        CoverPath = (pages.FirstOrDefault(page => page.Info?.Type == "FrontCover") ?? pages[0]).Path;
    }

    /// <summary>The pages in reading order: by their names, with numbers in them counted.</summary>
    public IReadOnlyList<ComicPage> Pages { get; }

    /// <summary>What the comic says about itself; null when it has no <c>ComicInfo.xml</c>.</summary>
    public ComicInfo? Info { get; }

    /// <inheritdoc/>
    public BookMetadata Metadata { get; }

    /// <summary>The pages as documents, each with its picture and of its size.</summary>
    public IReadOnlyList<BookSection> Sections { get; }

    /// <inheritdoc/>
    public IReadOnlyList<BookResource> Resources { get; }

    /// <summary>The pages that have bookmarks; the folders of the archive when no page has one.</summary>
    public IReadOnlyList<BookNavigationItem> Navigation { get; }

    /// <inheritdoc/>
    public string? CoverPath { get; }

    /// <inheritdoc/>
    public bool IsRightToLeft => Info?.IsRightToLeft == true;

    /// <summary>Opens a comic.</summary>
    /// <param name="path">The path of the archive.</param>
    /// <param name="options">How the archive is read.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <exception cref="FileFormatException">The file is no archive that can be read, or it has no pictures.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static ComicBook Open(string path, ArchiveOptions? options = null, CancellationToken cancellationToken = default) =>
        Open(ArchiveFile.Open(path, options, cancellationToken), Path.GetFileNameWithoutExtension(path), cancellationToken);

    /// <summary>Opens a comic, which closes the source when it is disposed.</summary>
    /// <param name="source">The bytes of the archive.</param>
    /// <param name="options">How the archive is read.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <exception cref="FileFormatException">The file is no archive that can be read, or it has no pictures.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static ComicBook Open(
        IByteSource source,
        ArchiveOptions? options = null,
        CancellationToken cancellationToken = default
    ) => Open(ArchiveFile.Open(source, options, cancellationToken), null, cancellationToken);

    /// <summary>Reads the picture of a page as it is in the archive.</summary>
    /// <param name="page">The place of the page, from 0 on.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <exception cref="FileFormatException">It is damaged, encrypted or too large.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <remarks>In a solid archive the pages are read fast in the order of the archive only.</remarks>
    public byte[] ReadPage(int page, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(page);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(page, _entries.Length);
        return [.. Read(page, cancellationToken)];
    }

    /// <inheritdoc/>
    public byte[] ReadResource(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!_byPath.TryGetValue(path, out int page))
            throw new MalformedFileException($"The comic has no file \"{path}\".");
        return path == Sections[page].Path ? WriteDocument(page) : ReadPage(page);
    }

    /// <summary>Closes the archive.</summary>
    public void Dispose() => _archive.Dispose();

    private static ComicBook Open(ArchiveFile archive, string? title, CancellationToken cancellationToken)
    {
        try
        {
            return new ComicBook(archive, title, cancellationToken);
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    // macOS puts a file of its own beside each one, with the same name.
    private static bool IsHidden(string path) =>
        path.Split('/').Any(part => part.StartsWith('.') || part.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase));

    // Not every name is one that a book may have, nor two that differ only in what some systems take for the same.
    private static string PathOf(string path, Dictionary<string, int> names)
    {
        var clean = new StringBuilder(path.Length);
        foreach (Rune one in path.EnumerateRunes())
            clean.Append(one.Value == '/' || FileNames.IsAllowed(one) ? one.ToString() : "_");
        clean.Replace("./", "_/");
        string wish = clean.ToString(),
            name = wish,
            end = Path.GetExtension(wish);
        ref int number = ref CollectionsMarshal.GetValueRefOrAddDefault(names, FileNames.Fold(wish), out bool isTaken);
        if (!isTaken)
            return name;
        // The numbers go on where they stopped for the same name; adding a name ends the use of the reference.
        int next = number;
        do
        {
            next = Math.Max(next + 1, 2);
            name = string.Create(CultureInfo.InvariantCulture, $"{wish[..^end.Length]}-{next}{end}");
        } while (names.ContainsKey(FileNames.Fold(name)));
        number = next;
        names.Add(FileNames.Fold(name), 0);
        return name;
    }

    private static string DocumentOf(int page) =>
        string.Create(CultureInfo.InvariantCulture, $"pages/page-{page + 1:0000}.xhtml");

    private static ComicInfo? ReadInfo(ArchiveFile archive, CancellationToken cancellationToken)
    {
        ArchiveEntry? entry = archive
            .Entries.Where(one =>
                one.Kind == ArchiveEntryKind.File
                && !IsHidden(one.Path)
                && Path.GetFileName(one.Path).Equals(InfoName, StringComparison.OrdinalIgnoreCase)
            )
            .MinBy(one => one.Path.Count(letter => letter == '/'));
        if (entry is null)
            return null;
        try
        {
            return ComicInfo.Read(archive.ReadEntry(entry, MaxInfoBytes, cancellationToken));
        }
        catch (FileFormatException)
        {
            // The pages are there without it.
            return null;
        }
    }

    private byte[] Read(int page, CancellationToken cancellationToken = default)
    {
        if (_last is not { } last || last.Page != page)
            _last = last = (page, _archive.ReadEntry(_entries[page], cancellationToken: cancellationToken));
        return last.Bytes;
    }

    private byte[] WriteDocument(int page)
    {
        (int width, int height) = (1200, 1800);
        try
        {
            using IByteSource source = ByteSource.FromMemory(Read(page));
            ImageInfo image = s_codecs.Identify(source);
            // Pages that are stored on their side are shown upright.
            (width, height) = image.Orientation is >= 5 and <= 8 ? (image.Height, image.Width) : (image.Width, image.Height);
        }
        catch (FileFormatException)
        {
            // The page is there all the same; only what shows it can tell that its picture is damaged.
        }

        string link = string.Join('/', Pages[page].Path.Split('/').Select(Uri.EscapeDataString)),
            title = Pages[page].Info?.Bookmark ?? string.Create(CultureInfo.InvariantCulture, $"{page + 1}");
        return Encoding.UTF8.GetBytes(
            string.Create(
                CultureInfo.InvariantCulture,
                $"""
                <?xml version="1.0" encoding="utf-8"?>
                <!DOCTYPE html>
                <html xmlns="http://www.w3.org/1999/xhtml">
                  <head>
                    <title>{WebUtility.HtmlEncode(LooseXml.Clean(title))}</title>
                    <meta name="viewport" content="width={width}, height={height}"/>
                    <style>body {"{"} margin: 0; {"}"} img {"{"} display: block; width: {width}px; height: {height}px; {"}"}</style>
                  </head>
                  <body><img src="../{WebUtility.HtmlEncode(link)}" alt=""/></body>
                </html>

                """
            )
        );
    }

    private BookNavigationItem[] BuildNavigation()
    {
        BookNavigationItem[] bookmarks =
        [
            .. Pages
                .Index()
                .Where(page => page.Item.Info?.Bookmark is not null)
                .Select(page => new BookNavigationItem(page.Item.Info!.Bookmark!, Sections[page.Index].Path, null, [])),
        ];
        if (bookmarks.Length > 0)
            return bookmarks;
        BookNavigationItem[] folders =
        [
            .. Pages
                .Index()
                .DistinctBy(page => FolderOf(page.Item.Path))
                .Select(page => new BookNavigationItem(
                    FolderOf(page.Item.Path) is { Length: > 0 } folder ? folder[(folder.LastIndexOf('/') + 1)..] : "1",
                    Sections[page.Index].Path,
                    null,
                    []
                )),
        ];
        return folders.Length > 1 ? folders : [];

        static string FolderOf(string path) => path[..Math.Max(path.LastIndexOf('/'), 0)];
    }
}

/// <summary>A page of a comic.</summary>
/// <param name="Path">The path of its picture in the archive, changed where a book may not have it, by which <see cref="IBook.ReadResource"/> reads it too.</param>
/// <param name="MediaType">Its media type by the end of its name, which a file may have wrong.</param>
/// <param name="Info">What the comic tells of it; null when it tells nothing.</param>
public sealed record ComicPage(string Path, string MediaType, ComicPageInfo? Info);
