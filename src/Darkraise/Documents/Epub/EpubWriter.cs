using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Format;
using Darkraise.Documents.Epub.Format.Writers;
using Darkraise.Documents.FictionBook;
using Darkraise.IO;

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

    // The names that are taken; null until one is asked for, and again when something was removed.
    private HashSet<string>? _paths;
    private IdentifierSet? _identifiers;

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
    /// <param name="filename">
    /// The path of the new file, which must not be the one the book is read from. A file that is there stays until the new one is
    /// whole, and is then replaced by it, so other names of it (hard links) keep the old one.
    /// </param>
    /// <param name="cancellationToken">Ends the writing.</param>
    /// <exception cref="Darkraise.Imaging.FileFormatException">A file of the book cannot be read.</exception>
    public static void Write(IBook book, string filename, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(book);
        ArgumentException.ThrowIfNullOrWhiteSpace(filename);
        FileReplacement.Write(filename, file => EpubConverter.Write(book, file, cancellationToken));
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

    /// <summary>Adds a file to the book.</summary>
    /// <param name="filename">Its path from the folder of the package document, not escaped.</param>
    /// <param name="content">What is in it.</param>
    /// <param name="type">What it is.</param>
    /// <exception cref="ArgumentException">
    /// The book has a file of that name, whatever the case of its letters, the name leads out of the book, or the type names no
    /// media type.
    /// </exception>
    public void AddFile(string filename, byte[] content, EpubContentType type)
    {
        ValidateFile(filename, content);
        ValidateType(type);
        AddFile(filename, content, type, ContentType.ContentTypeToMimeType[type]);
    }

    /// <summary>Adds a file to the book.</summary>
    /// <param name="filename">Its path from the folder of the package document, not escaped.</param>
    /// <param name="content">What is in it.</param>
    /// <param name="mediaType">Its media type, such as <c>text/css</c>.</param>
    /// <exception cref="ArgumentException">
    /// The book has a file of that name, whatever the case of its letters, the name leads out of the book, or the media type is not
    /// one that can be added.
    /// </exception>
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

    /// <summary>Adds a text to the book, in UTF-8.</summary>
    /// <param name="filename">Its path from the folder of the package document, not escaped.</param>
    /// <param name="content">The text.</param>
    /// <param name="type">What it is.</param>
    /// <exception cref="ArgumentException">
    /// The book has a file of that name, whatever the case of its letters, the name leads out of the book, or the type names no
    /// media type.
    /// </exception>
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
        string href = TakePath(filename, nameof(filename));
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

    /// <summary>Adds an author.</summary>
    /// <param name="author">The name, of which control characters that XML does not allow are left out.</param>
    public void AddAuthor(string author)
    {
        author = Clean(author);
        Opf.Metadata.Creators.Add(new OpfMetadataCreator { Text = author });
    }

    /// <summary>Adds a language of the book, the main one first.</summary>
    /// <param name="language">A BCP 47 tag such as <c>en</c>.</param>
    public void AddLanguage(string language)
    {
        ArgumentNullException.ThrowIfNull(language);
        language = LooseXml.Clean(language);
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
        author = Clean(author);
        foreach (var entity in Opf.Metadata.Creators.Where(e => e.Text == author).ToList())
        {
            Opf.Metadata.Creators.Remove(entity);
        }
    }

    public void RemoveTitle()
    {
        Opf.Metadata.Titles.Clear();
    }

    /// <summary>Gives the book one title in place of those it has.</summary>
    /// <param name="title">The title, of which control characters that XML does not allow are left out.</param>
    public void SetTitle(string title)
    {
        title = Clean(title);
        RemoveTitle();
        Opf.Metadata.Titles.Add(title);
    }

    /// <summary>Adds a document at the end of the book and of its table of contents.</summary>
    /// <param name="title">Its title in the table of contents, of which control characters that XML does not allow are left out.</param>
    /// <param name="html">The document, which has to be XHTML.</param>
    /// <param name="fileId">The name of its file without the ending; null for one that is made.</param>
    /// <returns>
    /// The chapter. Its <see cref="EpubChapter.Id"/> is <paramref name="fileId"/> where that is an identifier that XML allows and
    /// nothing else in the book has.
    /// </returns>
    /// <exception cref="ArgumentException">The book has a file of that name, or the name leads out of the book.</exception>
    public EpubChapter AddChapter(string title, string html, string? fileId = null)
    {
        title = Clean(title);
        ArgumentNullException.ThrowIfNull(html);
        fileId ??= CreateId();
        ArgumentException.ThrowIfNullOrWhiteSpace(fileId);
        string filename = fileId + ".html",
            href = TakePath(filename, nameof(fileId)),
            id = FictionBookNames.Identify(fileId, "chapter", Identifiers);
        var file = new EpubTextFile
        {
            AbsolutePath = filename,
            Href = href,
            ContentType = EpubContentType.Xhtml11,
            MimeType = ContentType.ContentTypeToMimeType[EpubContentType.Xhtml11],
            Content = Format.Constants.DefaultEncoding.GetBytes(html),
        };
        resources.Html.Add(file);

        var manifestItem = new OpfManifestItem
        {
            Id = id,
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
            Id = id,
            Title = title,
            RelativePath = file.AbsolutePath,
        };
    }

    /// <summary>
    /// Takes all documents and pictures but the cover out of the book, with the guide and what of the table of contents, the
    /// landmarks and the page list leads to them.
    /// </summary>
    public void ClearChapters()
    {
        var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
                if (Resolve(href.Path, opfPath) is { } path)
                    removed.Add(path);
            }

            Opf.Manifest.Items.Remove(item);
        }

        RemoveOverlaysOf(spineItems);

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
            if (Resolve(item.Href, opfPath) is { } path)
                removed.Add(path);
        }

        RemoveLinksTo(removed);
        (_paths, _identifiers) = (null, null);
    }

    private void RemoveOverlaysOf(List<OpfManifestItem> documents)
    {
        foreach (string id in documents.Select(item => item.MediaOverlay).OfType<string>().Distinct())
        {
            if (
                Opf.Manifest.Items.Any(item => item.MediaOverlay == id)
                || Opf.Manifest.Items.FirstOrDefault(item => item.Id == id) is not { } overlay
            )
                continue;
            Opf.Manifest.Items.Remove(overlay);
            if (resources.Other.FirstOrDefault(file => file.Href == overlay.Href) is { } resource)
                resources.Other.Remove(resource);
        }
    }

    private void RemoveLinksTo(HashSet<string> removed)
    {
        if (format.Ncx?.PageList is { } pages)
        {
            pages.PageTargets = [.. pages.PageTargets.Where(page => !IsRemoved(page.ContentSrc, ncxPath!))];
            // One without pages is not allowed.
            if (pages.PageTargets.Count == 0)
                format.Ncx.PageList = null;
        }

        if (format.Nav?.Body is not { Dom: { } body } navigation)
            return;
        XNamespace names = body.Name.Namespace;
        XName listName = names + NavElements.Ol,
            entryName = names + NavElements.Li,
            linkName = names + NavElements.A;
        var links = new Dictionary<XElement, List<XElement>>();
        foreach (XElement link in body.Descendants(names + NavElements.Nav).Descendants(linkName))
        {
            if (
                !IsRemoved((string?)link.Attribute("href"), navPath!)
                || link.Ancestors(entryName).FirstOrDefault() is not { } entry
            )
                continue;
            if (!links.TryGetValue(entry, out List<XElement>? own))
                links.Add(entry, own = []);
            own.Add(link);
        }

        if (links.Count == 0)
            return;
        _isNavigationChanged = true;
        var changes = new Dictionary<XElement, XNode[]>();
        // The last first, so that an entry comes after those under it.
        foreach (XElement entry in body.Descendants(entryName).Reverse().ToList())
        {
            bool isEmptied = RemoveEmptied(entry);
            if (!links.TryGetValue(entry, out List<XElement>? own) && !isEmptied)
                continue;
            if (entry.Elements(listName).Any(list => !changes.ContainsKey(list)))
            {
                foreach (XElement link in own ?? [])
                    changes.Add(link, [new XElement(names + NavElements.Span, link.Attribute("id"), link.Nodes())]);
            }
            // A heading without entries under it is not allowed.
            else if (
                own is not null
                || !entry.Descendants(linkName).Any(link => !changes.ContainsKey(link.Ancestors(entryName).First()))
            )
                changes.Add(entry, []);
        }

        foreach (XElement nav in body.Descendants(names + NavElements.Nav).ToList())
        {
            if (RemoveEmptied(nav))
                changes[nav] = [];
        }

        navigation.Navs = [.. navigation.Navs.Where(nav => nav.Dom is not { } dom || !changes.ContainsKey(dom))];
        TreeChanges.Apply(changes);

        // A list without entries is not allowed, nor a navigation without a list.
        bool RemoveEmptied(XElement parent)
        {
            bool isAny = false;
            foreach (XElement list in parent.Elements(listName))
            {
                if (!list.Elements(entryName).Any() || !list.Elements(entryName).All(changes.ContainsKey))
                    continue;
                changes.Add(list, []);
                isAny = true;
            }

            return isAny;
        }

        bool IsRemoved(string? url, string from) => Resolve(url, from) is { } path && removed.Contains(path);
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

        (_paths, _identifiers) = (null, null);
    }

    /// <summary>
    /// Gives the book another cover picture. Its file is called <c>cover</c>, with a number behind it where the book has such a
    /// file already.
    /// </summary>
    /// <param name="data">The file of the picture.</param>
    /// <param name="imageFormat">The format of the picture.</param>
    public void SetCover(byte[] data, ImageFormat imageFormat)
    {
        ArgumentNullException.ThrowIfNull(data);
        (string extension, EpubContentType type) = imageFormat switch
        {
            ImageFormat.Gif => (".gif", EpubContentType.ImageGif),
            ImageFormat.Jpeg => (".jpeg", EpubContentType.ImageJpeg),
            ImageFormat.Png => (".png", EpubContentType.ImagePng),
            ImageFormat.Svg => (".svg", EpubContentType.ImageSvg),
            _ => throw new ArgumentException($"Unsupported cover format: {imageFormat}", nameof(imageFormat)),
        };

        RemoveCover();
        string filename = "cover" + extension;
        for (int number = 2; !Paths.Add(Resolve(filename, opfPath)!); number++)
            filename = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"cover-{number}{extension}");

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
            Id = FictionBookNames.Identify(
                OpfManifest.ManifestItemCoverImageProperty,
                OpfManifest.ManifestItemCoverImageProperty,
                Identifiers
            ),
            Href = coverResource.Href,
            MediaType = coverResource.MimeType,
        };
        // EPUB 2 has no properties of a file.
        if (Opf.EpubVersion == EpubVersion.Epub2)
            Opf.Metadata.Metas.Add(new OpfMetadataMeta { Name = "cover", Text = coverItem.Id });
        else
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

    /// <summary>Writes the book to a file.</summary>
    /// <param name="filename">
    /// The path of the file, which may be the one the book was read from. A file that is there stays until the new one is whole,
    /// and is then replaced by it, so other names of it (hard links) keep the old one.
    /// </param>
    public void Write(string filename) => FileReplacement.Write(filename, Write);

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
        // Some books declare a file more than once, or one of those that are made here.
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "mimetype",
            Format.Constants.OcfPath,
            Unescape(opfPath),
        };
        archive.CreateEntry(opfPath.TrimStart('/'), OpfWriter.Format(Opf));

        if (format.Ncx != null)
        {
            // ncxPath is set whenever the format carries an NCX.
            archive.CreateEntry(Unescape(ncxPath!), NcxWriter.Format(format.Ncx));
            written.Add(Unescape(ncxPath!));
        }

        string? navigation = navPath != null && (_isNavigationChanged || Opf.Dom is null) ? Unescape(navPath) : null;
        if (navigation is not null)
            written.Add(navigation);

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
            string name = Unescape(PathExt.Combine(relativePath, file.Href));
            if (written.Add(name))
            {
                archive.CreateEntry(name, file.Content);
            }
        }

        if (navigation is not null)
        {
            archive.CreateEntry(navigation, WriteNavigation());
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

    // The paths of all files, as a reader compares them.
    private HashSet<string> Paths =>
        _paths ??= new HashSet<string>(
            Opf.Manifest.Items.Select(item => Resolve(item.Href, opfPath))
                .Concat(
                    new[] { "mimetype", Format.Constants.OcfPath, opfPath, ncxPath, navPath }.Select(path => Resolve(path, ""))
                )
                .OfType<string>(),
            StringComparer.OrdinalIgnoreCase
        );

    private IdentifierSet Identifiers
    {
        get
        {
            if (_identifiers is not null)
                return _identifiers;
            _identifiers = new IdentifierSet(StringComparer.Ordinal);
            IEnumerable<string?> others =
                Opf.Dom?.DescendantsAndSelf()
                    .Where(element => element.Name != OpfElements.Item && element.Name != OpfElements.ItemRef)
                    .Select(element => ((string?)element.Attribute("id"))?.Trim())
                ?? Opf.Metadata.Identifiers.Select(identifier => identifier.Id);
            foreach (
                string id in others
                    .Concat(Opf.Manifest.Items.Select(item => item.Id))
                    .Concat(Opf.Spine.ItemRefs.Select(item => item.Id))
                    .OfType<string>()
            )
                _identifiers.TryTake(id);
            return _identifiers;
        }
    }

    // The address of a new file, whose name is taken from now on.
    private string TakePath(string filename, string argument)
    {
        string href = PathExt.Escape(filename);
        if (Resolve(href, opfPath) is not { } path)
            throw new ArgumentException($"'{filename}' is no path inside the book.", argument);
        return Paths.Add(path) ? href : throw new ArgumentException($"The book has a file '{path}' already.", argument);
    }

    // The path of a file that is linked to; null for the same file, for one that is not in the book and for no path at all.
    private static string? Resolve(string? url, string from)
    {
        string path = url?.Split('#')[0].Trim() ?? "";
        if (path.Length == 0 || EpubPackage.IsRemote(path))
            return null;
        try
        {
            return EpubPackage.NormalizeLookupPath(path.ToAbsolutePath(from));
        }
        catch (Exception exception) when (exception is EpubParseException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string Clean(string? text, [CallerArgumentExpression(nameof(text))] string? argument = null)
    {
        string clean = LooseXml.Clean(text ?? "");
        return string.IsNullOrWhiteSpace(clean) ? throw new ArgumentNullException(argument) : clean;
    }

    // Names in the archive are not escaped, as those in a URL are.
    private static string Unescape(string path) => EpubPackage.NormalizeLookupPath(path);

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
