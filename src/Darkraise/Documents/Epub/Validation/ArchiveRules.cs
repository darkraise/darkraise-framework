using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>The rules of the archive and of the files in <c>META-INF</c>.</summary>
internal sealed class ArchiveRules(ValidationContext context, string name)
{
    private const string PackageType = "application/oebps-package+xml";
    private const string ContainerPath = "META-INF/container.xml";
    private const int MaxPath = 1024;

    // No deflated byte gives more than 1,032.
    private const int MaxRatio = 1100;

    private const string Encryption = "http://www.w3.org/2001/04/xmlenc#";

    private static readonly XNamespace s_ocf = PackageGrammar.Container;

    private readonly Dictionary<string, Func<byte[]>> _files = new(StringComparer.Ordinal);
    private long _expanded;

    /// <summary>The files that are encrypted, with how.</summary>
    internal Dictionary<string, string> Encrypted { get; } = new(StringComparer.Ordinal);

    internal IReadOnlyDictionary<string, Func<byte[]>> Files => _files;

    /// <summary>Checks the archive as a file; null when it cannot be opened.</summary>
    internal ZipArchive? Open(Stream stream)
    {
        long start = stream.Position;
        Span<byte> head = stackalloc byte[58];
        head = head[..stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)];
        stream.Position = start;
        if (head.Length == 0)
        {
            context.Error("PKG-003", name, null, "The file is empty.");
            context.Fatal("PKG-008", name, null, "The book cannot be opened: the zip file is empty.");
            return null;
        }

        if (!head.StartsWith("PK"u8))
        {
            context.Fatal("PKG-004", name, null, "The file is no zip archive.");
            context.Fatal("PKG-008", name, null, "The book cannot be opened: it is no zip archive.");
            return null;
        }

