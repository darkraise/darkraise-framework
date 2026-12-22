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

    private readonly EpubFormat format;
    private readonly EpubResources resources;

    // Both constructors guarantee format.Opf is set.
    private OpfDocument Opf => format.Opf!;

    public EpubWriter()
    {
        var opf = new OpfDocument { UniqueIdentifier = Guid.NewGuid().ToString("D"), EpubVersion = EpubVersion.Epub3 };

        opf.UniqueIdentifier = Format.Constants.DefaultOpfUniqueIdentifier;
        opf.Metadata.Identifiers.Add(
            new OpfMetadataIdentifier
            {
                Id = Format.Constants.DefaultOpfUniqueIdentifier,
                Scheme = "uuid",
                Text = Guid.NewGuid().ToString("D"),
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

        format = new EpubFormat
        {
            Opf = opf,
            Nav = new NavDocument(),
            Ncx = new NcxDocument(),
        };

        format.Nav.Head.Dom = new XElement(NavElements.Head);
        format.Nav.Body.Dom = new XElement(
            NavElements.Body,
            new XElement(
                NavElements.Nav,
                new XAttribute(NavNav.Attributes.Type, NavNav.Attributes.TypeValues.Toc),
                new XElement(NavElements.Ol)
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
        var file = new EpubByteFile
        {
            AbsolutePath = filename,
            Href = filename,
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
                resources.Fonts.Add(file);
                break;

            case EpubContentType.ImageGif:
            case EpubContentType.ImageJpeg:
            case EpubContentType.ImagePng:
            case EpubContentType.ImageSvg:
                resources.Images.Add(file);
                break;

            case EpubContentType.Xml:
            case EpubContentType.Xhtml11:
            case EpubContentType.Other:
            case EpubContentType.Dtbook:
            case EpubContentType.Oeb1Document:
            case EpubContentType.Oeb1Css:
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
                Id = Guid.NewGuid().ToString("N"),
                Href = filename,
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

        fileId ??= Guid.NewGuid().ToString("N");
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

        FindNavTocOl()?.Add(new XElement(NavElements.Li, new XElement(NavElements.A, new XAttribute("href", file.Href), title)));

        format.Ncx?.NavMap.NavPoints.Add(
            new NcxNavPoint
            {
                Id = Guid.NewGuid().ToString("N"),
                NavLabelText = title,
                ContentSrc = file.Href,
                PlayOrder = format.Ncx.NavMap.NavPoints.Count > 0 ? format.Ncx.NavMap.NavPoints.Max(e => e.PlayOrder) : 1,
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
        var spineItems = Opf.Spine.ItemRefs.Select(spine => Opf.Manifest.Items.Single(e => e.Id == spine.IdRef));
        var otherItems = Opf.Manifest.Items.Where(e => !spineItems.Contains(e)).ToList();

        foreach (var item in spineItems)
        {
            var href = new Href(item.Href);
            if (otherItems.All(e => new Href(e.Href).Path != href.Path))
            {
                // The HTML file is not referenced by anything outside spine item, thus can be removed from the archive.
                var file = resources.Html.Single(e => e.Href == href.Path);
                resources.Html.Remove(file);
            }

            Opf.Manifest.Items.Remove(item);
        }

        Opf.Spine.ItemRefs.Clear();
        Opf.Guide = null;
        format.Ncx?.NavMap.NavPoints.Clear();
        FindNavTocOl()?.Descendants().Remove();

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

            var image = resources.Images.Single(e => e.Href == new Href(item.Href).Path);
            resources.Images.Remove(image);
        }
    }

    //public void InsertChapter(string title, string html, int index, EpubChapter parent = null)
    //{
    //    throw new NotImplementedException("Implement me!");
    //}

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
        archive.CreateEntry(opfPath, OpfWriter.Format(Opf));

        if (format.Ncx != null)
        {
            // ncxPath is set whenever the format carries an NCX.
            archive.CreateEntry(ncxPath!, NcxWriter.Format(format.Ncx));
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
            archive.CreateEntry(absolutePath, file.Content);
        }
    }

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

    // Old code to add toc.ncx
    /*
        if (opf.Spine.Toc != null)
        {
            var ncxPath = opf.FindNcxPath();
            if (ncxPath == null)
            {
                throw new EpubWriteException("Spine TOC is set, but NCX path is not.");
            }
            manifest.Add(new XElement(OpfElements.Item, new XAttribute(OpfManifestItem.Attributes.Id, "ncx"), new XAttribute(OpfManifestItem.Attributes.MediaType, ContentType.ContentTypeToMimeType[EpubContentType.DtbookNcx]), new XAttribute(OpfManifestItem.Attributes.Href, ncxPath)));
        }
     */
}
