using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Format;
using Darkraise.Documents.Epub.Format.Readers;
using Darkraise.IO;

namespace Darkraise.Documents.Epub;

/// <summary>
/// Inspects an EPUB package's container and OPF metadata without loading publication resources.
/// </summary>
public sealed class EpubPackageProbe
{
    internal const long MaximumEntityCharacters = 100_000;

    private readonly EpubPackageProbeOptions _options;

    public EpubPackageProbe(EpubPackageProbeOptions? options = null)
    {
        _options = options ?? new EpubPackageProbeOptions();
        if (_options.MaximumWrapperEntryCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "At least one wrapper entry must be allowed.");
        }

        if (
            _options.MaximumWrapperUncompressedBytes < 1
            || _options.MaximumXmlDocumentBytes < 1
            || _options.MaximumCoverEntryUncompressedBytes < 1
        )
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Probe size limits must be positive.");
        }
    }

    /// <summary>
    /// Reads the package's container and OPF metadata. A malformed package is reported as an
    /// unreadable result; I/O failures propagate because they say nothing about the package.
    /// </summary>
    /// <remarks>
    /// The archive is read synchronously and the returned task is already complete, so a UI-thread
    /// caller blocks for the whole read; run it on a worker thread.
    /// </remarks>
    public Task<EpubPackageProbeResult> ProbeAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();

        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ProbeAsync(stream, cancellationToken);
    }

    internal Task<EpubPackageProbeResult> ProbeAsync(Stream stream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true, Format.Constants.DefaultEncoding);

            var wrapper = InspectWrapper(archive);
            if (wrapper.DiagnosticCode != null)
            {
                return Task.FromResult(Unreadable(wrapper.DiagnosticCode, wrapper.DiagnosticMessage!));
            }

            if (wrapper.Entry != null)
            {
                using var wrappedStream = CopyWrapperEntry(wrapper.Entry, cancellationToken);
                using var wrappedArchive = new ZipArchive(
                    wrappedStream,
                    ZipArchiveMode.Read,
                    leaveOpen: false,
                    Format.Constants.DefaultEncoding
                );
                return Task.FromResult(ProbeArchive(wrappedArchive, EpubPackageKind.WrappedEpub, cancellationToken));
            }

            return Task.FromResult(ProbeArchive(archive, EpubPackageKind.Epub, cancellationToken));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (IsMalformedArchive(exception))
        {
            return Task.FromResult(Unreadable("ArchiveUnreadable", "The file cannot be opened as a ZIP archive."));
        }
    }

    /// <summary>
    /// Reads the cover image the package declares, without loading any other publication resource.
    /// Returns null when no cover is declared or it cannot be read as one; I/O failures propagate
    /// because they say nothing about the package.
    /// </summary>
    /// <remarks>
    /// The archive is read synchronously and the returned task is already complete, so a UI-thread
    /// caller blocks for the whole read; run it on a worker thread.
    /// </remarks>
    public Task<EpubCoverImage?> ReadCoverAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false, Format.Constants.DefaultEncoding);

            var wrapper = InspectWrapper(archive);
            if (wrapper.DiagnosticCode != null)
            {
                return Task.FromResult<EpubCoverImage?>(null);
            }

            if (wrapper.Entry != null)
            {
                using var wrappedStream = CopyWrapperEntry(wrapper.Entry, cancellationToken);
                using var wrappedArchive = new ZipArchive(
                    wrappedStream,
                    ZipArchiveMode.Read,
                    leaveOpen: false,
                    Format.Constants.DefaultEncoding
                );
                return Task.FromResult(ReadCover(wrappedArchive, cancellationToken));
            }

            return Task.FromResult(ReadCover(archive, cancellationToken));
        }
        catch (Exception exception) when (exception is InvalidDataException or XmlDocumentTooLargeException)
        {
            return Task.FromResult<EpubCoverImage?>(null);
        }
    }

    private EpubCoverImage? ReadCover(ZipArchive archive, CancellationToken cancellationToken)
    {
        try
        {
            var containerEntry = archive.TryGetEntryImproved(Format.Constants.OcfPath);
            if (containerEntry == null)
            {
                return null;
            }

            var opfPath = OcfReader.Read(ReadXml(containerEntry, cancellationToken)).RootFilePath;
            if (string.IsNullOrWhiteSpace(opfPath))
            {
                return null;
            }

            var opfEntry = archive.TryGetEntryImproved(opfPath);
            if (opfEntry == null)
            {
                return null;
            }

            var opfXml = ReadXml(opfEntry, cancellationToken);
            var opf = ReadOpf(opfXml, (string?)opfXml.Root?.Attribute("version"), []);
            var href = opf.FindCoverPath();
            if (string.IsNullOrWhiteSpace(href))
            {
                return null;
            }

            var entry = archive.TryGetEntryImproved(href.ToAbsolutePath(opfPath));
            if (entry == null || entry.Length > _options.MaximumCoverEntryUncompressedBytes)
            {
                return null;
            }

            using var source = entry.OpenRead();
            using var content = new MemoryStream();
            CopyBounded(source, content, _options.MaximumCoverEntryUncompressedBytes, cancellationToken);
            var mediaType = opf.Manifest.Items.FirstOrDefault(item => item.Href == href)?.MediaType;
            return new EpubCoverImage(href, mediaType, content.ToArray());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not (IOException or UnauthorizedAccessException))
        {
            return null;
        }
    }

    private EpubPackageProbeResult ProbeArchive(
        ZipArchive archive,
        EpubPackageKind packageKind,
        CancellationToken cancellationToken
    )
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var containerEntry = archive.TryGetEntryImproved(Format.Constants.OcfPath);
            if (containerEntry == null)
            {
                return Unreadable("ContainerMissing", "The EPUB container file META-INF/container.xml is missing.", packageKind);
            }

            var ocf = OcfReader.Read(ReadXml(containerEntry, cancellationToken));
            var opfPath = ocf.RootFilePath;
            if (string.IsNullOrWhiteSpace(opfPath))
            {
                return Unreadable("RootFileMissing", "The EPUB container does not declare an OPF root file.", packageKind);
            }

            var opfEntry = archive.TryGetEntryImproved(opfPath);
            if (opfEntry == null)
            {
                return Unreadable("OpfMissing", $"The OPF root file '{opfPath}' is missing from the archive.", packageKind);
            }

            var opfXml = ReadXml(opfEntry, cancellationToken);
            var version = (string?)opfXml.Root?.Attribute("version");
            var compatibilityFindings = new List<EpubProbeFinding>();
            var strictFindings = new List<EpubProbeFinding>();
            var opf = ReadOpf(opfXml, version, strictFindings);
            var metadata = opf.Metadata;

            var compatibility = Classify(version, opf.EpubVersion, compatibilityFindings, strictFindings);
            if (
                opf.EpubVersion == EpubVersion.Epub3
                && !metadata.Metas.Any(meta => string.Equals(meta.Property, "dcterms:modified", StringComparison.Ordinal))
            )
            {
                strictFindings.Add(
                    new EpubProbeFinding("MissingModifiedMetadata", "The EPUB 3 package is missing dcterms:modified metadata.")
                );
            }

            return new EpubPackageProbeResult
            {
                PackageKind = packageKind,
                Metadata = new EpubPackageMetadata
                {
                    Title = metadata.Titles.FirstOrDefault(),
                    Creators = EpubPackageMetadata.ReadOnly(metadata.Creators.Select(creator => creator.Text)),
                    Subjects = EpubPackageMetadata.ReadOnly(metadata.Subjects),
                    Languages = EpubPackageMetadata.ReadOnly(metadata.Languages),
                    Identifiers = EpubPackageMetadata.ReadOnly(
                        metadata.Identifiers.Select(identifier => new EpubPackageIdentifier(
                            identifier.Text,
                            identifier.Id,
                            identifier.Scheme
                        ))
                    ),
                    OpfPath = opfPath,
                    ModifiedUtc = ParseModifiedUtc(metadata),
                },
                Compatibility = compatibility,
                CompatibilityFindings = EpubPackageMetadata.ReadOnly(compatibilityFindings),
                StrictFindings = EpubPackageMetadata.ReadOnly(strictFindings),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (XmlDocumentTooLargeException)
        {
            return Unreadable("XmlTooLarge", "An EPUB XML document exceeds the configured probe size limit.", packageKind);
        }
        catch (Exception exception) when (!IsTransientIo(exception))
        {
            return Unreadable("PackageXmlUnreadable", "The EPUB container or OPF XML cannot be read.", packageKind);
        }
    }

    private WrapperInspection InspectWrapper(ZipArchive archive)
    {
        if (archive.TryGetEntryImproved(Format.Constants.OcfPath) != null)
        {
            return new WrapperInspection();
        }

        var entries = archive.Entries.Where(entry => !string.IsNullOrEmpty(entry.Name)).ToList();
        var epubEntries = entries.Where(entry => entry.Name.EndsWith(".epub", StringComparison.OrdinalIgnoreCase)).ToList();
        if (epubEntries.Count == 0)
        {
            return new WrapperInspection();
        }

        if (entries.Count > _options.MaximumWrapperEntryCount)
        {
            return new WrapperInspection(
                null,
                "WrapperEntryCountExceeded",
                $"The wrapper archive contains {entries.Count} non-directory entries; the configured limit is {_options.MaximumWrapperEntryCount}."
            );
        }

        var candidate = epubEntries[0];
        return candidate.Length > _options.MaximumWrapperUncompressedBytes
            ? new WrapperInspection(
                null,
                "WrapperTooLarge",
                $"The wrapper EPUB entry exceeds the configured {_options.MaximumWrapperUncompressedBytes}-byte uncompressed limit."
            )
            : new WrapperInspection(candidate);
    }

    private MemoryStream CopyWrapperEntry(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Length > _options.MaximumWrapperUncompressedBytes)
        {
            throw new InvalidDataException("The wrapper EPUB entry exceeds the configured size limit.");
        }

        var destination = new MemoryStream();
        try
        {
            using var source = entry.OpenRead();
            CopyBounded(source, destination, _options.MaximumWrapperUncompressedBytes, cancellationToken);
            destination.Position = 0;
            return destination;
        }
        catch
        {
            destination.Dispose();
            throw;
        }
    }

    private XDocument ReadXml(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Length > _options.MaximumXmlDocumentBytes)
        {
            throw new XmlDocumentTooLargeException();
        }

        using var source = entry.OpenRead();
        using var bounded = new MemoryStream();
        CopyBounded(source, bounded, _options.MaximumXmlDocumentBytes, cancellationToken);
        bounded.Position = 0;

        // Old producers name the OEB package DTD: the doctype is read, its external subset never fetched.
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Parse,
            XmlResolver = null,
            MaxCharactersFromEntities = MaximumEntityCharacters,
            MaxCharactersInDocument = _options.MaximumXmlDocumentBytes,
        };
        using var reader = new DepthLimitedXmlReader(XmlReader.Create(bounded, settings));
        return XDocument.Load(reader, LoadOptions.None);
    }

    // What an archive declares need not be right, so no memory is taken for it beforehand.
    private static void CopyBounded(
        Stream source,
        MemoryStream destination,
        long maximumBytes,
        CancellationToken cancellationToken
    )
    {
        maximumBytes = Math.Min(maximumBytes, Array.MaxLength);
        var buffer = new byte[81920];
        long copied = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = source.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                return;
            }

            copied += read;
            if (copied > maximumBytes)
            {
                throw new XmlDocumentTooLargeException();
            }

            destination.Write(buffer, 0, read);
        }
    }

    private static OpfDocument ReadOpf(XDocument xml, string? version, List<EpubProbeFinding> strictFindings)
    {
        if (version is "3.2" or "3.3")
        {
            return ReadAsVersion(xml, "3.1");
        }

        // Some producers stamp an OEB-era version such as "1.0" on an otherwise ordinary EPUB 2 package.
        if (
            !string.IsNullOrWhiteSpace(version)
            && version is not ("2.0" or "3.0" or "3.0.1" or "3.1")
            && xml.Root?.Name.Namespace == Format.Constants.OpfNamespace
        )
        {
            strictFindings.Add(
                new EpubProbeFinding(
                    "NonstandardEpubVersion",
                    $"The package declares EPUB version {version}, which no EPUB specification defines; it was read as EPUB 2."
                )
            );
            return ReadAsVersion(xml, "2.0");
        }

        return OpfReader.Read(xml);
    }

    // The version is swapped in place: copying an XDocument recurses once per element level, and a deeply nested
    // package document would overflow the stack, which nothing can catch.
    private static OpfDocument ReadAsVersion(XDocument xml, string version)
    {
        var attribute = xml.Root!.Attribute("version")!;
        var declared = attribute.Value;
        attribute.Value = version;
        try
        {
            return OpfReader.Read(xml);
        }
        finally
        {
            attribute.Value = declared;
        }
    }

    private static DateTimeOffset? ParseModifiedUtc(OpfMetadata metadata)
    {
        var value = metadata
            .Metas.FirstOrDefault(meta => string.Equals(meta.Property, "dcterms:modified", StringComparison.Ordinal))
            ?.Text;
        return DateTimeOffset.TryParseExact(
            value,
            "yyyy-MM-dd'T'HH:mm:ss'Z'",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var modifiedUtc
        )
            ? modifiedUtc
            : null;
    }

    private static EpubPackageCompatibility Classify(
        string? declaredVersion,
        EpubVersion parsedVersion,
        List<EpubProbeFinding> compatibilityFindings,
        List<EpubProbeFinding> strictFindings
    )
    {
        if (parsedVersion == EpubVersion.Epub2)
        {
            compatibilityFindings.Add(new EpubProbeFinding("LegacyEpub2", "The package uses the EPUB 2 compatibility format."));
            strictFindings.Add(new EpubProbeFinding("Epub2NotStrict33", "EPUB 2 packages are not strict EPUB 3.3 packages."));
            return EpubPackageCompatibility.LegacyCompatible;
        }

        if (declaredVersion != "3.3")
        {
            strictFindings.Add(
                new EpubProbeFinding(
                    "EpubVersionNot33",
                    $"The package declares EPUB {declaredVersion ?? "(missing)"}, not EPUB 3.3."
                )
            );
        }

        return EpubPackageCompatibility.Compatible;
    }

    private static EpubPackageProbeResult Unreadable(
        string code,
        string message,
        EpubPackageKind packageKind = EpubPackageKind.Unknown
    ) =>
        new()
        {
            PackageKind = packageKind,
            Compatibility = EpubPackageCompatibility.Unreadable,
            Diagnostics = [new EpubProbeFinding(code, message)],
        };

    // EndOfStreamException derives from IOException but means the archive's own records run short,
    // which is malformed content rather than a failure to read the file.
    private static bool IsMalformedArchive(Exception exception) =>
        exception is InvalidDataException or EndOfStreamException or XmlDocumentTooLargeException;

    private static bool IsTransientIo(Exception exception) =>
        exception is (IOException and not EndOfStreamException) or UnauthorizedAccessException;

    private sealed class XmlDocumentTooLargeException : Exception;

    private sealed record WrapperInspection(
        ZipArchiveEntry? Entry = null,
        string? DiagnosticCode = null,
        string? DiagnosticMessage = null
    );
}
