using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Format;
using Darkraise.Documents.Epub.Format.Readers;
using EpubConstants = Darkraise.Documents.Epub.Format.Constants;

namespace Darkraise.Documents.Epub;

/// <summary>
/// Applies a metadata-only patch to an EPUB package without modifying the source archive.
/// </summary>
public sealed class EpubPackageEditor
{
    private readonly EpubPackageProbeOptions _options;

    public EpubPackageEditor(EpubPackageProbeOptions? options = null)
    {
        _options = options ?? new EpubPackageProbeOptions();
        if (_options.MaximumWrapperEntryCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "At least one wrapper entry must be allowed.");
        }

        if (
            _options.MaximumWrapperUncompressedBytes < 1
            || _options.MaximumXmlDocumentBytes < 1
            || _options.MaximumArchiveEntryUncompressedBytes < 1
            || _options.MaximumArchiveUncompressedBytes < 1
        )
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Editor size limits must be positive.");
        }
    }

    public async Task<EpubPackageEditResult> WriteMetadataAsync(
        string sourcePath,
        string destinationPath,
        EpubPackageMetadataPatch patch,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(patch);
        cancellationToken.ThrowIfCancellationRequested();
        ValidatePatch(patch);

        if (Path.GetFullPath(sourcePath).Equals(Path.GetFullPath(destinationPath), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The destination path must differ from the source path.", nameof(destinationPath));
        }

        var destinationDirectory = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
        if (string.IsNullOrWhiteSpace(destinationDirectory))
        {
            throw new ArgumentException("The destination path must include a directory.", nameof(destinationPath));
        }

        var temporaryPath = Path.Combine(destinationDirectory, $".{Path.GetRandomFileName()}");
        try
        {
            EpubPackageKind packageKind;
            using (var source = File.Open(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: false, EpubConstants.DefaultEncoding))
            using (var destination = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (
                var output = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: false, EpubConstants.DefaultEncoding)
            )
            {
                cancellationToken.ThrowIfCancellationRequested();
                var wrapper = InspectWrapper(archive);
                if (wrapper != null)
                {
                    packageKind = EpubPackageKind.WrappedEpub;
                    WriteWrappedArchive(archive, output, wrapper, patch, cancellationToken);
                }
                else
                {
                    packageKind = EpubPackageKind.Epub;
                    WritePackageArchive(archive, output, patch, cancellationToken);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            var probeResult = await new EpubPackageProbe(_options).ProbeAsync(temporaryPath, cancellationToken);
            if (
                probeResult.Compatibility == EpubPackageCompatibility.Unreadable
                || string.IsNullOrWhiteSpace(probeResult.Metadata.OpfPath)
            )
            {
                throw new InvalidDataException("The transformed EPUB package could not be read.");
            }

            if (probeResult.PackageKind != packageKind)
            {
                throw new InvalidDataException("The transformed EPUB package kind changed unexpectedly.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, destinationPath);
            return new EpubPackageEditResult(packageKind, probeResult.Metadata.OpfPath, probeResult.Metadata);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private ZipArchiveEntry? InspectWrapper(ZipArchive archive)
    {
        if (archive.TryGetEntryImproved(EpubConstants.OcfPath) != null)
        {
            return null;
        }

        var entries = archive.Entries.Where(entry => !string.IsNullOrEmpty(entry.Name)).ToList();
        var epubEntries = entries.Where(entry => entry.Name.EndsWith(".epub", StringComparison.OrdinalIgnoreCase)).ToList();
        if (epubEntries.Count == 0)
        {
            return null;
        }

        if (entries.Count != 1)
        {
            throw new InvalidDataException("A wrapped EPUB archive must contain exactly one non-directory entry.");
        }

        var candidate = epubEntries[0];
        if (candidate.Length > _options.MaximumWrapperUncompressedBytes)
        {
            throw new InvalidDataException(
                $"The wrapper EPUB entry exceeds the configured {_options.MaximumWrapperUncompressedBytes}-byte uncompressed limit."
            );
        }

        return candidate;
    }

    private void WriteWrappedArchive(
        ZipArchive source,
        ZipArchive destination,
        ZipArchiveEntry wrappedEntry,
        EpubPackageMetadataPatch patch,
        CancellationToken cancellationToken
    )
    {
        using var wrappedBytes = CopyEntryToMemory(wrappedEntry, _options.MaximumWrapperUncompressedBytes, cancellationToken);
        using var wrappedSource = new ZipArchive(
            wrappedBytes,
            ZipArchiveMode.Read,
            leaveOpen: true,
            EpubConstants.DefaultEncoding
        );
        using var transformedBytes = new MemoryStream();
        using (
            var wrappedDestination = new ZipArchive(
                transformedBytes,
                ZipArchiveMode.Create,
                leaveOpen: true,
                EpubConstants.DefaultEncoding
            )
        )
        {
            WritePackageArchive(wrappedSource, wrappedDestination, patch, cancellationToken);
        }

        if (transformedBytes.Length > _options.MaximumWrapperUncompressedBytes)
        {
            throw new InvalidDataException("The transformed wrapper EPUB entry exceeds the configured size limit.");
        }

        var outputBudget = new ArchiveOutputBudget(_options);
        foreach (var entry in source.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.FullName == wrappedEntry.FullName)
            {
                transformedBytes.Position = 0;
                WriteEntry(destination, entry, transformedBytes, outputBudget, cancellationToken);
            }
            else
            {
                CopyEntry(destination, entry, outputBudget, cancellationToken);
            }
        }
    }

    private void WritePackageArchive(
        ZipArchive source,
        ZipArchive destination,
        EpubPackageMetadataPatch patch,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var containerEntry =
            source.TryGetEntryImproved(EpubConstants.OcfPath)
            ?? throw new InvalidDataException("The EPUB container file META-INF/container.xml is missing.");
        var container = OcfReader.Read(ReadXml(containerEntry, cancellationToken));
        var opfPath = container.RootFilePath;
        if (string.IsNullOrWhiteSpace(opfPath))
        {
            throw new InvalidDataException("The EPUB container does not declare an OPF root file.");
        }

        var opfEntry =
            source.TryGetEntryImproved(opfPath)
            ?? throw new InvalidDataException($"The OPF root file '{opfPath}' is missing from the archive.");
        var updatedOpf = UpdateMetadata(ReadXml(opfEntry, cancellationToken), patch);

        var outputBudget = new ArchiveOutputBudget(_options);
        foreach (var entry in source.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.FullName == opfEntry.FullName)
            {
                using var content = new MemoryStream();
                using (
                    var writer = XmlWriter.Create(
                        content,
                        new XmlWriterSettings { Encoding = EpubConstants.DefaultEncoding, Indent = false }
                    )
                )
                {
                    updatedOpf.Save(writer);
                }

                content.Position = 0;
                WriteEntry(destination, entry, content, outputBudget, cancellationToken);
            }
            else
            {
                CopyEntry(destination, entry, outputBudget, cancellationToken);
            }
        }
    }

    private XDocument ReadXml(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Length > _options.MaximumXmlDocumentBytes)
        {
            throw new InvalidDataException("An EPUB XML document exceeds the configured editor size limit.");
        }

        using var bytes = CopyEntryToMemory(entry, _options.MaximumXmlDocumentBytes, cancellationToken);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = _options.MaximumXmlDocumentBytes,
        };
        using var reader = XmlReader.Create(bytes, settings);
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static XDocument UpdateMetadata(XDocument document, EpubPackageMetadataPatch patch)
    {
        var metadata =
            document.Root?.Element(EpubConstants.OpfNamespace + "metadata")
            ?? throw new InvalidDataException("The OPF package does not contain metadata.");

        ReplaceSingle(metadata, EpubConstants.OpfMetadataNamespace + "title", patch.Title);
        ReplaceMultiple(metadata, EpubConstants.OpfMetadataNamespace + "creator", patch.Creators);
        ReplaceMultiple(metadata, EpubConstants.OpfMetadataNamespace + "language", patch.Languages);
        ReplaceMultiple(metadata, EpubConstants.OpfMetadataNamespace + "subject", patch.Subjects);
        if (patch.ModifiedUtc.IsSpecified)
        {
            var modified = metadata
                .Elements(EpubConstants.OpfNamespace + "meta")
                .Where(element => (string?)element.Attribute("property") == "dcterms:modified")
                .ToList();
            foreach (var element in modified)
            {
                element.Remove();
            }

            metadata.Add(
                new XElement(
                    EpubConstants.OpfNamespace + "meta",
                    new XAttribute("property", "dcterms:modified"),
                    patch
                        .ModifiedUtc.Value.ToUniversalTime()
                        .ToString("yyyy-MM-ddTHH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture)
                )
            );
        }

        return document;
    }

    private static void ReplaceSingle(XElement metadata, XName name, EpubPatchValue<string> patch)
    {
        if (!patch.IsSpecified)
        {
            return;
        }

        foreach (var element in metadata.Elements(name).ToList())
        {
            element.Remove();
        }

        if (patch.Value != null)
        {
            metadata.Add(new XElement(name, patch.Value));
        }
    }

    private static void ReplaceMultiple(XElement metadata, XName name, EpubPatchValue<IReadOnlyList<string>> patch)
    {
        if (!patch.IsSpecified)
        {
            return;
        }

        foreach (var element in metadata.Elements(name).ToList())
        {
            element.Remove();
        }

        foreach (var value in patch.Value ?? [])
        {
            metadata.Add(new XElement(name, value));
        }
    }

    private static void CopyEntry(
        ZipArchive destination,
        ZipArchiveEntry entry,
        ArchiveOutputBudget budget,
        CancellationToken cancellationToken
    )
    {
        using var input = entry.Open();
        WriteEntry(destination, entry, input, budget, cancellationToken);
    }

    private static void WriteEntry(
        ZipArchive destination,
        ZipArchiveEntry source,
        Stream content,
        ArchiveOutputBudget budget,
        CancellationToken cancellationToken
    )
    {
        budget.EnsureEntryLength(source.Length);
        var entry = destination.CreateEntry(source.FullName, CompressionLevelFor(source));
        entry.LastWriteTime = source.LastWriteTime;
        using var output = entry.Open();
        budget.Copy(content, output, cancellationToken);
    }

    private static CompressionLevel CompressionLevelFor(ZipArchiveEntry entry) =>
        entry.FullName == "mimetype" && entry.Length == entry.CompressedLength
            ? CompressionLevel.NoCompression
            : CompressionLevel.Optimal;

    private static MemoryStream CopyEntryToMemory(ZipArchiveEntry entry, long maximumBytes, CancellationToken cancellationToken)
    {
        if (entry.Length > maximumBytes || entry.Length > int.MaxValue)
        {
            throw new InvalidDataException("An EPUB archive entry exceeds the configured size limit.");
        }

        var result = new MemoryStream((int)entry.Length);
        try
        {
            using var stream = entry.Open();
            Copy(stream, result, cancellationToken, maximumBytes);
            result.Position = 0;
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    private static long Copy(
        Stream source,
        Stream destination,
        CancellationToken cancellationToken,
        long maximumBytes = long.MaxValue
    )
    {
        var buffer = new byte[81920];
        long copied = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = source.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                return copied;
            }

            copied += read;
            if (copied > maximumBytes)
            {
                throw new InvalidDataException("An EPUB archive entry exceeds the configured size limit.");
            }

            destination.Write(buffer, 0, read);
        }
    }

    private sealed class ArchiveOutputBudget
    {
        private readonly long _maximumEntryBytes;
        private readonly long _maximumAggregateBytes;
        private long _writtenBytes;

        public ArchiveOutputBudget(EpubPackageProbeOptions options)
        {
            _maximumEntryBytes = options.MaximumArchiveEntryUncompressedBytes;
            _maximumAggregateBytes = options.MaximumArchiveUncompressedBytes;
        }

        public void EnsureEntryLength(long declaredLength)
        {
            if (declaredLength > _maximumEntryBytes || declaredLength > _maximumAggregateBytes - _writtenBytes)
            {
                throw new InvalidDataException("The transformed EPUB archive exceeds the configured output size limits.");
            }
        }

        public void Copy(Stream source, Stream destination, CancellationToken cancellationToken)
        {
            var maximumBytes = Math.Min(_maximumEntryBytes, _maximumAggregateBytes - _writtenBytes);
            var copied = EpubPackageEditor.Copy(source, destination, cancellationToken, maximumBytes);
            _writtenBytes += copied;
        }
    }

    private static void ValidatePatch(EpubPackageMetadataPatch patch)
    {
        if (
            !patch.Title.IsSpecified
            && !patch.Creators.IsSpecified
            && !patch.Languages.IsSpecified
            && !patch.Subjects.IsSpecified
            && !patch.ModifiedUtc.IsSpecified
        )
        {
            throw new ArgumentException("At least one metadata field must be specified.", nameof(patch));
        }
    }
}
