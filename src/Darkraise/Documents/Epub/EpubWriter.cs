using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Format;
using Darkraise.Documents.Epub.Format.Writers;

namespace Darkraise.Documents.Epub;

public enum ImageFormat
{
    Gif,
    Png,
    Jpeg,
    Svg,
}

public class EpubWriter
{
    private readonly string opfPath = "EPUB/package.opf";
    private readonly string? ncxPath = "EPUB/toc.ncx";
    private readonly string? navPath;
    private bool _isNavigationChanged;

    // The package document as it was read, which tells whether the book was changed.
    private readonly string? _before;

    private readonly EpubFormat format;
    private readonly EpubResources resources;

    // Both constructors guarantee format.Opf is set.
    private OpfDocument Opf => format.Opf!;

    public EpubWriter()
    {
        var opf = new OpfDocument
        {
            UniqueIdentifier = Format.Constants.DefaultOpfUniqueIdentifier,
            EpubVersion = EpubVersion.Epub3,
        };
        opf.Metadata.Identifiers.Add(
            new OpfMetadataIdentifier
            {
                Id = Format.Constants.DefaultOpfUniqueIdentifier,
                Scheme = "uuid",
                Text = $"urn:uuid:{Guid.NewGuid():D}",
            }
        );
        opf.Metadata.Dates.Add(new OpfMetadataDate { Text = DateTimeOffset.UtcNow.ToString("o") });
        opf.Manifest.Items.Add(
            new OpfManifestItem
            {
                Id = "ncx",
                Href = "toc.ncx",
                MediaType = ContentType.ContentTypeToMimeType[EpubContentType.DtbookNcx],
            }
        );
        opf.Spine.Toc = "ncx";
        var navItem = new OpfManifestItem
        {
            Id = "nav",
            Href = "nav.xhtml",
            MediaType = ContentType.ContentTypeToMimeType[EpubContentType.Xhtml11],
        };
        navItem.Properties.Add("nav");
        opf.Manifest.Items.Add(navItem);
        navPath = "EPUB/nav.xhtml";

        format = new EpubFormat
        {
            Opf = opf,
            Nav = new NavDocument(),
            Ncx = new NcxDocument(),
        };

        XNamespace html = Format.Constants.XhtmlNamespace;
        format.Nav.Head.Dom = new XElement(html + NavElements.Head, new XElement(html + NavElements.Title));
        format.Nav.Body.Dom = new XElement(
            html + NavElements.Body,
            new XElement(
                html + NavElements.Nav,
                new XAttribute(NavNav.Attributes.Type, NavNav.Attributes.TypeValues.Toc),
                new XElement(html + NavElements.Ol)
            )
        );

        resources = new EpubResources();
    }

    public EpubWriter(EpubBook book)
    {
        ArgumentNullException.ThrowIfNull(book);

        if (book.Format?.Opf == null)
        {
            throw new ArgumentException("book opf instance == null", nameof(book));
        }

        format = book.Format;
        resources = book.Resources;

        // The EPUB reader rejects a book without an OCF root file.
        opfPath = format.Ocf!.RootFilePath!;
        ncxPath = Opf.FindNcxPath();

        if (ncxPath != null)
        {
            // Remove NCX file from the resources - Write() will format a new one.
            resources.Other = resources.Other.Where(e => e.Href != ncxPath).ToList();

            ncxPath = ncxPath.ToAbsolutePath(opfPath);
        }

        navPath = format.Paths.NavAbsolutePath;
        _before = OpfWriter.Format(Opf);
    }

    public static void Write(EpubBook book, string filename)
    {
        ArgumentNullException.ThrowIfNull(book);

        if (string.IsNullOrWhiteSpace(filename))
        {
            throw new ArgumentNullException(nameof(filename));
        }

        var writer = new EpubWriter(book);
        writer.Write(filename);
    }

    public static void Write(EpubBook book, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(book);

        ArgumentNullException.ThrowIfNull(stream);

        var writer = new EpubWriter(book);
        writer.Write(stream);
    }

