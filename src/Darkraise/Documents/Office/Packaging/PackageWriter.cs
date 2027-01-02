using System.IO.Compression;

namespace Darkraise.Documents.Office.Packaging;

/// <summary>Writes a new Office file part by part. The same parts give the same bytes.</summary>
internal sealed class PackageWriter : IDisposable
{
    // The first time that a ZIP archive can tell.
    private static readonly DateTimeOffset s_time = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly ZipArchive _archive;
    private readonly SortedDictionary<string, string> _types = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, List<Relationship>> _relationships = new(StringComparer.Ordinal);
    private readonly Dictionary<(string From, string Type, string Target), string> _known = [];
    private readonly Dictionary<OfficeImage, string> _images = [];

    private readonly CancellationToken _cancellationToken;

    internal PackageWriter(Stream stream, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        _cancellationToken = cancellationToken;
    }

    /// <summary>Begins a part of XML. Only one can be written at a time.</summary>
    internal PartWriter OpenXml(
        string path,
        string mediaType,
        string root,
        string space,
        params ReadOnlySpan<(string Prefix, string Space)> others
    ) => new(Open(path, mediaType), root, space, _cancellationToken, others);

    /// <summary>Begins a part. Only one can be written at a time.</summary>
    internal Stream Open(string path, string mediaType)
    {
        _types.Add(path, mediaType);
        return OpenEntry(path, CompressionLevel.Optimal);
    }

    private Stream OpenEntry(string path, CompressionLevel level)
    {
        ZipArchiveEntry entry = _archive.CreateEntry(path, level);
        entry.LastWriteTime = s_time;
        return entry.Open();
    }

    /// <summary>Lets a part name another part, or an address outside.</summary>
    /// <param name="from">The path of the part; empty for the file itself.</param>
    /// <param name="type">The type, in full or as its last word.</param>
    /// <param name="target">The path or the address.</param>
    /// <param name="isExternal">Whether it is outside.</param>
    /// <returns>The name that the part calls it by.</returns>
    internal string Relate(string from, string type, string target, bool isExternal = false)
    {
        if (!_relationships.TryGetValue(from, out List<Relationship>? all))
            _relationships[from] = all = [];
        if (!type.Contains('/', StringComparison.Ordinal))
            type = $"{OfficeNamespaces.Relations}/{type}";
        // A document may lead to one address many times.
        if (_known.TryGetValue((from, type, target), out string? known))
            return known;
        string id = $"rId{all.Count + 1}";
        all.Add(new Relationship(id, type, target, isExternal));
        return _known[(from, type, target)] = id;
    }

    /// <summary>Adds a picture's file for a part.</summary>
    /// <param name="folder">The folder it goes to.</param>
    /// <param name="from">The part that shows it.</param>
    /// <param name="image">The picture.</param>
    /// <returns>The name that the part calls it by.</returns>
    /// <remarks>Parts of the archive are written one at a time, so it is kept until the end.</remarks>
    internal string AddImage(string folder, string from, OfficeImage image)
    {
        if (image.Address is { } address)
            return Relate(from, "image", address, isExternal: true);
        if (!_images.TryGetValue(image, out string? path))
        {
            string extension = image.MediaType switch
            {
                "image/jpeg" => "jpeg",
                "image/svg+xml" => "svg",
                { } type when type.StartsWith("image/", StringComparison.Ordinal) => type[
                    (type.LastIndexOfAny(['/', '-']) + 1)..
                ],
                _ => "bin",
            };
            _images[image] = path = $"{folder}/image{_images.Count + 1}.{extension}";
            _types.Add(path, image.MediaType);
        }

        return Relate(from, "image", path);
    }

    /// <summary>Writes the pictures, the relationships and the list of the parts.</summary>
    internal void Finish(OfficeProperties properties)
    {
        OfficePropertiesWriter.Write(this, properties);
        foreach ((OfficeImage image, string path) in _images)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            using Stream stream = OpenEntry(path, CompressionLevel.Optimal);
            stream.Write(image.Read());
        }

        foreach ((string part, List<Relationship> all) in _relationships)
        {
            int slash = part.LastIndexOf('/');
            using var xml = new PartWriter(
                OpenEntry($"{part[..(slash + 1)]}_rels/{part[(slash + 1)..]}.rels", CompressionLevel.Optimal),
                "Relationships",
                OfficeNamespaces.PackageRelations,
                _cancellationToken
            );
            foreach (Relationship one in all)
                xml.Start("Relationship")
                    .Set("Id", one.Id)
                    .Set("Type", one.Type)
                    .Set("Target", one.IsExternal ? one.Target : "/" + one.Target)
                    .Set("TargetMode", one.IsExternal ? "External" : null)
                    .End();
        }

        using var types = new PartWriter(
            OpenEntry("[Content_Types].xml", CompressionLevel.Optimal),
            "Types",
            "http://schemas.openxmlformats.org/package/2006/content-types",
            _cancellationToken
        );
        types
            .Start("Default")
            .Set("Extension", "rels")
            .Set("ContentType", "application/vnd.openxmlformats-package.relationships+xml")
            .End();
        types.Start("Default").Set("Extension", "xml").Set("ContentType", "application/xml").End();
        foreach ((string path, string type) in _types)
            types.Start("Override").Set("PartName", "/" + path).Set("ContentType", type).End();
    }

    public void Dispose() => _archive.Dispose();
}
