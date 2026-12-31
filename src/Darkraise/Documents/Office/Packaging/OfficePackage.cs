using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Darkraise.Archives;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Documents.Office.Packaging;

/// <summary>
/// The parts of an Office file (Open Packaging Conventions, ECMA-376 part 2): a ZIP archive whose parts name each other
/// through lists of relationships.
/// </summary>
internal sealed class OfficePackage : IDisposable
{
    // What opening a part costs besides its bytes.
    private const int OpeningBytes = 1000;

    private readonly ArchiveFile _archive;
    private readonly OfficeOptions _options;
    private readonly Dictionary<string, ArchiveEntry> _parts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _opened = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _types = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _extensions = new(StringComparer.OrdinalIgnoreCase);
    private int _items;
    private long _readAgain;
    private long _unpacked;

    // What ends the opening of the document; a caller who asks for more of it later has none.
    private CancellationToken _opening;

    private OfficePackage(ArchiveFile archive, OfficeOptions options, CancellationToken cancellationToken)
    {
        _opening = cancellationToken;
        _archive = archive;
        _options = options;
        foreach (ArchiveEntry entry in archive.Entries)
        {
            // Some writers use the separators of Windows; the reader of archives has made them equal.
            if (entry.Kind is ArchiveEntryKind.File)
                _parts.TryAdd(NameOf(entry), entry);
        }

        ReadTypes();
        Root = Relate("", "officeDocument");
    }

    /// <summary>The path of the part that all others belong to; null when none is named.</summary>
    internal string? Root { get; }

    internal IReadOnlyCollection<string> Paths => _parts.Keys;

    /// <summary>Opens a file and reads a document from it, which then owns the package.</summary>
    /// <param name="source">The file. It is disposed with the package, also when this method throws.</param>
    /// <param name="options">The limits.</param>
    /// <param name="read">Makes the document.</param>
    /// <param name="cancellationToken">Ends the opening.</param>
    /// <exception cref="FileFormatException">It is no such file, or it is damaged or protected.</exception>
    internal static T Open<T>(
        IByteSource source,
        OfficeOptions options,
        Func<OfficePackage, T> read,
        CancellationToken cancellationToken
    )
    {
        try
        {
            Span<byte> start = stackalloc byte[8];
            if (source.ReadAt(0, start) == 8 && BinaryPrimitives.ReadUInt64BigEndian(start) == 0xD0CF11E0A1B11AE1)
            {
                throw new UnsupportedFormatException(
                    "The file is protected by a password, or it is one of Office 2003 or older; neither can be read."
                );
            }
        }
        catch
        {
            source.Dispose();
            throw;
        }

        ArchiveFile archive = ArchiveFile.Open(
            source,
            new ArchiveOptions { MaxEntries = options.MaxParts, MaxExpandedBytes = long.MaxValue },
            cancellationToken
        );
        try
        {
            if (archive.Format is not ArchiveFormat.Zip)
                throw new MalformedFileException("An Office file is a ZIP archive, and this is another one.");
            var package = new OfficePackage(archive, options, cancellationToken);
            T document = read(package);
            package._opening = default;
            return document;
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    // The names of parts are those of addresses: a space is written %20.
    private static string NameOf(ArchiveEntry entry) => Uri.UnescapeDataString(entry.Path);

    internal bool Has(string? path) => path is not null && _parts.ContainsKey(path);

    /// <summary>
    /// Opens a part; null when it is not there. What is read again while a document is opened has a limit, so that a small
    /// file cannot name one large part many times.
    /// </summary>
    /// <param name="path">The part.</param>
    /// <param name="isAsked">Whether a caller of the library asks for the part, who may do so as often as they like.</param>
    internal PartReader? OpenXml(string? path, bool isAsked = false)
    {
        if (path is null || !_parts.TryGetValue(path, out ArchiveEntry? entry))
            return null;
        Check(entry);
        if (_opened.Add(path))
            CountUnpacked(entry, ref _unpacked);
        else if (!isAsked && (_readAgain += (entry.Length ?? 0) + OpeningBytes) > _options.MaxPartBytes)
            throw new ImageLimitExceededException($"The document reads more than {_options.MaxPartBytes} bytes again.");
        return new PartReader(_archive.OpenBeside(entry, _opening), _options.MaxPartBytes, _opening);
    }

    internal byte[]? ReadBytes(string path)
    {
        if (!_parts.TryGetValue(path, out ArchiveEntry? entry))
            return null;
        Check(entry);
        if (_opened.Add(path))
            CountUnpacked(entry, ref _unpacked);
        return _archive.ReadEntry(entry, (int)Math.Min(_options.MaxPartBytes, Array.MaxLength), _opening);
    }

    private void Check(ArchiveEntry entry)
    {
        if (entry.Length > _options.MaxPartBytes)
            throw new ImageLimitExceededException($"{entry.Path} is longer than {_options.MaxPartBytes} bytes.");
    }

    // Many names in an archive can stand for the same packed bytes.
    private void CountUnpacked(ArchiveEntry entry, ref long unpacked)
    {
        if ((unpacked += entry.Length ?? _options.MaxPartBytes) > _options.MaxTotalBytes)
            throw new ImageLimitExceededException($"The parts of the file have more than {_options.MaxTotalBytes} bytes.");
    }

    /// <summary>Counts a text that is made anew for each item that names it: one item for 64 characters.</summary>
    internal void CountText(int length) => Count(length >> 6);

    /// <summary>An address with a place in what it leads to; without it when that would be too long.</summary>
    internal string? AddressAt(string? address, string? place)
    {
        if (place is not { Length: > 0 } || (address?.Length ?? 0) + place.Length >= OfficeAddress.MaxLength)
            return address;
        CountText((address?.Length ?? 0) + place.Length);
        return $"{address}#{place}";
    }

    /// <summary>Counts what is kept in memory.</summary>
    internal void Count(int items = 1)
    {
        if ((_items += items) > _options.MaxItems)
            throw new ImageLimitExceededException($"The document has more than {_options.MaxItems} items.");
    }

    /// <summary>The media type of a part.</summary>
    internal string TypeOf(string path) =>
        _types.GetValueOrDefault(path)
        ?? _extensions.GetValueOrDefault(Path.GetExtension(path).TrimStart('.'))
        ?? "application/octet-stream";

    /// <summary>The relationships of a part, or of the package for an empty path.</summary>
    internal List<Relationship> Relationships(string part)
    {
        int slash = part.LastIndexOf('/');
        string folder = part[..(slash + 1)];
        var found = new List<Relationship>();
        using PartReader? xml = OpenXml($"{folder}_rels/{part[(slash + 1)..]}.rels");
        if (xml is null)
            return found;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name != "Relationship" || xml.Get("Id") is not { } id || xml.Get("Target") is not { } target)
                continue;
            string type = xml.Get("Type") ?? "";
            bool isExternal = xml.Get("TargetMode") == "External";
            Count();
            found.Add(new Relationship(id, TypeOfRelation(type), isExternal ? target : Resolve(folder, target), isExternal));
        }

        return found;
    }

