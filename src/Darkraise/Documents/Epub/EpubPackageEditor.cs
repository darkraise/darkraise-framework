using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Format;
using Darkraise.Documents.Epub.Format.Readers;
using Darkraise.Documents.Epub.Protection;
using Darkraise.IO;
using EpubConstants = Darkraise.Documents.Epub.Format.Constants;

namespace Darkraise.Documents.Epub;

/// <summary>
/// Writes a copy of an EPUB package with other metadata or other documents, without modifying the source archive.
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

    /// <summary>
    /// Writes a copy of the package with the patch applied to <paramref name="stagePath"/>, which must
    /// not exist; it is deleted again if the edit fails. EPUB 3 packages also get
    /// <c>dcterms:modified</c> set to <paramref name="modifiedUtc"/> in whole UTC seconds.
    /// </summary>
    /// <remarks>
    /// The archive is read and written synchronously and the returned task is already complete, so a UI-thread
    /// caller blocks until the copy is written; run it on a worker thread.
    /// </remarks>
    /// <exception cref="EpubException">The patch would remove the last <c>dc:title</c> or <c>dc:language</c>.</exception>
    public async Task<EpubPackageEditResult> EditAsync(
        string sourcePath,
        string stagePath,
        EpubPackageMetadataPatch patch,
        DateTimeOffset modifiedUtc,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(stagePath);
        ArgumentNullException.ThrowIfNull(patch);
        cancellationToken.ThrowIfCancellationRequested();
        ValidatePatch(patch);
        return await StageAsync(
            sourcePath,
            stagePath,
            archive => EditMetadata(archive, patch, modifiedUtc, cancellationToken),
            cancellationToken
        );
    }

    /// <summary>
    /// Writes a copy of the package with other content for some of its documents to <paramref name="stagePath"/>, which must
    /// not exist; it is deleted again if the edit fails. Every other file, the package document included, keeps its bytes.
    /// </summary>
    /// <param name="sourcePath">The book, which stays as it is.</param>
    /// <param name="stagePath">The file to write.</param>
    /// <param name="documents">The new content of each document by its <see cref="EpubPackageItem.AbsolutePath"/>.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <returns>A failure, without a file, when the book has encrypted documents or not all of <paramref name="documents"/>.</returns>
    /// <exception cref="InvalidDataException">The book is damaged or over a limit of the options.</exception>
    /// <exception cref="EpubParseException">The archive has a path that leads out of the book.</exception>
    public async Task<OperationResult<EpubPackageEditResult>> ReplaceDocumentsAsync(
        string sourcePath,
        string stagePath,
        IReadOnlyDictionary<string, byte[]> documents,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(stagePath);
        ArgumentNullException.ThrowIfNull(documents);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return OperationResult.Ok(
                await StageAsync(
                    sourcePath,
                    stagePath,
                    archive => FindDocuments(archive, documents, cancellationToken),
                    cancellationToken
                )
            );
        }
        catch (RefusedEditException exception)
        {
            return OperationResult.Fail<EpubPackageEditResult>(exception.Message);
        }
    }

    // The edit gives the new content of files of a package by the names of their entries.
    private async Task<EpubPackageEditResult> StageAsync(
        string sourcePath,
        string stagePath,
        Func<ZipArchive, Dictionary<string, byte[]>> edit,
        CancellationToken cancellationToken
    )
    {
        if (Path.GetFullPath(sourcePath).Equals(Path.GetFullPath(stagePath), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The stage path must differ from the source path.", nameof(stagePath));
        }

        var created = false;
        var completed = false;
        try
        {
            EpubPackageKind packageKind;
            using (var source = File.Open(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: false, EpubConstants.DefaultEncoding))
            {
                using var destination = new FileStream(stagePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                created = true;
                using var output = new ZipArchive(
                    destination,
                    ZipArchiveMode.Create,
                    leaveOpen: false,
                    EpubConstants.DefaultEncoding
                );
                cancellationToken.ThrowIfCancellationRequested();
                var wrapper = InspectWrapper(archive);
                if (wrapper != null)
                {
                    packageKind = EpubPackageKind.WrappedEpub;
                    WriteWrappedArchive(archive, output, wrapper, edit, cancellationToken);
                }
                else
                {
                    packageKind = EpubPackageKind.Epub;
                    WritePackageArchive(archive, output, edit, cancellationToken);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            var probeResult = await new EpubPackageProbe(_options).ProbeAsync(stagePath, cancellationToken);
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
            completed = true;
            return new EpubPackageEditResult(packageKind, probeResult.Metadata.OpfPath, probeResult.Metadata);
        }
        finally
        {
            if (created && !completed && File.Exists(stagePath))
            {
                File.Delete(stagePath);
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
        Func<ZipArchive, Dictionary<string, byte[]>> edit,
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
            WritePackageArchive(wrappedSource, wrappedDestination, edit, cancellationToken);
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
        Func<ZipArchive, Dictionary<string, byte[]>> edit,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var changed = edit(source);
        var outputBudget = new ArchiveOutputBudget(_options);
        foreach (var entry in source.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (changed.TryGetValue(entry.FullName, out var bytes))
            {
                using var content = new MemoryStream(bytes, writable: false);
                WriteEntry(destination, entry, content, outputBudget, cancellationToken);
            }
            else
            {
                CopyEntry(destination, entry, outputBudget, cancellationToken);
            }
        }
    }

    private Dictionary<string, byte[]> EditMetadata(
        ZipArchive source,
        EpubPackageMetadataPatch patch,
        DateTimeOffset modifiedUtc,
        CancellationToken cancellationToken
    )
    {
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
        var updatedOpf = ReadXml(opfEntry, cancellationToken);
        ApplyToOpf(updatedOpf, patch, modifiedUtc);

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

        return new(StringComparer.Ordinal) { [opfEntry.FullName] = content.ToArray() };
    }

    private Dictionary<string, byte[]> FindDocuments(
        ZipArchive source,
        IReadOnlyDictionary<string, byte[]> documents,
        CancellationToken cancellationToken
    )
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var unescaped = new List<(string Name, string Entry)>();
        foreach (var entry in source.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(entry.Name))
                continue;
            if (!names.TryAdd(EpubPackage.NormalizeEntryPath(entry.FullName, entry.FullName), entry.FullName))
            {
                throw new InvalidDataException($"The EPUB archive contains the path '{entry.FullName}' twice.");
            }

            if (Uri.UnescapeDataString(entry.FullName) is var name && name != entry.FullName)
                unescaped.Add((EpubPackage.NormalizeEntryPath(entry.FullName, name), entry.FullName));
        }

        // EpubPackage gives such a file under its real name too.
        foreach (var (name, entry) in unescaped)
            names.TryAdd(name, entry);

        var encrypted = ReadEncryptedPaths(source, names, cancellationToken)
            .Select(path => names.GetValueOrDefault(path))
            .ToHashSet();
        var changed = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (path, content) in documents)
        {
            ArgumentNullException.ThrowIfNull(content, nameof(documents));
            if (!names.TryGetValue(path, out var name))
            {
                throw new RefusedEditException($"The book has no file '{path}'.");
            }

            if (encrypted.Contains(name))
            {
                throw new RefusedEditException($"The file '{path}' is encrypted.");
            }

            if (!changed.TryAdd(name, content))
            {
                throw new ArgumentException($"The file '{path}' is given twice.", nameof(documents));
            }
        }

        return changed;
    }

    private HashSet<string> ReadEncryptedPaths(
        ZipArchive source,
        Dictionary<string, string> names,
        CancellationToken cancellationToken
    )
    {
        if (source.TryGetEntryImproved(EpubEncryption.DocumentPath) is not { } entry)
        {
            return [];
        }

        var document = ReadXml(entry, cancellationToken);
        try
        {
            EpubEncryption.Read(document, names.ContainsKey, EpubPackage.NormalizeLookupPath, []);
        }
        catch (EpubProtectedException exception)
        {
            throw new RefusedEditException($"The book is protected by {exception.Scheme}.");
        }

        return EpubEncryption
            .List(document)
            .Where(file => !string.IsNullOrWhiteSpace(file.Path))
            .Select(file => EpubPackage.NormalizeLookupPath(file.Path!))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private XDocument ReadXml(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Length > _options.MaximumXmlDocumentBytes)
        {
            throw new InvalidDataException("An EPUB XML document exceeds the configured editor size limit.");
        }

        using var bytes = CopyEntryToMemory(entry, _options.MaximumXmlDocumentBytes, cancellationToken);
        // As the probe reads it, so every package document the probe describes can be edited.
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Parse,
            XmlResolver = null,
            MaxCharactersFromEntities = EpubPackageProbe.MaximumEntityCharacters,
            MaxCharactersInDocument = _options.MaximumXmlDocumentBytes,
        };
        using var reader = new DepthLimitedXmlReader(XmlReader.Create(bytes, settings));
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    /// <summary>
    /// Applies the patch to a parsed package document in place: the edit <see cref="EditAsync"/> makes, for a caller
    /// that writes the archive itself.
    /// </summary>
    /// <exception cref="EpubException">The patch would remove the last <c>dc:title</c> or <c>dc:language</c>.</exception>
    /// <exception cref="InvalidDataException">The package document has no metadata element.</exception>
    public static void ApplyToOpf(XDocument opf, EpubPackageMetadataPatch patch, DateTimeOffset modifiedUtc)
    {
        ArgumentNullException.ThrowIfNull(opf);
        ArgumentNullException.ThrowIfNull(patch);
        ValidatePatch(patch);
        UpdateMetadata(opf, patch, modifiedUtc);
    }

    private static XDocument UpdateMetadata(XDocument document, EpubPackageMetadataPatch patch, DateTimeOffset modifiedUtc)
    {
        var metadata =
            document.Root?.Element(EpubConstants.OpfNamespace + "metadata")
            ?? throw new InvalidDataException("The OPF package does not contain metadata.");

        var removedIds = new HashSet<string>(StringComparer.Ordinal);
        if (patch.Title.IsSpecified)
        {
            EditValues(metadata, EpubConstants.OpfMetadataNamespace + "title", [patch.Title.Value!], removedIds);
        }

        EditValues(metadata, EpubConstants.OpfMetadataNamespace + "creator", patch.Creators, removedIds);
        EditValues(metadata, EpubConstants.OpfMetadataNamespace + "language", patch.Languages, removedIds);
        EditValues(metadata, EpubConstants.OpfMetadataNamespace + "subject", patch.Subjects, removedIds);
        if (((string?)document.Root!.Attribute("version"))?.StartsWith('3') == true)
        {
            SetModified(metadata, modifiedUtc, removedIds);
        }

        DropRefinements(metadata, removedIds);
        return document;
    }

    private static void EditValues(
        XElement metadata,
        XName name,
        EpubPatchValue<IReadOnlyList<string>> patch,
        HashSet<string> removedIds
    )
    {
        if (patch.IsSpecified)
        {
            EditValues(metadata, name, patch.Value ?? [], removedIds);
        }
    }

    // Elements are edited in place, so an element keeps its id, its EPUB 2 opf: attributes and the EPUB 3
    // refinements that point at it. An unchanged value keeps its own element wherever it moved, so nobody is given
    // another person's role or sort name; a changed value takes the element at its position.
    private static void EditValues(XElement metadata, XName name, IReadOnlyList<string> values, HashSet<string> removedIds)
    {
        var existing = metadata.Elements(name).ToList();
        var used = new bool[existing.Count];
        var result = new XElement?[values.Count];
        for (var index = 0; index < values.Count; index++)
        {
            var match = Enumerable
                .Range(0, existing.Count)
                .Where(candidate => !used[candidate] && existing[candidate].Value.Trim() == values[index].Trim())
                .OrderBy(candidate => candidate == index ? 0 : 1)
                .Cast<int?>()
                .FirstOrDefault();
            if (match is { } found)
            {
                used[found] = true;
                result[index] = existing[found];
            }
        }

        for (var index = 0; index < values.Count; index++)
        {
            if (result[index] is null && index < existing.Count && !used[index])
            {
                used[index] = true;
                result[index] = existing[index];
            }

            if (result[index] is { } kept && kept.Value != values[index])
            {
                kept.Value = values[index];
            }
        }

        // The kept elements are put back, in their new order, into the places kept elements held.
        var slots = new List<XElement>();
        for (var index = 0; index < existing.Count; index++)
        {
            if (used[index])
            {
                var slot = new XElement(name);
                existing[index].ReplaceWith(slot);
                slots.Add(slot);
            }
            else
            {
                Remove(existing[index], removedIds);
            }
        }

        foreach (var (slot, kept) in slots.Zip(result.OfType<XElement>().ToList()))
        {
            slot.ReplaceWith(kept);
        }

        var first = result.FirstOrDefault(element => element is not null);
        XElement? anchor = null;
        for (var index = 0; index < values.Count; index++)
        {
            if (result[index] is { } kept)
            {
                anchor = kept;
                continue;
            }

            var added = new XElement(name, values[index]);
            if (anchor is not null)
            {
                anchor.AddAfterSelf(added);
            }
            else if (first is not null)
            {
                first.AddBeforeSelf(added);
            }
            else
            {
                metadata.Add(added);
            }

            anchor = added;
        }
    }

    private static void SetModified(XElement metadata, DateTimeOffset modifiedUtc, HashSet<string> removedIds)
    {
        var value = modifiedUtc
            .ToUniversalTime()
            .ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        var existing = metadata
            .Elements(EpubConstants.OpfNamespace + "meta")
            .Where(element => (string?)element.Attribute("property") == "dcterms:modified")
            .ToList();
        if (existing.Count == 0)
        {
            metadata.Add(
                new XElement(EpubConstants.OpfNamespace + "meta", new XAttribute("property", "dcterms:modified"), value)
            );
            return;
        }

        existing[0].Value = value;
        foreach (var duplicate in existing.Skip(1))
        {
            Remove(duplicate, removedIds);
        }
    }

    private static void Remove(XElement element, HashSet<string> removedIds)
    {
        if ((string?)element.Attribute("id") is { Length: > 0 } id)
        {
            removedIds.Add(id);
        }

        element.Remove();
    }

    /// <summary>
    /// Drops refinements of the elements this edit removed, and refinements of those in turn.
    /// Refinements that were already dangling are left for the caller's checker to report.
    /// </summary>
    private static void DropRefinements(XElement metadata, HashSet<string> removedIds)
    {
        var pending = new HashSet<string>(removedIds, StringComparer.Ordinal);
        while (pending.Count > 0)
        {
            var orphans = metadata
                .Elements()
                .Where(element => (string?)element.Attribute("refines") is { } target && pending.Contains(target.TrimStart('#')))
                .ToList();
            pending.Clear();
            foreach (var orphan in orphans)
            {
                if ((string?)orphan.Attribute("id") is { Length: > 0 } id && removedIds.Add(id))
                {
                    pending.Add(id);
                }

                orphan.Remove();
            }
        }
    }

    private static void CopyEntry(
        ZipArchive destination,
        ZipArchiveEntry entry,
        ArchiveOutputBudget budget,
        CancellationToken cancellationToken
    )
    {
        using var input = entry.OpenRead();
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
        if (entry.Length > maximumBytes || entry.Length > Array.MaxLength)
        {
            throw new InvalidDataException("An EPUB archive entry exceeds the configured size limit.");
        }

        var result = new MemoryStream();
        try
        {
            using var stream = entry.OpenRead();
            Copy(stream, result, cancellationToken, Math.Min(maximumBytes, Array.MaxLength));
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

    private sealed class RefusedEditException(string message) : Exception(message);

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
        if (patch.Title.IsSpecified && string.IsNullOrWhiteSpace(patch.Title.Value))
        {
            throw new EpubException("The edit would remove the last dc:title, which every EPUB package requires.");
        }

        if (patch.Languages.IsSpecified && (patch.Languages.Value ?? []).All(string.IsNullOrWhiteSpace))
        {
            throw new EpubException("The edit would remove the last dc:language, which every EPUB package requires.");
        }
    }
}
