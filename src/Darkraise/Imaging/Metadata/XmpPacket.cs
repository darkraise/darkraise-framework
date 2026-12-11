namespace Darkraise.Imaging.Metadata;

/// <summary>
/// An XMP packet: its namespace declarations and its top-level properties. The model is immutable: <see cref="Set"/>
/// and <see cref="Remove"/> return a new packet.
/// </summary>
/// <remarks>
/// A path is a property's local name, followed by <c>/prefix:field</c> for each structure field below it, such as
/// <c>CreatorContactInfo/Iptc4xmpCore:CiAdrCity</c>. A field's prefix is resolved through the packet's declarations,
/// then through the prefixes of the common XMP namespaces.
/// </remarks>
public sealed class XmpPacket
{
    private static readonly Dictionary<string, string> WellKnownPrefixes = new(StringComparer.Ordinal)
    {
        ["x"] = "adobe:ns:meta/",
        ["rdf"] = "http://www.w3.org/1999/02/22-rdf-syntax-ns#",
        ["dc"] = "http://purl.org/dc/elements/1.1/",
        ["xmp"] = "http://ns.adobe.com/xap/1.0/",
        ["xmpRights"] = "http://ns.adobe.com/xap/1.0/rights/",
        ["xmpMM"] = "http://ns.adobe.com/xap/1.0/mm/",
        ["xmpNote"] = "http://ns.adobe.com/xmp/note/",
        ["xmpidq"] = "http://ns.adobe.com/xmp/Identifier/qual/1.0/",
        ["photoshop"] = "http://ns.adobe.com/photoshop/1.0/",
        ["exif"] = "http://ns.adobe.com/exif/1.0/",
        ["exifEX"] = "http://cipa.jp/exif/1.0/",
        ["tiff"] = "http://ns.adobe.com/tiff/1.0/",
        ["aux"] = "http://ns.adobe.com/exif/1.0/aux/",
        ["Iptc4xmpCore"] = "http://iptc.org/std/Iptc4xmpCore/1.0/xmlns/",
        ["Iptc4xmpExt"] = "http://iptc.org/std/Iptc4xmpExt/2008-02-29/",
        ["cc"] = "http://creativecommons.org/ns#",
    };

    internal XmpPacket(
        IReadOnlyDictionary<string, string> namespaces,
        IReadOnlyList<XmpProperty> properties,
        string about,
        bool isIncomplete
    )
    {
        Namespaces = ReadOnlyViews.Of(namespaces);
        Properties = ReadOnlyViews.Of(properties);
        About = about;
        IsIncomplete = isIncomplete;
    }

    /// <summary>The namespace declarations, from namespace URI to prefix; the first declaration of a URI wins.</summary>
    public IReadOnlyDictionary<string, string> Namespaces { get; }

    /// <summary>The top-level properties, in the order they were read or set.</summary>
    public IReadOnlyList<XmpProperty> Properties { get; }

    /// <summary>
    /// Whether part of the packet could not be read (a JPEG extended XMP chunk with a wrong offset or digest); an edit
    /// of such a packet is refused.
    /// </summary>
    public bool IsIncomplete { get; }

    internal static XmpPacket Empty { get; } = new(new Dictionary<string, string>(), [], "", false);

    // The source's rdf:about, written back unchanged.
    internal string About { get; }

    /// <summary>Returns a property or a structure field, or <see langword="null"/> when it is absent.</summary>
    /// <param name="ns">The namespace URI of the top-level property.</param>
    /// <param name="path">The property's local name, with <c>/prefix:field</c> for each structure field.</param>
    /// <returns>The value, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentException">A field's prefix is unknown.</exception>
    public XmpProperty? Get(string ns, string path)
    {
        var steps = Parse(ns, path);
        var current = Find(Properties, steps[0].Namespace, steps[0].Name);
        for (int i = 1; i < steps.Length && current is not null; i++)
        {
            current = current.Kind == XmpPropertyKind.Struct ? current.Field(steps[i].Namespace, steps[i].Name) : null;
        }

        return current;
    }

    /// <summary>
    /// Returns a new packet with the property or field set, replacing a value already there; a missing structure on the
    /// path is created.
    /// </summary>
    /// <param name="ns">The namespace URI of the top-level property.</param>
    /// <param name="path">The property's local name, with <c>/prefix:field</c> for each structure field.</param>
    /// <param name="value">The value; its name is replaced by the path's.</param>
    /// <returns>The new packet.</returns>
    /// <exception cref="ArgumentException">A field's prefix is unknown, or a step of the path is not a structure.</exception>
    public XmpPacket Set(string ns, string path, XmpProperty value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var steps = Parse(ns, path);
        var top = Find(Properties, steps[0].Namespace, steps[0].Name);
        var replacement = SetIn(top, steps, 0, value, path);
        return new XmpPacket(Namespaces, Replace(Properties, top, replacement), About, IsIncomplete);
    }

    /// <summary>Returns a new packet without the property or field; the packet itself when it is absent.</summary>
    /// <param name="ns">The namespace URI of the top-level property.</param>
    /// <param name="path">The property's local name, with <c>/prefix:field</c> for each structure field.</param>
    /// <returns>The new packet.</returns>
    /// <exception cref="ArgumentException">A field's prefix is unknown.</exception>
    public XmpPacket Remove(string ns, string path)
    {
        var steps = Parse(ns, path);
        var top = Find(Properties, steps[0].Namespace, steps[0].Name);
        if (top is null)
        {
            return this;
        }

        var replacement = RemoveIn(top, steps, 0);
        if (ReferenceEquals(replacement, top))
        {
            return this;
        }

        return new XmpPacket(Namespaces, Replace(Properties, top, replacement), About, IsIncomplete);
    }