    /// <summary>The relationships of a part by their names.</summary>
    internal Dictionary<string, Relationship> RelationshipsById(string part)
    {
        var found = new Dictionary<string, Relationship>(StringComparer.Ordinal);
        foreach (Relationship one in Relationships(part))
            found.TryAdd(one.Id, one);
        return found;
    }

    /// <summary>How long a part is when it is unpacked.</summary>
    internal long LengthOf(string path) => _parts.GetValueOrDefault(path)?.Length ?? 0;

    /// <summary>The path a relationship within the file leads to; null when nothing is there.</summary>
    internal string? Relate(string part, string type) =>
        Relationships(part).FirstOrDefault(one => one.Type == type && !one.IsExternal && Has(one.Target))?.Target;

    // The last word of the address. The strict spelling has two of its own.
    private static string TypeOfRelation(string type) =>
        type[(type.LastIndexOf('/') + 1)..] switch
        {
            "extendedProperties" => "extended-properties",
            "customProperties" => "custom-properties",
            var name => name,
        };

    private static string Resolve(string folder, string target)
    {
        int fragment = target.IndexOfAny(['#', '?']);
        if (fragment >= 0)
            target = target[..fragment];
        target = Uri.UnescapeDataString(target).Replace('\\', '/');
        var parts = new List<string>();
        foreach (
            string part in (target.StartsWith('/') ? target : folder + target).Split('/', StringSplitOptions.RemoveEmptyEntries)
        )
        {
            if (part == ".." && parts.Count > 0)
                parts.RemoveAt(parts.Count - 1);
            else if (part is not ("." or ".."))
                parts.Add(part);
        }

        return string.Join('/', parts);
    }

    private void ReadTypes()
    {
        using PartReader xml =
            OpenXml("[Content_Types].xml")
            ?? throw new MalformedFileException("The archive is no Office file: it does not list its parts.");
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Get("ContentType") is not { } type)
                continue;
            if (xml.Name == "Default" && xml.Get("Extension") is { } extension)
                _extensions.TryAdd(extension, type);
            else if (xml.Name == "Override" && xml.Get("PartName") is { } part)
                _types.TryAdd(Resolve("", part), type);
        }
    }

    /// <summary>Writes the parts into a new archive in their order, some of them with other contents.</summary>
    internal void CopyTo(ZipArchive archive, Dictionary<string, byte[]> changed, CancellationToken cancellationToken)
    {
        var left = new Dictionary<string, byte[]>(changed, StringComparer.OrdinalIgnoreCase);
        long unpacked = 0;
        foreach (ArchiveEntry entry in _archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Kind is not ArchiveEntryKind.File)
                continue;
            if (Encoding.UTF8.GetByteCount(entry.StoredPath) is 0 or > ushort.MaxValue)
                throw new MalformedFileException("A part of the file has no name, or one that is too long.");
            string path = NameOf(entry);
            bool isChanged = left.Remove(path, out byte[]? content);
            // The second of two with one name.
            if (!isChanged && changed.ContainsKey(path))
                continue;
            ZipArchiveEntry copy = archive.CreateEntry(entry.StoredPath, CompressionLevel.Optimal);
            if (entry.Modified is { Year: >= 1980 and <= 2107 } time)
                copy.LastWriteTime = time;
            using Stream target = copy.Open();
            if (isChanged)
            {
                target.Write(content);
                continue;
            }

            Check(entry);
            CountUnpacked(entry, ref unpacked);
            using Stream part = _archive.OpenBeside(entry, cancellationToken);
            part.CopyTo(target);
        }

        foreach ((string path, byte[] content) in left)
        {
            using Stream target = archive.CreateEntry(path, CompressionLevel.Optimal).Open();
            target.Write(content);
        }
    }

    public void Dispose() => _archive.Dispose();
}
