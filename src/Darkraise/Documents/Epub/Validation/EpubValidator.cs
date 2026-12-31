using System.IO.Compression;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>
/// Checks a book against the EPUB specifications: 3.3 for the books of version 3, OPF, OPS and OCF 2.0.1 for those of version 2.
/// </summary>
/// <remarks>
/// The findings have the identifiers and severities of epubcheck. Scripts and the pixels of pictures are not looked at.
/// </remarks>
public static class EpubValidator
{
    /// <summary>Checks a book.</summary>
    /// <param name="stream">The file; it has to be seekable, and stays open.</param>
    /// <param name="options">How it is checked.</param>
    /// <param name="cancellationToken">Ends the check.</param>
    /// <exception cref="ArgumentException">The stream cannot seek.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static EpubValidationReport Validate(
        Stream stream,
        EpubValidationOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek)
            throw new ArgumentException("The stream has to be seekable.", nameof(stream));
        return Run(
            options,
            context =>
            {
                var archive = new ArchiveRules(context, "");
                using ZipArchive? zip = archive.Open(stream);
                if (zip is not null)
                    CheckBook(context, archive);
            },
            cancellationToken: cancellationToken
        );
    }

    /// <summary>Checks a book.</summary>
    /// <param name="path">The file.</param>
    /// <param name="options">How it is checked.</param>
    /// <param name="cancellationToken">Ends the check.</param>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static EpubValidationReport Validate(
        string path,
        EpubValidationOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        using FileStream stream = File.OpenRead(path);
        EpubValidationReport report = Validate(stream, options, cancellationToken);
        string extension = Path.GetExtension(path);
        if (extension == ".epub" || !extension.Equals(".epub", StringComparison.OrdinalIgnoreCase))
            return report;
        return new EpubValidationReport(
            [
                .. report.Findings,
                new EpubFinding("PKG-016", EpubSeverity.Warning, $"The extension '{extension}' should be in lower case.", ""),
            ],
            report.IsComplete
        );
    }

    /// <summary>Checks the files of a book that are not in an archive.</summary>
    internal static EpubValidationReport ValidateFiles(IEnumerable<KeyValuePair<string, byte[]>> files) =>
        Run(
            null,
            context =>
            {
                var archive = new ArchiveRules(context, "");
                archive.Take(files);
                CheckBook(context, archive);
            }
        );

    /// <summary>Checks one file of a book on its own.</summary>
    internal static EpubValidationReport ValidateFile(string name, byte[] bytes, bool isEpub2, bool isNavigation) =>
        Run(
            null,
            context =>
            {
                context.IsEpub2 = isEpub2;
                var book = new Publication();
                switch (FileNames.ExtensionOf(name))
                {
                    case "opf":
                        if (XmlFile.Read(context, name, bytes) is { } package)
                            new PackageRules(context, book, name).Check(package);
                        break;
                    case "smil":
                        CheckFile(context, book, name, null, MediaTypes.Smil, bytes);
                        break;
                    case "svg":
                        CheckFile(context, book, name, null, MediaTypes.Svg, bytes);
                        break;
                    case "ncx":
                        CheckFile(context, book, name, null, MediaTypes.Ncx, bytes);
                        break;
                    default:
                        CheckFile(context, book, name, null, MediaTypes.Xhtml, bytes, isNavigation);
                        break;
                }
            },
            isAlone: true
        );

    private static EpubValidationReport Run(
        EpubValidationOptions? options,
        Action<ValidationContext> check,
        bool isAlone = false,
        CancellationToken cancellationToken = default
    )
    {
        options ??= new EpubValidationOptions();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxFindings, nameof(options));
        var context = new ValidationContext(options, cancellationToken) { IsAlone = isAlone };
        bool isComplete = false;
        try
        {
            check(context);
            isComplete = true;
        }
        catch (TooManyFindingsException) { }
        catch (InvalidDataException error)
        {
            context.TryAdd(new EpubFinding("PKG-008", EpubSeverity.Fatal, $"The archive is damaged: {error.Message}", ""));
        }

        return new EpubValidationReport(context.Findings, isComplete);
    }

    private static void CheckBook(ValidationContext context, ArchiveRules archive)
    {
        if (archive.CheckContainer() is not { } packages)
            return;
        bool isFirst = true;
        foreach (string path in packages)
        {
            var book = new Publication { Files = new(archive.Files, StringComparer.Ordinal), PackagePath = path };
            if (XmlFile.Read(context, path, archive.Files[path]()) is not { } file)
                continue;
            new PackageRules(context, book, path).Check(file);
            if (context.IsEpub2 && packages.Count > 1 && isFirst)
                context.Error("PKG-013", path, null, "A book of EPUB 2 has one package document.");
            isFirst = false;
            archive.CheckManifest(book, packages.Count == 1);
            foreach (ManifestItem item in book.Items)
            {
                if (
                    !item.IsRemote
                    && !archive.Encrypted.ContainsKey(item.Path)
                    && archive.Files.TryGetValue(item.Path, out Func<byte[]>? read)
                )
                    CheckFile(context, book, item.Path, item, item.MediaType, read(), item.Properties.Contains("nav"));
            }

            new LinkRules(context, book).Check();
        }
    }

    private static void CheckFile(
        ValidationContext context,
        Publication book,
        string path,
        ManifestItem? item,
        string type,
        byte[] bytes,
        bool isNavigation = false
    )
    {
        switch (type)
        {
            case MediaTypes.Xhtml:
                if (XmlFile.Read(context, path, bytes, isXhtml: !context.IsEpub2) is not { } page)
                    break;
                new ContentRules(context, book, path, item).CheckXhtml(page);
                if (isNavigation)
                    NavigationRules.Check(context, path, page.Root);
                break;
            case MediaTypes.Svg:
                if (XmlFile.Read(context, path, bytes) is { } picture)
                {
                    CheckIdentifier(picture);
                    new ContentRules(context, book, path, item).CheckSvg(picture);
                }

                break;
            case MediaTypes.Smil:
                if (XmlFile.Read(context, path, bytes) is { } overlay)
                    OverlayRules.Check(context, book, path, item, overlay.Root);
                break;
            case MediaTypes.Ncx:
                if (XmlFile.Read(context, path, bytes) is { } toc)
                {
                    CheckIdentifier(toc);
                    NavigationRules.CheckNcx(context, book, path, toc.Root);
                }

                break;
            case MediaTypes.Css or "text/x-oeb1-css":
                new StyleRules(context, path, book, item, at: null, baseUrl: null).CheckFile(bytes);
                break;
            default:
                if (type.EndsWith("+xml", StringComparison.Ordinal) && XmlFile.Read(context, path, bytes) is { } other)
                    CheckIdentifier(other);
                else if (type is "image/jpeg" or "image/png" or "image/gif" or "image/webp")
                    CheckPicture(context, path, type, bytes);
                break;
        }

        void CheckIdentifier(XmlFile file)
        {
            if (!context.IsEpub2 && file.PublicId is not null && !MediaTypes.AllowsIdentifier(type, file.PublicId, file.SystemId))
                context.Error(
                    "OPF-073",
                    path,
                    null,
                    $"The document type '{file.PublicId}' is not allowed for the type '{type}'."
                );
        }
    }

    private static void CheckPicture(ValidationContext context, string path, string type, byte[] bytes)
    {
        string? actual = MediaTypes.ImageOf(bytes);
        if (actual is null)
        {
            context.Error("MED-004", path, null, "The picture is damaged.");
            context.Error("PKG-021", path, null, "The picture cannot be read.");
        }
        else if (actual != type)
        {
            context.Error("OPF-029", path, null, $"The manifest says that the file is '{type}', and it is '{actual}'.");
        }
        else if (!MediaTypes.ExtensionsOf(type).Contains(FileNames.ExtensionOf(path)))
        {
            context.Warn("PKG-022", path, null, $"The extension of the file does not go with its type '{type}'.");
        }
    }
}
