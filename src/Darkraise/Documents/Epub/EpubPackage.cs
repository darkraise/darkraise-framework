using System.IO.Compression;
using System.Text;
using System.Xml;
using Darkraise.Documents.Epub.Format;
using Darkraise.Documents.Epub.Format.Readers;

namespace Darkraise.Documents.Epub;

public sealed class EpubPackage : IDisposable
{
    private readonly ZipArchive _archive;
    private readonly Dictionary<string, ZipArchiveEntry> _entries;
    private readonly SemaphoreSlim _readLease = new(1, 1);
    private bool _disposed;
    private long _expandedBytesRead;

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
            if (_entries.ContainsKey("META-INF/encryption.xml"))
            {
                throw new EpubParseException("encrypted publications are not supported.");
            }
            Format = ReadFormat(_archive);
            ValidatePackageStructure(Format);
            Manifest = CreateManifest(Format);
            ReadingOrder = CreateReadingOrder(Format, Manifest);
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
    public IReadOnlyList<EpubPackageItem> Manifest { get; }
    public IReadOnlyList<EpubPackageItem> ReadingOrder { get; }
    public IReadOnlyList<EpubChapter> TableOfContents { get; }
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

    public Stream OpenItem(string absolutePath)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(absolutePath);

        var normalizedPath = NormalizeLookupPath(absolutePath);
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
                entry.Open(),
                entry.Length,
                LimitReadCount,
                AddExpandedBytes,
                () => _readLease.Release()
            );
        }
        catch
        {
            _readLease.Release();
            throw;
        }
    }

    public byte[] ReadItem(string absolutePath)
    {
        using var stream = OpenItem(absolutePath);
        using var output = new MemoryStream();
        stream.CopyTo(output);
        return output.ToArray();
    }

    public string ReadText(string absolutePath)
    {
        var content = ReadItem(absolutePath).TrimEncodingPreamble();
        return global::Darkraise.Documents.Epub.Format.Constants.DefaultEncoding.GetString(content);
    }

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
        foreach (var item in Manifest)
        {
            var legacyAbsolutePath = item.Href.ToAbsolutePath(OpfPath);
            var content = ReadItem(item.AbsolutePath);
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
                    resources.Images.Add((EpubByteFile)file);
                    break;
                case EpubContentType.FontTruetype:
                case EpubContentType.FontOpentype:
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

    private static EpubFormat ReadFormat(ZipArchive archive)
    {
        var format = new EpubFormat
        {
            Ocf = OcfReader.Read(archive.LoadXml(global::Darkraise.Documents.Epub.Format.Constants.OcfPath)),
        };
        format.Paths.OcfAbsolutePath = global::Darkraise.Documents.Epub.Format.Constants.OcfPath;
        format.Paths.OpfAbsolutePath =
            format.Ocf.RootFilePath ?? throw new EpubParseException("Epub OCF doesn't specify a root file.");
        format.Opf = OpfReader.Read(archive.LoadXml(format.Paths.OpfAbsolutePath));

        var navPath = format.Opf.FindNavPath();
        if (navPath != null)
        {
            format.Paths.NavAbsolutePath = navPath.ToAbsolutePath(format.Paths.OpfAbsolutePath);
            format.Nav = NavReader.Read(archive.LoadHtml(format.Paths.NavAbsolutePath));
        }

        var ncxPath = format.Opf.FindNcxPath();
        if (ncxPath != null)
        {
            format.Paths.NcxAbsolutePath = ncxPath.ToAbsolutePath(format.Paths.OpfAbsolutePath);
            format.Ncx = NcxReader.Read(archive.LoadXml(format.Paths.NcxAbsolutePath));
        }
        return format;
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
                var absolutePath = NormalizeLookupPath(item.Href.ToAbsolutePath(format.Paths.OpfAbsolutePath!));
                if (!_entries.TryGetValue(absolutePath, out var manifestEntry))
                {
                    throw new EpubParseException($"manifest file {absolutePath} not found in archive.");
                }
                var contentType = ContentType.MimeTypeToContentType.GetValueOrDefault(item.MediaType, EpubContentType.Other);
                var linear = format.Opf.Spine.ItemRefs.FirstOrDefault(reference => reference.IdRef == item.Id)?.Linear ?? false;
                return new EpubPackageItem(
                    item.Id,
                    item.Href,
                    absolutePath,
                    item.MediaType,
                    contentType,
                    manifestEntry.Length,
                    item.Properties.ToArray(),
                    [],
                    linear
                );
            })
            .ToArray();
    }

    private static List<EpubPackageItem> CreateReadingOrder(EpubFormat format, IReadOnlyList<EpubPackageItem> manifest)
    {
        var byId = manifest.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var readingOrder = new List<EpubPackageItem>();
        // Opf is always set by ReadFormat.
        foreach (var reference in format.Opf!.Spine.ItemRefs)
        {
            if (string.IsNullOrWhiteSpace(reference.IdRef) || !byId.TryGetValue(reference.IdRef, out var item))
            {
                throw new EpubParseException($"spine item {reference.IdRef ?? "<empty>"} is missing from the manifest.");
            }
            if (reference.Linear)
            {
                readingOrder.Add(item with { SpineProperties = reference.Properties.ToArray() });
            }
        }
        return readingOrder;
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
        long totalExpandedBytes = 0;
        foreach (var entry in archive.Entries)
        {
            var normalizedPath = NormalizeEntryPath(entry.FullName);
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

        return entries
            .Where(pair => !string.IsNullOrEmpty(pair.Value.Name))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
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

    private static string NormalizeEntryPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0'))
        {
            throw new EpubParseException("archive contains an invalid empty path.");
        }

        var decoded = Uri.UnescapeDataString(path).Replace('\\', '/');
        if (decoded.StartsWith('/') || IsWindowsRooted(decoded))
        {
            throw new EpubParseException($"archive path {path} is absolute.");
        }
        return NormalizeSegments(decoded, path);
    }

    private static string NormalizeLookupPath(string path)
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

    private int LimitReadCount(int requestedCount)
    {
        var remaining = Options.MaxExpandedBytes - ExpandedBytesRead;
        if (remaining <= 0)
        {
            throw new EpubParseException("package exceeded the aggregate expanded byte limit.");
        }
        return (int)Math.Min(requestedCount, remaining);
    }

    private void AddExpandedBytes(int count) => Interlocked.Add(ref _expandedBytesRead, count);

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private sealed class CountingReadStream(
        Stream inner,
        long entryLength,
        Func<int, int> limitReadCount,
        Action<int> countBytes,
        Action release
    ) : Stream
    {
        private bool _disposed;
        private long _entryBytesRead;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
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
            if (_entryBytesRead >= entryLength)
            {
                return -1;
            }
            limitReadCount(1);
            var value = inner.ReadByte();
            if (value >= 0)
                Count(1);
            return value;
        }

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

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

        private int Limit(int requestedCount)
        {
            if (requestedCount == 0 || _entryBytesRead >= entryLength)
            {
                return 0;
            }
            return limitReadCount(requestedCount);
        }

        private int Count(int count)
        {
            _entryBytesRead += count;
            countBytes(count);
            return count;
        }
    }
}
