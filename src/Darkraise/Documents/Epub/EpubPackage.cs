using System.IO.Compression;
using System.Text;
using System.Xml;
using Darkraise.Documents.Epub.Format;
using Darkraise.Documents.Epub.Format.Readers;
using Darkraise.Documents.Epub.Overlays;
using Darkraise.Documents.Epub.Protection;
using Darkraise.IO;

namespace Darkraise.Documents.Epub;

public sealed class EpubPackage : IDisposable, IBook
{
    private readonly ZipArchive _archive;
    private readonly Dictionary<string, ZipArchiveEntry> _entries;
    private readonly SemaphoreSlim _readLease = new(1, 1);
    private bool _disposed;
    private long _expandedBytesRead;
    private readonly EpubEncryption? _encryption;

    private EpubPackage(Stream stream, bool leaveOpen, Encoding entryNameEncoding, EpubPackageOptions options)
    {
        Options = options;
        try
        {
            ValidateOptions(options);
            try
            {
                _archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen, entryNameEncoding);
            }
            catch (InvalidDataException exception)
            {
                throw new EpubParseException("the file is not a readable zip archive.", exception);
            }
        }
        catch
        {
            if (!leaveOpen)
            {
                stream.Dispose();
            }
            throw;
        }

        try
        {
            _entries = ValidateAndIndexEntries(_archive, options);
            Format = ReadFormat(_archive, _entries);
            Metadata = EpubMetadataReader.Read(Opf);
            if (_entries.ContainsKey(EpubEncryption.DocumentPath))
                _encryption = EpubEncryption.Read(
                    _archive.LoadXml(EpubEncryption.DocumentPath),
                    _entries.ContainsKey,
                    NormalizeLookupPath,
                    [.. Metadata.Identifiers.Select(identifier => identifier.Value)]
                );
            ValidatePackageStructure(Format);
            Manifest = CreateManifest(Format);
            Spine = CreateSpine(Format, Manifest);
            ReadingOrder = [.. Spine.Where(item => item.Linear)];
            Sections = CreateSections();
            TableOfContents = EpubNavigation.LoadChapters(Format, NormalizeLookupPath);
        }
        catch (Exception exception) when (IsMalformedBook(exception))
        {
            _archive.Dispose();
            throw Malformed(exception);
        }
        catch
        {
            _archive.Dispose();
            throw;
        }
    }

    public EpubPackageOptions Options { get; }
    public string? Title => Opf.Metadata.Titles.FirstOrDefault();
    public IReadOnlyList<string> Authors => Opf.Metadata.Creators.Select(creator => creator.Text).ToArray();
    public IReadOnlyList<string> Languages => Opf.Metadata.Languages.ToArray();
    public string RenditionLayout =>
        Opf.Metadata.Metas.FirstOrDefault(meta => meta.Property == "rendition:layout")?.Text
        ?? (Opf.Metadata.Metas.Any(meta => meta.Name == "fixed-layout" && meta.Text == "true") ? "pre-paginated" : "reflowable");
    public string PageProgressionDirection =>
        Opf.Spine.PageProgressionDirection switch
        {
            "ltr" => "ltr",
            "rtl" => "rtl",
            _ => "default",
        };

    /// <inheritdoc/>
    public bool IsRightToLeft => PageProgressionDirection == "rtl";
    public IReadOnlyList<EpubPackageItem> Manifest { get; }

    /// <summary>The documents that are read in turn, without those that only a link leads to.</summary>
    public IReadOnlyList<EpubPackageItem> ReadingOrder { get; }

    /// <summary>All documents of the spine, also those that are not read in turn.</summary>
    public IReadOnlyList<EpubPackageItem> Spine { get; }

    /// <summary>What the book says about itself.</summary>
    public BookMetadata Metadata { get; }

    /// <inheritdoc/>
    public IReadOnlyList<BookSection> Sections { get; }

    IReadOnlyList<BookResource> IBook.Resources =>
        [.. Manifest.Where(IsThere).Select(item => new BookResource(item.AbsolutePath, item.MediaType))];

    IReadOnlyList<BookNavigationItem> IBook.Navigation => ToNavigation(TableOfContents);

    /// <inheritdoc/>
    public string? CoverPath =>
        Opf.FindCoverPath() is { } href
            ? Manifest.FirstOrDefault(item => item.Href == href && IsThere(item))?.AbsolutePath
            : null;
    public IReadOnlyList<EpubChapter> TableOfContents { get; }

    /// <summary>How many bytes were read of the files of the book; what is read again counts again.</summary>
    public long ExpandedBytesRead => Interlocked.Read(ref _expandedBytesRead);

    internal EpubFormat Format { get; }

    // Always set by ReadFormat.
    private OpfDocument Opf => Format.Opf!;

    // Always set by ReadFormat.
    private string OpfPath => Format.Paths.OpfAbsolutePath!;

    public static EpubPackage Open(string filePath, EpubPackageOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("Specified epub file not found.", filePath);
        }

        return new EpubPackage(
            File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.Read),
            leaveOpen: false,
            global::Darkraise.Documents.Epub.Format.Constants.DefaultEncoding,
            options ?? new EpubPackageOptions()
        );
    }

    public static EpubPackage Open(Stream stream, bool leaveOpen, EpubPackageOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return new EpubPackage(
            stream,
            leaveOpen,
            global::Darkraise.Documents.Epub.Format.Constants.DefaultEncoding,
            options ?? new EpubPackageOptions()
        );
    }

    internal static EpubPackage Open(Stream stream, bool leaveOpen, Encoding entryNameEncoding, EpubPackageOptions options)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(entryNameEncoding);
        ArgumentNullException.ThrowIfNull(options);
        return new EpubPackage(stream, leaveOpen, entryNameEncoding, options);
    }

    /// <summary>Opens a file of the book, one at a time.</summary>
    /// <param name="absolutePath">The path of the file from the root of the archive, as it is written in a URL.</param>
    /// <returns>The file, to be disposed before another one is read.</returns>
    /// <exception cref="EpubParseException">
    /// The book has no such file, or it cannot be unpacked. Damage inside the file is an <see cref="InvalidDataException"/> of the
    /// stream.
    /// </exception>
    /// <exception cref="InvalidOperationException">Another file is still open.</exception>
    public Stream OpenItem(string absolutePath)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(absolutePath);

        return OpenEntry(NormalizeLookupPath(absolutePath));
    }

    /// <summary>Opens a file of the book, one at a time.</summary>
    /// <param name="item">A file of <see cref="Manifest"/>.</param>
    /// <returns>The file, to be disposed before another one is read.</returns>
    /// <exception cref="EpubParseException">
    /// The book has no such file, or it cannot be unpacked. Damage inside the file is an <see cref="InvalidDataException"/> of the
    /// stream.
    /// </exception>
    /// <exception cref="InvalidOperationException">Another file is still open.</exception>
    public Stream OpenItem(EpubPackageItem item)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(item);

        return OpenEntry(item.AbsolutePath);
    }

    private CountingReadStream OpenEntry(string normalizedPath)
    {
        if (!_entries.TryGetValue(normalizedPath, out var entry))
        {
            throw new EpubParseException($"file {normalizedPath} not found in archive.");
        }

        if (!_readLease.Wait(0))
        {
            throw new InvalidOperationException("Only one EPUB package item can be read at a time.");
        }

        try
        {
            return new CountingReadStream(
                _encryption?.Open(normalizedPath, entry.OpenRead()) ?? entry.OpenRead(),
                entry.Length,
                AddExpandedBytes,
                () => _readLease.Release()
            );
        }
        catch (Exception exception)
        {
            _readLease.Release();
            if (IsDamagedFile(exception))
                throw DamagedFile(normalizedPath, exception);
            throw;
        }
    }

    /// <summary>Reads a file of the book.</summary>
    /// <param name="absolutePath">The path of the file from the root of the archive, as it is written in a URL.</param>
    /// <exception cref="EpubParseException">The book has no such file, or it is damaged or cannot be unpacked.</exception>
    /// <exception cref="InvalidOperationException">Another file is still open.</exception>
    public byte[] ReadItem(string absolutePath)
    {
        using var stream = OpenItem(absolutePath);
        return ReadAll(stream, absolutePath);
    }

    /// <summary>Reads a file of the book.</summary>
    /// <param name="item">A file of <see cref="Manifest"/>.</param>
    /// <exception cref="EpubParseException">The book has no such file, or it is damaged or cannot be unpacked.</exception>
    /// <exception cref="InvalidOperationException">Another file is still open.</exception>
    public byte[] ReadItem(EpubPackageItem item)
    {
        using Stream stream = OpenItem(item);
        return ReadAll(stream, item.AbsolutePath);
    }

    private static byte[] ReadAll(Stream stream, string path)
    {
        using var output = new MemoryStream();
        try
        {
            stream.CopyTo(output);
        }
        catch (Exception exception) when (IsDamagedFile(exception))
        {
            throw DamagedFile(path, exception);
        }

        return output.ToArray();
    }

    byte[] IBook.ReadResource(string path) => ReadItem(PathExt.Escape(path));

    private static bool IsDamagedFile(Exception exception) =>
        exception is InvalidDataException or EndOfStreamException or NotSupportedException;

    private static EpubParseException DamagedFile(string path, Exception exception) =>
        new($"the file '{path}' cannot be read: {exception.Message}", exception);

    /// <summary>The recording that goes with a document; null when there is none, or it is missing.</summary>
    /// <param name="item">A document of <see cref="Spine"/> or <see cref="Manifest"/>.</param>
    /// <exception cref="EpubParseException">What says how they go together is damaged.</exception>
    public EpubMediaOverlay? GetMediaOverlay(EpubPackageItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ThrowIfDisposed();
        if (
            item.MediaOverlayId is not { } id
            || Manifest.FirstOrDefault(one => one.Id == id && IsThere(one)) is not { } overlay
            || !_entries.ContainsKey(overlay.AbsolutePath)
        )
            return null;
        using Stream stream = OpenEntry(overlay.AbsolutePath);
        try
        {
            return EpubMediaOverlay.Read(
                ZipArchiveExt.LoadXml(stream, overlay.AbsolutePath),
                url => IsRemote(url) ? null : NormalizeLookupPath(url.ToAbsolutePath(overlay.AbsolutePath)),
                SmilClock.TryParse(GetProperty("media:duration", overlay.Id), out TimeSpan duration) ? duration : null
            );
        }
        catch (Exception exception) when (IsMalformedBook(exception))
        {
            throw Malformed(exception);
        }
    }

    /// <summary>How a document of the spine is to be shown.</summary>
    public EpubRendition GetRendition(EpubPackageItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        // What a document says of itself goes before what the book says of all.
        return new EpubRendition
        {
            IsFixedLayout = Get("layout", RenditionLayout) == "pre-paginated",
            Orientation = Get("orientation", null) ?? "auto",
            Spread = Get("spread", null) ?? "auto",
            Flow = Get("flow", null) ?? "auto",
            PageSpread = item
                .SpineProperties.Select(property =>
                    property.StartsWith("rendition:", StringComparison.Ordinal) ? property[10..] : property
                )
                .FirstOrDefault(property => property.StartsWith("page-spread-", StringComparison.Ordinal))
                ?["page-spread-".Length..],
        };

        string? Get(string name, string? usual)
        {
            string start = $"rendition:{name}-";
            return item.SpineProperties.FirstOrDefault(property => property.StartsWith(start, StringComparison.Ordinal))?[
                    start.Length..
                ]
                ?? usual
                ?? GetProperty($"rendition:{name}", null);
        }
    }

    /// <summary>Reads the text of a file of the book, in the encoding it has.</summary>
    /// <param name="absolutePath">The path of the file from the root of the archive, as it is written in a URL.</param>
    /// <exception cref="EpubParseException">The book has no such file, or it is damaged or cannot be unpacked.</exception>
    /// <exception cref="InvalidOperationException">Another file is still open.</exception>
    public string ReadText(string absolutePath) => XmlText.Decode(ReadItem(absolutePath));

    /// <summary>Reads the text of a file of the book, in the encoding it has.</summary>
    /// <param name="item">A file of <see cref="Manifest"/>.</param>
    /// <exception cref="EpubParseException">The book has no such file, or it is damaged or cannot be unpacked.</exception>
    /// <exception cref="InvalidOperationException">Another file is still open.</exception>
    public string ReadText(EpubPackageItem item) => XmlText.Decode(ReadItem(item));

    internal EpubBook Materialize()
    {
        ThrowIfDisposed();
        try
        {
            return MaterializeBook();
        }
        catch (Exception exception) when (IsMalformedBook(exception))
        {
            throw Malformed(exception);
        }
    }

    private static bool IsMalformedBook(Exception exception) =>
        exception
            is InvalidDataException
                or XmlException
                or FormatException
                or OverflowException
                or ArgumentException
                or InvalidOperationException
        && exception is not ObjectDisposedException;

    private static EpubParseException Malformed(Exception exception) =>
        new($"the book is malformed: {exception.Message}", exception);

    private static T? SingleByHref<T>(IEnumerable<T> files, string href)
        where T : EpubFile
    {
        T? found = null;
        foreach (var file in files)
        {
            if (file.Href != href)
            {
                continue;
            }
            if (found is not null)
            {
                throw new EpubParseException($"two manifest items share the path {href}.");
            }
            found = file;
        }
        return found;
    }

    private EpubBook MaterializeBook()
    {
        var book = new EpubBook { Format = Format };
        var resources = new EpubResources();
        // Several items may name one file of the archive, and each of them holds a copy.
        long held = 0;
        foreach (var item in Manifest.Where(IsThere))
        {
            var legacyAbsolutePath = item.Href.ToAbsolutePath(OpfPath);
            byte[] content;
            using (Stream stream = OpenEntry(item.AbsolutePath))
                content = ReadAll(stream, item.AbsolutePath);
            held += content.Length;
            if (held > Options.MaxExpandedBytes)
            {
                throw new EpubParseException("the files of the manifest exceed the total expanded size limit.");
            }
            EpubFile file;
            switch (item.ContentType)
            {
                case EpubContentType.Xhtml11:
                case EpubContentType.Css:
                case EpubContentType.Oeb1Document:
                case EpubContentType.Oeb1Css:
                case EpubContentType.Xml:
                case EpubContentType.Dtbook:
                case EpubContentType.DtbookNcx:
                    file = new EpubTextFile
                    {
                        AbsolutePath = legacyAbsolutePath,
                        Href = item.Href,
                        MimeType = item.MediaType,
                        ContentType = item.ContentType,
                        Content = content,
                    };
                    break;
                default:
                    file = new EpubByteFile
                    {
                        AbsolutePath = legacyAbsolutePath,
                        Href = item.Href,
                        MimeType = item.MediaType,
                        ContentType = item.ContentType,
                        Content = content,
                    };
                    break;
            }

            resources.All.Add(file);
            switch (item.ContentType)
            {
                case EpubContentType.Xhtml11:
                    resources.Html.Add((EpubTextFile)file);
                    break;
                case EpubContentType.Css:
                    resources.Css.Add((EpubTextFile)file);
                    break;
                case EpubContentType.ImageGif:
                case EpubContentType.ImageJpeg:
                case EpubContentType.ImagePng:
                case EpubContentType.ImageSvg:
                case EpubContentType.ImageWebp:
                    resources.Images.Add((EpubByteFile)file);
                    break;
                case EpubContentType.FontTruetype:
                case EpubContentType.FontOpentype:
                case EpubContentType.FontWoff:
                case EpubContentType.FontWoff2:
                    resources.Fonts.Add((EpubByteFile)file);
                    break;
                default:
                    resources.Other.Add(file);
                    break;
            }
        }

        book.Resources = resources;
        book.SpecialResources = new EpubSpecialResources
        {
            Ocf = new EpubTextFile
            {
                AbsolutePath = global::Darkraise.Documents.Epub.Format.Constants.OcfPath,
                Href = global::Darkraise.Documents.Epub.Format.Constants.OcfPath,
                ContentType = EpubContentType.Xml,
                MimeType = ContentType.ContentTypeToMimeType[EpubContentType.Xml],
                Content = ReadItem(global::Darkraise.Documents.Epub.Format.Constants.OcfPath),
            },
            Opf = new EpubTextFile
            {
                AbsolutePath = OpfPath,
                Href = OpfPath,
                ContentType = EpubContentType.Xml,
                MimeType = ContentType.ContentTypeToMimeType[EpubContentType.Xml],
                Content = ReadItem(OpfPath),
            },
            HtmlInReadingOrder = ReadingOrder
                .Select(item => SingleByHref(resources.Html, item.Href))
                .Where(file => file is not null)
                .Cast<EpubTextFile>()
                .ToList(),
        };
        var coverPath = Opf.FindCoverPath();
        book.CoverImage = coverPath == null ? null : SingleByHref(resources.Images, coverPath)?.Content;
        book.TableOfContents = EpubNavigation.LoadChapters(Format, path => path.StartsWith('/') ? path : $"/{path}");
        return book;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _archive.Dispose();
    }

    private static EpubFormat ReadFormat(ZipArchive archive, Dictionary<string, ZipArchiveEntry> entries)
    {
        var format = new EpubFormat
        {
            Ocf = OcfReader.Read(archive.LoadXml(global::Darkraise.Documents.Epub.Format.Constants.OcfPath)),
        };
        format.Paths.OcfAbsolutePath = global::Darkraise.Documents.Epub.Format.Constants.OcfPath;
        format.Paths.OpfAbsolutePath =
            format.Ocf.RootFilePath ?? throw new EpubParseException("Epub OCF doesn't specify a root file.");
        format.Opf = OpfReader.Read(archive.LoadXml(format.Paths.OpfAbsolutePath));

        // A table of contents that is not there leaves the book without one.
        if (Find(format.Opf.FindNavPath()) is var (navPath, navEntry))
        {
            format.Paths.NavAbsolutePath = navPath;
            format.Nav = NavReader.Read(archive.LoadHtml(navEntry));
        }

        if (Find(format.Opf.FindNcxPath()) is var (ncxPath, ncxEntry))
        {
            format.Paths.NcxAbsolutePath = ncxPath;
            format.Ncx = NcxReader.Read(archive.LoadXml(ncxEntry));
        }
        return format;

        // The path as it is written in a URL, and the name of the file in the archive, found as those of the manifest are.
        (string Path, string Entry)? Find(string? href)
        {
            if (href is null || IsRemote(href))
                return null;
            string path = href.ToAbsolutePath(format.Paths.OpfAbsolutePath!);
            return entries.TryGetValue(NormalizeLookupPath(path), out ZipArchiveEntry? entry) ? (path, entry.FullName) : null;
        }
    }

    private EpubPackageItem[] CreateManifest(EpubFormat format)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        // Opf and OpfAbsolutePath are always set by ReadFormat.
        return format
            .Opf!.Manifest.Items.Select(item =>
            {
                if (string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id))
                {
                    throw new EpubParseException("manifest item IDs must be non-empty and unique.");
                }
                if (string.IsNullOrWhiteSpace(item.Href) || string.IsNullOrWhiteSpace(item.MediaType))
                {
                    throw new EpubParseException($"manifest item {item.Id} is missing its path or media type.");
                }
                bool isRemote = IsRemote(item.Href);
                var absolutePath = isRemote
                    ? item.Href
                    : NormalizeLookupPath(item.Href.ToAbsolutePath(format.Paths.OpfAbsolutePath!));
                var manifestEntry = isRemote ? null : _entries.GetValueOrDefault(absolutePath);
                var contentType = ContentType.MimeTypeToContentType.GetValueOrDefault(item.MediaType, EpubContentType.Other);
                var linear = format.Opf.Spine.ItemRefs.FirstOrDefault(reference => reference.IdRef == item.Id)?.Linear ?? false;
                return new EpubPackageItem(
                    item.Id,
                    item.Href,
                    absolutePath,
                    item.MediaType,
                    contentType,
                    manifestEntry?.Length ?? 0,
                    item.Properties.ToArray(),
                    [],
                    linear
                )
                {
                    IsRemote = isRemote,
                    IsMissing = !isRemote && manifestEntry is null,
                    MediaOverlayId = item.MediaOverlay,
                };
            })
            .ToArray();
    }

    private static bool IsThere(EpubPackageItem item) => !item.IsRemote && !item.IsMissing;

    internal static bool IsRemote(string href)
    {
        int colon = href.IndexOf(':', StringComparison.Ordinal);
        return colon > 1 && href[..colon].All(one => char.IsAsciiLetterOrDigit(one) || one is '+' or '-' or '.');
    }

    // Of a refined element, or of the whole book.
    private string? GetProperty(string property, string? refined) =>
        Opf
            .Metadata.Metas.FirstOrDefault(meta =>
                meta.Property == property
                && (refined is null ? string.IsNullOrEmpty(meta.Refines) : meta.Refines?.Trim() == $"#{refined}")
            )
            ?.Text?.Trim();

    private BookSection[] CreateSections() =>
        [
            .. Spine.Select(item => new BookSection(item.AbsolutePath, item.MediaType)
            {
                IsLinear = item.Linear,
                IsFixedLayout = GetRendition(item).IsFixedLayout,
            }),
        ];

    private static BookNavigationItem[] ToNavigation(IEnumerable<EpubChapter> chapters) =>
        [
            .. chapters.Select(chapter => new BookNavigationItem(
                chapter.Title?.Trim() ?? "",
                string.IsNullOrEmpty(chapter.RelativePath) ? null : chapter.AbsolutePath,
                chapter.HashLocation,
                ToNavigation(chapter.SubChapters)
            )),
        ];

    private static List<EpubPackageItem> CreateSpine(EpubFormat format, IReadOnlyList<EpubPackageItem> manifest)
    {
        var byId = manifest.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var spine = new List<EpubPackageItem>();
        // Opf is always set by ReadFormat.
        foreach (var reference in format.Opf!.Spine.ItemRefs)
        {
            if (string.IsNullOrWhiteSpace(reference.IdRef) || !byId.TryGetValue(reference.IdRef, out var item))
            {
                throw new EpubParseException($"spine item {reference.IdRef ?? "<empty>"} is missing from the manifest.");
            }
            if (IsThere(item))
            {
                spine.Add(item with { SpineProperties = reference.Properties.ToArray(), Linear = reference.Linear });
            }
        }
        return spine.Count > 0 ? spine : throw new EpubParseException("none of the spine items is in the archive.");
    }

    private static void ValidatePackageStructure(EpubFormat format)
    {
        // Opf is always set by ReadFormat.
        if (format.Opf!.Manifest?.Items is null || format.Opf.Manifest.Items.Count == 0)
        {
            throw new EpubParseException("EPUB package has no manifest items.");
        }
        if (format.Opf.Spine?.ItemRefs is null || format.Opf.Spine.ItemRefs.Count == 0)
        {
            throw new EpubParseException("EPUB package has no spine items.");
        }
    }

    private static Dictionary<string, ZipArchiveEntry> ValidateAndIndexEntries(ZipArchive archive, EpubPackageOptions options)
    {
        if (archive.Entries.Count > options.MaxEntries)
        {
            throw new EpubParseException($"archive contains more than {options.MaxEntries} entries.");
        }

        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        // Some books have the names of their files as a URL has them. Such a file is found by its real name too, where no other has it.
        var unescaped = new List<(string Name, ZipArchiveEntry Entry)>();
        long totalExpandedBytes = 0;
        foreach (var entry in archive.Entries)
        {
            var normalizedPath = NormalizeEntryPath(entry.FullName, entry.FullName);
            if (Uri.UnescapeDataString(entry.FullName) is var name && name != entry.FullName)
                unescaped.Add((NormalizeEntryPath(entry.FullName, name), entry));
            if (!entries.TryAdd(normalizedPath, entry))
            {
                throw new EpubParseException($"archive contains duplicate path {normalizedPath}.");
            }

            if (entry.Length > options.MaxEntryBytes)
            {
                throw new EpubParseException($"file {normalizedPath} exceeds the per-entry size limit.");
            }

            try
            {
                totalExpandedBytes = checked(totalExpandedBytes + entry.Length);
            }
            catch (OverflowException exception)
            {
                throw new EpubParseException("archive expanded size is invalid.", exception);
            }
            if (totalExpandedBytes > options.MaxExpandedBytes)
            {
                throw new EpubParseException("archive exceeds the total expanded size limit.");
            }

            if (
                entry.Length > 0
                && (entry.CompressedLength == 0 || (double)entry.Length / entry.CompressedLength > options.MaxCompressionRatio)
            )
            {
                throw new EpubParseException($"file {normalizedPath} exceeds the compression ratio limit.");
            }
        }

        var files = entries
            .Where(pair => !string.IsNullOrEmpty(pair.Value.Name))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        foreach ((string name, ZipArchiveEntry entry) in unescaped)
        {
            if (!string.IsNullOrEmpty(entry.Name))
                files.TryAdd(name, entry);
        }

        return files;
    }

    private static void ValidateOptions(EpubPackageOptions options)
    {
        if (options.MaxEntries <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxEntries must be positive.");
        }
        if (options.MaxEntryBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxEntryBytes must be positive.");
        }
        if (options.MaxExpandedBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxExpandedBytes must be positive.");
        }
        if (!double.IsFinite(options.MaxCompressionRatio) || options.MaxCompressionRatio <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxCompressionRatio must be finite and positive.");
        }
    }

    internal static string NormalizeEntryPath(string path, string name)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0'))
        {
            throw new EpubParseException("archive contains an invalid empty path.");
        }

        name = name.Replace('\\', '/');
        if (name.StartsWith('/') || IsWindowsRooted(name))
        {
            throw new EpubParseException($"archive path {path} is absolute.");
        }
        return NormalizeSegments(name, path);
    }

    internal static string NormalizeLookupPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0'))
        {
            throw new EpubParseException("EPUB item path is invalid.");
        }

        var decoded = Uri.UnescapeDataString(path).Replace('\\', '/').TrimStart('/');
        if (IsWindowsRooted(decoded))
        {
            throw new EpubParseException($"EPUB item path {path} is absolute.");
        }
        return NormalizeSegments(decoded, path);
    }

    private static string NormalizeSegments(string path, string originalPath)
    {
        var segments = new List<string>();
        foreach (var segment in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }
            if (segment == "..")
            {
                throw new EpubParseException($"path {originalPath} traverses outside its archive location.");
            }
            segments.Add(segment);
        }

        if (segments.Count == 0)
        {
            throw new EpubParseException($"path {originalPath} is empty after normalization.");
        }
        return string.Join('/', segments);
    }

    private static bool IsWindowsRooted(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '/';

    private void AddExpandedBytes(int count) => Interlocked.Add(ref _expandedBytesRead, count);

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    // Gives no more of a file than the archive declares, which is what the limits were checked against.
    private sealed class CountingReadStream(Stream inner, long entryLength, Action<int> countBytes, Action release) : Stream
    {
        private bool _disposed;
        private long _position;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position
        {
            get => inner.Position;
            set => Seek(value, SeekOrigin.Begin);
        }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count)
        {
            return Count(inner.Read(buffer, offset, Limit(count)));
        }

        public override int Read(Span<byte> buffer)
        {
            return Count(inner.Read(buffer[..Limit(buffer.Length)]));
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            return Count(await inner.ReadAsync(buffer[..Limit(buffer.Length)], cancellationToken).ConfigureAwait(false));
        }

        public override int ReadByte()
        {
            if (_position >= entryLength)
            {
                return -1;
            }
            var value = inner.ReadByte();
            if (value >= 0)
                Count(1);
            return value;
        }

        public override long Seek(long offset, SeekOrigin origin) => _position = inner.Seek(offset, origin);

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                _disposed = true;
                if (disposing)
                {
                    try
                    {
                        inner.Dispose();
                    }
                    finally
                    {
                        release();
                    }
                }
            }
            base.Dispose(disposing);
        }

        private int Limit(int requestedCount) => (int)Math.Clamp(entryLength - _position, 0, requestedCount);

        private int Count(int count)
        {
            _position += count;
            countBytes(count);
            return count;
        }
    }
}