        ZipArchive? archive = null;
        try
        {
            archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true, Encoding.UTF8);
            _ = archive.Entries.Count;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or ArgumentException)
        {
            archive?.Dispose();
            context.Fatal("PKG-008", name, null, $"The book cannot be opened: the zip file is damaged ({error.Message}).");
            return null;
        }

        if (!CheckEntries(archive))
        {
            archive.Dispose();
            return null;
        }

        CheckTypeFile(head);
        return archive;
    }

    private bool CheckEntries(ZipArchive archive)
    {
        EpubPackageOptions limits = context.Options.Package;
        var folded = new Dictionary<string, string>(StringComparer.Ordinal);
        if (archive.Entries.Count > limits.MaxEntries)
        {
            context.Fatal("PKG-008", name, null, $"The archive has more than {limits.MaxEntries} files.");
            return false;
        }

        HashSet<string> parents = [];
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string path = entry.FullName;
            if (path.Contains('\uFFFD', StringComparison.Ordinal))
            {
                context.Fatal("PKG-027", name, null, $"The name '{path}' is not written in UTF-8.");
                return false;
            }

            if (path.Length > MaxPath)
            {
                context.Fatal("PKG-008", name, null, $"The name '{path}' has more than {MaxPath} characters.");
                return false;
            }

            for (int slash = path.LastIndexOf('/'); slash > 0; slash = path.LastIndexOf('/', slash - 1))
            {
                if (slash != path.Length - 1 && !parents.Add(path[..slash]))
                    break;
            }
        }

        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string path = entry.FullName;
            if (path.EndsWith('/'))
            {
                if (!parents.Contains(path[..^1]))
                    context.Warn("PKG-014", name, null, $"The folder '{path}' is empty.");
                continue;
            }

            if (entry.Length > limits.MaxEntryBytes)
            {
                context.Fatal("PKG-008", name, null, $"The file '{path}' is larger than {limits.MaxEntryBytes} bytes.");
                return false;
            }

            if (entry.Length > limits.MaxCompressionRatio * entry.CompressedLength)
            {
                context.Fatal("PKG-008", name, null, $"The file '{path}' is packed smaller than a book's files are.");
                return false;
            }

            if (!folded.TryAdd(FileNames.Fold(path), path))
                context.Error(
                    "OPF-060",
                    name,
                    null,
                    $"The archive has the name '{path}' twice, or one that some systems take for it."
                );
            FileNames.Check(context, path);
            _files.TryAdd(path.Normalize(NormalizationForm.FormC), () => Read(entry));
        }

        return true;
    }

    private byte[] Read(ZipArchiveEntry entry)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        EpubPackageOptions limits = context.Options.Package;
        _expanded += entry.Length;
        if (_expanded > limits.MaxExpandedBytes)
            throw new InvalidDataException($"The book has more than {limits.MaxExpandedBytes} bytes.");
        using Stream stream = entry.Open();
        byte[] bytes = new byte[Math.Min(entry.Length, (entry.CompressedLength * MaxRatio) + 64)];
        int count = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        return count == bytes.Length ? bytes : bytes[..count];
    }

    private void CheckTypeFile(ReadOnlySpan<byte> head)
    {
        bool isFirst =
            head.Length >= 38
            && BinaryPrimitives.ReadUInt16LittleEndian(head[26..]) == 8
            && head.Slice(30, 8).SequenceEqual("mimetype"u8);
        if (!isFirst)
        {
            context.Error("PKG-006", name, null, "The first file of the archive is not \"mimetype\".");
            return;
        }

        if (BinaryPrimitives.ReadUInt16LittleEndian(head[28..]) != 0)
            context.Error("PKG-005", name, null, "The file \"mimetype\" has an extra field in the archive.");
        if (BinaryPrimitives.ReadUInt16LittleEndian(head[8..]) != 0)
            context.Error("PKG-007", name, null, "The file \"mimetype\" is compressed.");
        else
            CheckType(_files.GetValueOrDefault("mimetype"));
    }

    private void CheckType(Func<byte[]>? file)
    {
        if (file is null)
            context.Error("PKG-006", name, null, "There is no file \"mimetype\".");
        else if (!file().AsSpan().SequenceEqual("application/epub+zip"u8))
            context.Error(
                "PKG-007",
                name,
                null,
                "The file \"mimetype\" has to hold \"application/epub+zip\" with no whitespace."
            );
    }

    /// <summary>Takes a book that is not in an archive.</summary>
    internal void Take(IEnumerable<KeyValuePair<string, byte[]>> files)
    {
        foreach ((string path, byte[] bytes) in files)
        {
            _files[path.Normalize(NormalizationForm.FormC)] = () => bytes;
            FileNames.Check(context, path);
        }

        CheckType(_files.GetValueOrDefault("mimetype"));
    }

    /// <summary>The package documents of the book; null when it cannot be read any further.</summary>
    internal List<string>? CheckContainer()
    {
        CheckEncryption();
        if (_files.TryGetValue("META-INF/signatures.xml", out Func<byte[]>? signatures))
            CheckRoot("META-INF/signatures.xml", signatures(), "signatures");
        if (!_files.TryGetValue(ContainerPath, out Func<byte[]>? container))
        {
            context.Fatal("RSC-002", name, null, $"There is no file \"{ContainerPath}\".");
            return null;
        }

        if (XmlFile.Read(context, ContainerPath, container()) is not { } file)
            return null;
        PackageGrammar.Ocf.Check(context, ContainerPath, file.Root);
        var packages = new List<string>();
        bool hasType = false;
        foreach (XElement root in file.Root.Descendants(s_ocf + "rootfile"))
        {
            string? path = (string?)root.Attribute("full-path"),
                type = ((string?)root.Attribute("media-type"))?.Trim();
            if (path is null)
                context.Error("OPF-016", ContainerPath, root, "The element \"rootfile\" has no \"full-path\" attribute.");
            else if (path.Trim().Length == 0)
                context.Error("OPF-017", ContainerPath, root, "The \"full-path\" attribute is empty.");
            else if (type == PackageType)
            {
                hasType = true;
                packages.Add(path.Trim());
            }
        }

        if (!hasType)
        {
            context.Error("RSC-003", ContainerPath, null, $"The container names no file of the type \"{PackageType}\".");
            return null;
        }

        for (int i = packages.Count - 1; i >= 0; i--)
        {
            if (_files.ContainsKey(packages[i]))
                continue;
            context.Fatal("OPF-002", ContainerPath, null, $"There is no package document '{packages[i]}'.");
            packages.RemoveAt(i);
        }

        return packages;
    }

    private void CheckEncryption()
    {
        const string path = "META-INF/encryption.xml";
        if (!_files.TryGetValue(path, out Func<byte[]>? bytes) || CheckRoot(path, bytes(), "encryption") is not { } root)
            return;
        XNamespace enc = Encryption,
            compression = "http://www.idpf.org/2016/encryption#compression";
        // Identifiers of encryption have a capital letter.
        foreach (
            IGrouping<string, XElement> same in root.Descendants()
                .Where(one => one.Attribute("Id") is not null)
                .GroupBy(one => ((string)one.Attribute("Id")!).Trim())
        )
        {
            if (same.Skip(1).Any())
            {
                foreach (XElement one in same)
                    context.Schema(path, one, $"Duplicate \"{same.Key}\"");
            }
        }

        foreach (XElement one in root.Descendants(compression + "Compression"))
        {
            if ((string?)one.Attribute("Method") is not ("0" or "8"))
                context.Schema(path, one, "value of attribute \"Method\" is invalid; must be \"0\" or \"8\"");
            if (!ulong.TryParse((string?)one.Attribute("OriginalLength"), out _))
                context.Schema(path, one, "value of attribute \"OriginalLength\" is invalid; must be an integer");
        }

        foreach (XElement data in root.Descendants(enc + "EncryptedData"))
        {
            string algorithm = (string?)data.Element(enc + "EncryptionMethod")?.Attribute("Algorithm") ?? "";
            foreach (XElement reference in data.Descendants(enc + "CipherReference"))
            {
                string file = Uri.UnescapeDataString((string?)reference.Attribute("URI") ?? "");
                Encrypted[file] = algorithm;
                if (algorithm is not (Protection.EpubEncryption.IdpfAlgorithm or Protection.EpubEncryption.AdobeAlgorithm))
                    context.Usage("RSC-004", file, null, "The file is encrypted and was not checked.");
            }
        }
    }

    private XElement? CheckRoot(string path, byte[] bytes, string element)
    {
        if (XmlFile.Read(context, path, bytes) is not { } file)
            return null;
        if (file.Root.Name == s_ocf + element)
            return file.Root;
        context.Schema(
            path,
            file.Root,
            $"element \"{file.Root.Name.LocalName}\" not allowed anywhere; expected element \"{element}\""
        );
        return null;
    }

    /// <summary>Checks the files of the archive against the manifest.</summary>
    internal void CheckManifest(Publication book, bool isOnly)
    {
        foreach (string path in _files.Keys)
        {
            bool isListed = book.ByPath.ContainsKey(path);
            if (path.StartsWith("META-INF/", StringComparison.Ordinal))
            {
                if (isListed)
                    context.Error("PKG-025", path, null, "A file of the book may not be in \"META-INF\".");
            }
            else if (!isListed && isOnly && path != "mimetype" && path != book.PackagePath)
            {
                context.Usage("OPF-003", path, null, "The manifest does not name the file.");
            }
        }

        foreach (ManifestItem item in book.Items.Where(one => !one.IsRemote && one.Url.Kind == UrlKind.Local))
        {
            if (!_files.ContainsKey(item.Path))
            {
                if (item.Path != book.PackagePath && !item.Url.Leaks)
                    context.Error("RSC-001", book.PackagePath, item.Element, $"There is no file '{item.Path}'.");
                continue;
            }

            if (Encrypted.TryGetValue(item.Path, out string? algorithm) && algorithm == Protection.EpubEncryption.IdpfAlgorithm)
            {
                context.Usage("OBS-001", item.Path, null, "the font obfuscation is outdated");
                if (!MediaTypes.IsFont(item.MediaType) || !MediaTypes.IsCore(item.MediaType))
                    context.Error(
                        "PKG-026",
                        item.Path,
                        null,
                        $"Only fonts may be obfuscated, and this is of the type '{item.MediaType}'."
                    );
            }
        }
    }
}