    /// <summary>
    /// Writes the packet as canonical RDF/XML: one <c>rdf:Description</c>, UTF-8, inside an <c>&lt;?xpacket?&gt;</c>
    /// wrapper with whitespace padding so the packet can grow in place.
    /// </summary>
    /// <param name="padding">The bytes of whitespace before the closing processing instruction.</param>
    /// <returns>The packet bytes.</returns>
    /// <exception cref="NotSupportedException">A value holds a character XML cannot represent.</exception>
    public byte[] ToBytes(int padding = 2048) => Xmp.XmpWriter.Write(this, padding);

    internal static string? CommonPrefix(string ns)
    {
        foreach (var (prefix, uri) in WellKnownPrefixes)
        {
            if (uri == ns)
            {
                return prefix;
            }
        }

        return null;
    }

    internal XmpPacket WithIncomplete() => new(Namespaces, Properties, About, true);

    internal XmpPacket WithProperties(IReadOnlyList<XmpProperty> properties) => new(Namespaces, properties, About, IsIncomplete);

    // The packet with another packet's properties and declarations added; a property this packet holds wins.
    internal XmpPacket Merge(XmpPacket other)
    {
        var namespaces = new Dictionary<string, string>(Namespaces, StringComparer.Ordinal);
        foreach (var (uri, prefix) in other.Namespaces)
        {
            namespaces.TryAdd(uri, prefix);
        }

        var properties = new List<XmpProperty>(Properties);
        var seen = Properties.Select(p => (p.Namespace, p.Name)).ToHashSet();
        foreach (var property in other.Properties)
        {
            if (seen.Add((property.Namespace, property.Name)))
            {
                properties.Add(property);
            }
        }

        return new XmpPacket(namespaces, properties, About, IsIncomplete);
    }

    private static XmpProperty SetIn(
        XmpProperty? current,
        (string Namespace, string Name)[] steps,
        int at,
        XmpProperty value,
        string path
    )
    {
        var (ns, name) = steps[at];
        if (at == steps.Length - 1)
        {
            return value.Named(ns, name);
        }

        if (current is null)
        {
            current = XmpProperty.Struct(ns, name, []);
        }
        else if (current.Kind != XmpPropertyKind.Struct)
        {
            throw new ArgumentException($"'{name}' in '{path}' is not a structure.", nameof(path));
        }

        var next = steps[at + 1];
        var field = current.Field(next.Namespace, next.Name);
        var replacement = SetIn(field, steps, at + 1, value, path);
        return current.WithFields(Replace(current.Fields, field, replacement));
    }

    // Returns current itself when nothing below it was removed, null when current itself goes.
    private static XmpProperty? RemoveIn(XmpProperty current, (string Namespace, string Name)[] steps, int at)
    {
        if (at == steps.Length - 1)
        {
            return null;
        }

        if (current.Kind != XmpPropertyKind.Struct)
        {
            return current;
        }

        var next = steps[at + 1];
        var field = current.Field(next.Namespace, next.Name);
        if (field is null)
        {
            return current;
        }

        var replacement = RemoveIn(field, steps, at + 1);
        return ReferenceEquals(replacement, field) ? current : current.WithFields(Replace(current.Fields, field, replacement));
    }

    private static XmpProperty[] Replace(IReadOnlyList<XmpProperty> list, XmpProperty? old, XmpProperty? replacement)
    {
        if (old is null)
        {
            return replacement is null ? [.. list] : [.. list, replacement];
        }

        var result = new List<XmpProperty>(list.Count);
        foreach (var item in list)
        {
            if (!ReferenceEquals(item, old))
            {
                result.Add(item);
            }
            else if (replacement is not null)
            {
                result.Add(replacement);
            }
        }

        return [.. result];
    }

    private static XmpProperty? Find(IReadOnlyList<XmpProperty> list, string ns, string name)
    {
        foreach (var property in list)
        {
            if (property.Namespace == ns && property.Name == name)
            {
                return property;
            }
        }

        return null;
    }

    private (string Namespace, string Name)[] Parse(string ns, string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(ns);
        ArgumentException.ThrowIfNullOrEmpty(path);
        string[] parts = path.Split('/');
        var steps = new (string, string)[parts.Length];
        steps[0] = (ns, parts[0]);
        for (int i = 1; i < parts.Length; i++)
        {
            int colon = parts[i].IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0 || colon == parts[i].Length - 1)
            {
                throw new ArgumentException($"The field '{parts[i]}' in '{path}' has no prefix.", nameof(path));
            }

            string prefix = parts[i][..colon];
            steps[i] = (ResolvePrefix(prefix, path), parts[i][(colon + 1)..]);
        }

        if (Array.Exists(steps, s => s.Item2.Length == 0))
        {
            throw new ArgumentException($"The path '{path}' has an empty step.", nameof(path));
        }

        // The writer emits each step as an element name, so a step that is no XML name would break the packet.
        foreach (var (_, name) in steps)
        {
            if (!System.Xml.XmlConvert.IsStartNCNameChar(name[0]) || !name.All(System.Xml.XmlConvert.IsNCNameChar))
            {
                throw new ArgumentException($"The step '{name}' in '{path}' is not an XML name.", nameof(path));
            }
        }

        return steps;
    }

    private string ResolvePrefix(string prefix, string path)
    {
        foreach (var (uri, declared) in Namespaces)
        {
            if (declared == prefix)
            {
                return uri;
            }
        }

        return WellKnownPrefixes.TryGetValue(prefix, out var known)
            ? known
            : throw new ArgumentException($"The prefix '{prefix}' in '{path}' is not declared.", nameof(path));
    }
}