    /// <summary>Writes a book of any format as an EPUB 3.</summary>
    /// <param name="book">The book, whose files and paths are kept.</param>
    /// <param name="filename">The path of the new file, which must not be the one the book is read from.</param>
    /// <param name="cancellationToken">Ends the writing.</param>
    /// <exception cref="Darkraise.Imaging.FileFormatException">A file of the book cannot be read.</exception>
    public static void Write(IBook book, string filename, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentException.ThrowIfNullOrWhiteSpace(filename);
        FileStream file = File.Create(filename);
        try
        {
            using (file)
                EpubConverter.Write(book, file, cancellationToken);
        }
        catch
        {
            // Half a book is none.
            File.Delete(filename);
            throw;
        }
    }

    /// <summary>Writes a book of any format as an EPUB 3.</summary>
    /// <param name="book">The book, whose files and paths are kept.</param>
    /// <param name="stream">Gets the archive.</param>
    /// <param name="cancellationToken">Ends the writing.</param>
    /// <exception cref="Darkraise.Imaging.FileFormatException">A file of the book cannot be read.</exception>
    public static void Write(IBook book, Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentNullException.ThrowIfNull(stream);
        EpubConverter.Write(book, stream, cancellationToken);
    }

    /// <summary>
    /// Clones the book instance by writing and reading it from memory.
    /// </summary>
    /// <param name="book"></param>
    /// <returns></returns>
    public static EpubBook MakeCopy(EpubBook book)
    {
        using var stream = new MemoryStream();
        var writer = new EpubWriter(book);
        writer.Write(stream);
        stream.Seek(0, SeekOrigin.Begin);
        var epub = EpubReader.Read(
            stream,
            false,
            options: new EpubPackageOptions(int.MaxValue, long.MaxValue, long.MaxValue, double.MaxValue)
        );
        return epub;
    }

    public void AddFile(string filename, byte[] content, EpubContentType type)
    {
        ValidateFile(filename, content);
        ValidateType(type);
        AddFile(filename, content, type, ContentType.ContentTypeToMimeType[type]);
    }

    public void AddFile(string filename, byte[] content, string mediaType)
    {
        ValidateFile(filename, content);
        ValidateMediaType(mediaType);

        var type = EpubContentType.Other;
        foreach (var pair in ContentType.MimeTypeToContentType)
        {
            if (System.Text.Ascii.EqualsIgnoreCase(pair.Key, mediaType))
            {
                type = pair.Value;
                break;
            }
        }

        if (type == EpubContentType.DtbookNcx)
        {
            throw new ArgumentException(NcxRefusal, nameof(mediaType));
        }

        AddFile(filename, content, type, mediaType);
    }

    public void AddFile(string filename, string content, EpubContentType type)
    {
        AddFile(filename, Format.Constants.DefaultEncoding.GetBytes(content), type);
    }

    private const string NcxRefusal = "An NCX cannot be added: the writer generates the NCX.";

    private static void ValidateFile(string filename, byte[] content)
    {
        if (string.IsNullOrWhiteSpace(filename))
        {
            throw new ArgumentNullException(nameof(filename));
        }

        ArgumentNullException.ThrowIfNull(content);
    }

    private static void ValidateType(EpubContentType type)
    {
        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, "Undefined EPUB content type.");
        }

        if (type == EpubContentType.Other)
        {
            throw new ArgumentException(
                "Other names no media type: add the file with AddFile(string, byte[], string) and its media type.",
                nameof(type)
            );
        }

        if (type == EpubContentType.DtbookNcx)
        {
            throw new ArgumentException(NcxRefusal, nameof(type));
        }
    }

    private static void ValidateMediaType(string mediaType)
    {
        ArgumentNullException.ThrowIfNull(mediaType);

        var slash = mediaType.IndexOf('/', StringComparison.Ordinal);
        var malformed =
            slash <= 0
            || slash == mediaType.Length - 1
            || mediaType.IndexOf('/', slash + 1) >= 0
            || mediaType.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c == ';');
        if (malformed)
        {
            throw new ArgumentException($"'{mediaType}' is not a media type of the form type/subtype.", nameof(mediaType));
        }
    }

    private void AddFile(string filename, byte[] content, EpubContentType type, string mediaType)
    {
        string href = PathExt.Escape(filename);
        var file = new EpubByteFile
        {
            AbsolutePath = filename,
            Href = href,
            ContentType = type,
            MimeType = mediaType,
            Content = content,
        };

        switch (type)
        {
            case EpubContentType.Css:
                resources.Css.Add(file.ToTextFile());
                break;

            case EpubContentType.FontOpentype:
            case EpubContentType.FontTruetype:
            case EpubContentType.FontWoff:
            case EpubContentType.FontWoff2:
                resources.Fonts.Add(file);
                break;

            case EpubContentType.ImageGif:
            case EpubContentType.ImageJpeg:
            case EpubContentType.ImagePng:
            case EpubContentType.ImageSvg:
            case EpubContentType.ImageWebp:
                resources.Images.Add(file);
                break;

            case EpubContentType.Xml:
            case EpubContentType.Xhtml11:
            case EpubContentType.Other:
            case EpubContentType.Dtbook:
            case EpubContentType.Oeb1Document:
            case EpubContentType.Oeb1Css:
            case EpubContentType.AudioMpeg:
            case EpubContentType.AudioMp4:
            case EpubContentType.AudioOpus:
            case EpubContentType.Smil:
            case EpubContentType.Script:
                resources.Other.Add(file);
                break;

            case EpubContentType.DtbookNcx:
                throw new ArgumentException(NcxRefusal, nameof(type));

            default:
                throw new ArgumentOutOfRangeException(nameof(type), type, "Undefined EPUB content type.");
        }

        Opf.Manifest.Items.Add(
            new OpfManifestItem
            {
                Id = CreateId(),
                Href = href,
                MediaType = mediaType,
            }
        );
    }

    public void AddAuthor(string author)
    {
        if (string.IsNullOrWhiteSpace(author))
        {
            throw new ArgumentNullException(nameof(author));
        }

        Opf.Metadata.Creators.Add(new OpfMetadataCreator { Text = author });
    }

    /// <summary>Adds a language of the book, the main one first.</summary>
    /// <param name="language">A BCP 47 tag such as <c>en</c>.</param>
    public void AddLanguage(string language)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(language);
        Opf.Metadata.Languages.Add(language);
    }

    /// <summary>Takes all languages away.</summary>
    public void ClearLanguages() => Opf.Metadata.Languages.Clear();

    public void ClearAuthors()
    {
        Opf.Metadata.Creators.Clear();
    }

    public void RemoveAuthor(string author)
    {
        if (string.IsNullOrWhiteSpace(author))
        {
            throw new ArgumentNullException(nameof(author));
        }

        foreach (var entity in Opf.Metadata.Creators.Where(e => e.Text == author).ToList())
        {
            Opf.Metadata.Creators.Remove(entity);
        }
    }

    public void RemoveTitle()
    {
        Opf.Metadata.Titles.Clear();
    }

    public void SetTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentNullException(nameof(title));
        }

        RemoveTitle();
        Opf.Metadata.Titles.Add(title);
    }

    public EpubChapter AddChapter(string title, string html, string? fileId = null)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentNullException(nameof(title));
        }

        ArgumentNullException.ThrowIfNull(html);

        fileId ??= CreateId();
        var file = new EpubTextFile
        {
            AbsolutePath = fileId + ".html",
            Href = fileId + ".html",
            ContentType = EpubContentType.Xhtml11,
            MimeType = ContentType.ContentTypeToMimeType[EpubContentType.Xhtml11],
            Content = Format.Constants.DefaultEncoding.GetBytes(html),
        };
        resources.Html.Add(file);

        var manifestItem = new OpfManifestItem
        {
            Id = fileId,
            Href = file.Href,
            MediaType = file.MimeType,
        };
        Opf.Manifest.Items.Add(manifestItem);

        var spineItem = new OpfSpineItemRef { IdRef = manifestItem.Id, Linear = true };
        Opf.Spine.ItemRefs.Add(spineItem);

        string path = file.Href.ToAbsolutePath(opfPath);
        if (FindNavTocOl() is { } list)
        {
            XNamespace names = list.Name.Namespace;
            list.Add(
                new XElement(
                    names + NavElements.Li,
                    new XElement(
                        names + NavElements.A,
                        new XAttribute("href", PathExt.MakeRelative(navPath ?? opfPath, path)),
                        title
                    )
                )
            );
            _isNavigationChanged = true;
        }

        format.Ncx?.NavMap.NavPoints.Add(
            new NcxNavPoint
            {
                Id = CreateId(),
                NavLabelText = title,
                ContentSrc = PathExt.MakeRelative(ncxPath ?? opfPath, path),
                PlayOrder = (GetAll(format.Ncx.NavMap.NavPoints).Max(point => point.PlayOrder) ?? 0) + 1,
            }
        );

        return new EpubChapter
        {
            Id = fileId,
            Title = title,
            RelativePath = file.AbsolutePath,
        };
    }

    public void ClearChapters()
    {
        // The table of contents is written again, also where it is a chapter too.
        var spineItems = Opf
            .Spine.ItemRefs.Select(spine => Opf.Manifest.Items.Single(e => e.Id == spine.IdRef))
            .Where(item => !item.Properties.Contains("nav"))
            .Distinct()
            .ToList();
        var otherItems = Opf.Manifest.Items.Where(e => !spineItems.Contains(e)).ToList();

        foreach (var item in spineItems)
        {
            var href = new Href(item.Href);
            if (otherItems.All(e => new Href(e.Href).Path != href.Path))
            {
                // The HTML file is not referenced by anything outside spine item, thus can be removed from the archive.
                if (resources.Html.FirstOrDefault(e => e.Href == href.Path) is { } file)
                    resources.Html.Remove(file);
            }

            Opf.Manifest.Items.Remove(item);
        }

        Opf.Spine.ItemRefs.Clear();
        Opf.Guide = null;
        format.Ncx?.NavMap.NavPoints.Clear();
        if (FindNavTocOl() is { } list)
        {
            list.Descendants().Remove();
            _isNavigationChanged = true;
        }

        // Remove all images except the cover.
        // I can't think of a case where this is a bad idea.
        var coverPath = Opf.FindCoverPath();
        // Every manifest item this assembly creates has a media type.
        foreach (
            var item in Opf
                .Manifest.Items.Where(e => e.MediaType!.StartsWith("image/", StringComparison.Ordinal) && e.Href != coverPath)
                .ToList()
        )
        {
            Opf.Manifest.Items.Remove(item);

            if (resources.Images.FirstOrDefault(e => e.Href == new Href(item.Href).Path) is { } image)
                resources.Images.Remove(image);
        }
    }

    public void RemoveCover()
    {
        var path = Opf.FindAndRemoveCover();
        if (path == null)
        {
            return;
        }

        var resource = resources.Images.SingleOrDefault(e => e.Href == path);
        if (resource != null)
        {
            resources.Images.Remove(resource);
        }
    }

    public void SetCover(byte[] data, ImageFormat imageFormat)
    {
        ArgumentNullException.ThrowIfNull(data);

        RemoveCover();

        string filename;
        EpubContentType type;

        switch (imageFormat)
        {
            case ImageFormat.Gif:
                filename = "cover.gif";
                type = EpubContentType.ImageGif;
                break;
            case ImageFormat.Jpeg:
                filename = "cover.jpeg";
                type = EpubContentType.ImageJpeg;
                break;
            case ImageFormat.Png:
                filename = "cover.png";
                type = EpubContentType.ImagePng;
                break;
            case ImageFormat.Svg:
                filename = "cover.svg";
                type = EpubContentType.ImageSvg;
                break;
            default:
                throw new ArgumentException($"Unsupported cover format: {imageFormat}", nameof(imageFormat));
        }

        var coverResource = new EpubByteFile
        {
            AbsolutePath = filename,
            Href = filename,
            ContentType = type,
            MimeType = ContentType.ContentTypeToMimeType[type],
            Content = data,
        };
        resources.Images.Add(coverResource);

        var coverItem = new OpfManifestItem
        {
            Id = OpfManifest.ManifestItemCoverImageProperty,
            Href = coverResource.Href,
            MediaType = coverResource.MimeType,
        };
        coverItem.Properties.Add(OpfManifest.ManifestItemCoverImageProperty);
        Opf.Manifest.Items.Add(coverItem);
    }

    public byte[] Write()
    {
        var stream = new MemoryStream();
        Write(stream);
        stream.Seek(0, SeekOrigin.Begin);
        return stream.ReadToEnd();
    }

    public void Write(string filename)
    {
        using var file = File.Create(filename);
        Write(file);
    }

    public void Write(Stream stream)
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create, true);
        archive.CreateEntry(
            "mimetype",
            Format.Constants.DefaultEncoding.GetBytes(MimeTypeWriter.Format()),
            CompressionLevel.NoCompression
        );
        archive.CreateEntry(Format.Constants.OcfPath, OcfWriter.Format(opfPath));
        Complete();
        archive.CreateEntry(opfPath, OpfWriter.Format(Opf));

        if (format.Ncx != null)
        {
            // ncxPath is set whenever the format carries an NCX.
            archive.CreateEntry(Unescape(ncxPath!), NcxWriter.Format(format.Ncx));
        }

        var allFiles = new[]
        {
            resources.Html.Cast<EpubFile>(),
            resources.Css,
            resources.Images,
            resources.Fonts,
            resources.Other,
        }.SelectMany(collection => collection as EpubFile[] ?? collection.ToArray());
        var relativePath = PathExt.GetDirectoryPath(opfPath);
        foreach (var file in allFiles)
        {
            var absolutePath = PathExt.Combine(relativePath, file.Href);
            if (absolutePath != navPath || !_isNavigationChanged)
            {
                archive.CreateEntry(Unescape(absolutePath), file.Content);
            }
        }

        if (navPath != null && (_isNavigationChanged || Opf.Dom is null))
        {
            archive.CreateEntry(Unescape(navPath), WriteNavigation());
        }
    }

    // Adds what a book must have, and says when it was written.
    private void Complete()
    {
        if (Opf.Dom is null)
        {
            if (Opf.Metadata.Titles.Count == 0)
                Opf.Metadata.Titles.Add("Untitled");
            // The tag of a language that is not known.
            if (Opf.Metadata.Languages.Count == 0)
                Opf.Metadata.Languages.Add("und");
            if (format.Nav?.Head.Dom?.Elements().FirstOrDefault() is { } title)
                title.Value = Opf.Metadata.Titles[0];
            if (format.Ncx is { } ncx)
            {
                ncx.DocTitle = Opf.Metadata.Titles[0];
                if (ncx.Meta.Count == 0)
                    ncx.Meta.Add(new NcxMeta { Name = "dtb:uid", Content = Opf.Metadata.Identifiers[0].Text });
            }
        }

        if (Opf.EpubVersion != EpubVersion.Epub3)
            return;
        const string Modified = "dcterms:modified";
        string now = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        if (
            Opf.Metadata.Metas.FirstOrDefault(meta => meta.Property == Modified && string.IsNullOrEmpty(meta.Refines)) is
            { } known
        )
        {
            if (_isNavigationChanged || OpfWriter.Format(Opf) != _before)
                known.Text = now;
        }
        else
            Opf.Metadata.Metas.Add(new OpfMetadataMeta { Property = Modified, Text = now });
    }

    private string WriteNavigation()
    {
        XElement head = format.Nav!.Head.Dom!,
            body = format.Nav.Body.Dom!;
        XElement root =
            body.Document?.Root
            ?? new XElement(
                Format.Constants.XhtmlNamespace + NavElements.Html,
                new XAttribute(XNamespace.Xmlns + "epub", Format.Constants.OpsNamespace),
                head,
                body
            );
        return $"{Format.Constants.XmlDeclaration}\n{Format.Constants.Html5Doctype}\n{root}";
    }

    // Names in the archive are not escaped, as those in a URL are.
    private static string Unescape(string path) => Uri.UnescapeDataString(path).TrimStart('/');

    // An identifier may not begin with a digit.
    private static string CreateId() => $"id-{Guid.NewGuid():N}";

    private static IEnumerable<NcxNavPoint> GetAll(IEnumerable<NcxNavPoint> points) =>
        points.SelectMany(point => GetAll(point.NavPoints).Prepend(point));

    private XElement? FindNavTocOl()
    {
        if (format.Nav == null)
        {
            return null;
        }

        // A nav parsed by NavReader or built by the constructor always has Dom.
        var ns = format.Nav.Body.Dom!.Name.Namespace;
        var element = format
            .Nav.Body.Dom.Descendants(ns + NavElements.Nav)
            .SingleOrDefault(e => (string?)e.Attribute(NavNav.Attributes.Type) == NavNav.Attributes.TypeValues.Toc)
            ?.Element(ns + NavElements.Ol);

        return element ?? throw new EpubWriteException(@"Missing ol: <nav type=""toc""><ol/></nav>");
    }
}
