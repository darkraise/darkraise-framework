using System.Text;
using System.Xml;

namespace Darkraise.Imaging.Metadata.Xmp;

// Reads an XMP packet's RDF/XML (spec §3): element and attribute properties, rdf:parseType="Resource", rdf:Bag, Seq
// and Alt, xml:lang, qualifiers through rdf:value, several rdf:Description elements and rdf:resource. Any other form
// (a property without a namespace, mixed value forms, a non-rdf:li array item) makes the packet unparsed. The XML is read into a small tree first, every element counted against
// MaxXmpElements and MaxXmpDepth, with DTDs prohibited and no resolver, so no entity or external file is ever read.
internal static class XmpReader
{
    private const string RdfNs = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private const string XmlNs = "http://www.w3.org/XML/1998/namespace";
    private const string XmlnsNs = "http://www.w3.org/2000/xmlns/";
    private const int NodesPerCancellationCheck = 4_096;

    public static XmpPacket? Read(
        ReadOnlySpan<byte> packet,
        MetadataReadOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(warnings);
        try
        {
            return Parse(packet, options.Limits, cancellationToken);
        }
        catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException && !options.Strict)
        {
            warnings.Add(new MetadataWarning(MetadataWarningKind.Xmp, 0, e.GetType().Name, e.Message));
            return null;
        }
    }

    private static XmpPacket Parse(ReadOnlySpan<byte> packet, MetadataLimits limits, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (packet.Length > limits.MaxBlockBytes)
        {
            throw new ImageLimitExceededException(
                $"The XMP packet takes {packet.Length} bytes, more than the limit of {limits.MaxBlockBytes}."
            );
        }

        // Writers pad a packet with NULs after its trailer; XML refuses them.
        int length = packet.Length;
        while (length > 0 && packet[length - 1] == 0)
        {
            length--;
        }

        var namespaces = new Dictionary<string, string>(StringComparer.Ordinal);
        var root = ReadTree(packet[..length].ToArray(), limits, namespaces, cancellationToken);
        var rdf = FindRdf(root) ?? throw new MalformedFileException("The XMP packet has no rdf:RDF element.");

        string about = "";
        var properties = new List<XmpProperty>();
        var seen = new HashSet<(string, string)>();
        foreach (var description in rdf.Children)
        {
            if (!description.Is(RdfNs, "Description"))
            {
                throw new MalformedFileException(
                    $"The XMP packet has a typed node <{description.Local}>, which this module does not read."
                );
            }

            foreach (var attribute in description.Attributes)
            {
                if (attribute.Namespace == RdfNs)
                {
                    if (attribute.Local != "about")
                    {
                        throw Unsupported("rdf:" + attribute.Local);
                    }

                    if (about.Length == 0)
                    {
                        about = attribute.Value;
                    }
                }
                else if (attribute.Namespace != XmlNs)
                {
                    Add(properties, seen, SimpleOf(attribute));
                }
            }

            foreach (var element in description.Children)
            {
                Add(properties, seen, Property(element, element.Namespace, element.Local));
            }
        }

        return new XmpPacket(namespaces, properties, about, false);
    }

    private static Node ReadTree(
        byte[] bytes,
        MetadataLimits limits,
        Dictionary<string, string> namespaces,
        CancellationToken cancellationToken
    )
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = limits.MaxBlockBytes,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        };

        Node? root = null;
        var open = new Stack<Node>();
        long elements = 0;
        long attributes = 0;
        long nodes = 0;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = XmlReader.Create(stream, settings);
            while (reader.Read())
            {
                if (++nodes % NodesPerCancellationCheck == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        if (++elements > limits.MaxXmpElements)
                        {
                            throw new ImageLimitExceededException(
                                $"The XMP packet has more than {limits.MaxXmpElements} elements."
                            );
                        }

                        if (reader.Depth + 1 > limits.MaxXmpDepth)
                        {
                            throw new ImageLimitExceededException(
                                $"The XMP packet nests elements deeper than {limits.MaxXmpDepth} levels."
                            );
                        }

                        var node = new Node(reader.NamespaceURI, reader.LocalName);
                        ReadAttributes(reader, node, namespaces);
                        attributes += node.Attributes.Count;
                        if (attributes > limits.MaxXmpElements)
                        {
                            throw new ImageLimitExceededException(
                                $"The XMP packet has more than {limits.MaxXmpElements} attributes."
                            );
                        }

                        if (open.TryPeek(out var parent))
                        {
                            parent.Children.Add(node);
                        }
                        else
                        {
                            root = node;
                        }

                        if (!reader.IsEmptyElement)
                        {
                            open.Push(node);
                        }

                        break;
                    case XmlNodeType.EndElement:
                        open.Pop();
                        break;
                    case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                        if (open.TryPeek(out var holder))
                        {
                            (holder.Text ??= new StringBuilder()).Append(reader.Value);
                        }

                        break;
                }
            }
        }
        catch (XmlException e)
        {
            throw new MalformedFileException($"The XMP packet is not well-formed XML: {e.Message}", e);
        }

        return root ?? throw new MalformedFileException("The XMP packet has no root element.");
    }

    private static void ReadAttributes(XmlReader reader, Node node, Dictionary<string, string> namespaces)
    {
        while (reader.MoveToNextAttribute())
        {
            if (reader.NamespaceURI == XmlnsNs)
            {
                if (reader.Prefix == "xmlns")
                {
                    namespaces.TryAdd(reader.Value, reader.LocalName);
                }

                continue;
            }

            node.Attributes.Add(new Attribute(reader.NamespaceURI, reader.LocalName, reader.Value));
        }

        reader.MoveToElement();
    }

    private static Node? FindRdf(Node node)
    {
        if (node.Is(RdfNs, "RDF"))
        {
            return node;
        }

        foreach (var child in node.Children)
        {
            if (FindRdf(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static XmpProperty Property(Node element, string ns, string name)
    {
        if (ns.Length == 0)
        {
            throw new MalformedFileException($"The XMP property <{element.Local}> has no namespace.");
        }

        string? language = null;
        string? resource = null;
        string? parseType = null;
        var fieldAttributes = new List<Attribute>();
        foreach (var attribute in element.Attributes)
        {
            if (attribute.Namespace == XmlNs)
            {
                if (attribute.Local == "lang")
                {
                    language = attribute.Value;
                }
            }
            else if (attribute.Namespace == RdfNs)
            {
                switch (attribute.Local)
                {
                    case "resource":
                        resource = attribute.Value;
                        break;
                    case "parseType":
                        parseType = attribute.Value;
                        break;
                    default:
                        throw Unsupported("rdf:" + attribute.Local);
                }
            }
            else
            {
                fieldAttributes.Add(attribute);
            }
        }

        bool hasText = !string.IsNullOrWhiteSpace(element.Text?.ToString());
        if (parseType is not null)
        {
            if (parseType != "Resource")
            {
                throw Unsupported($"rdf:parseType=\"{parseType}\"");
            }

            if (resource is not null || hasText)
            {
                throw new MalformedFileException($"The XMP property {name} mixes rdf:parseType with a value.");
            }

            return Resource(ns, name, language, FieldsOf(fieldAttributes, element.Children));
        }

        if (resource is not null)
        {
            if (element.Children.Count > 0 || hasText)
            {
                throw new MalformedFileException($"The XMP property {name} has both rdf:resource and content.");
            }

            return new XmpProperty(
                ns,
                name,
                XmpPropertyKind.Simple,
                resource,
                true,
                language,
                [],
                [],
                FieldsOf(fieldAttributes, [])
            );
        }

        if (element.Children.Count == 0)
        {
            if (fieldAttributes.Count > 0)
            {
                return hasText
                    ? throw new MalformedFileException($"The XMP property {name} has both field attributes and text.")
                    : Resource(ns, name, language, FieldsOf(fieldAttributes, []));
            }

            string value = element.Text?.ToString() ?? "";
            return new XmpProperty(ns, name, XmpPropertyKind.Simple, value, false, language, [], [], []);
        }

        if (hasText || fieldAttributes.Count > 0 || element.Children.Count != 1)
        {
            throw new MalformedFileException($"The XMP property {name} does not hold one value node.");
        }

        var child = element.Children[0];
        CheckNodeAttributes(child);
        if (child.Namespace == RdfNs && child.Local is "Bag" or "Seq" or "Alt")
        {
            var kind = child.Local switch
            {
                "Bag" => XmpPropertyKind.Bag,
                "Seq" => XmpPropertyKind.Seq,
                _ => XmpPropertyKind.Alt,
            };
            var items = new List<XmpProperty>(child.Children.Count);
            foreach (var li in child.Children)
            {
                if (!li.Is(RdfNs, "li"))
                {
                    throw new MalformedFileException($"The XMP array {name} holds <{li.Local}> instead of rdf:li.");
                }

                items.Add(Property(li, RdfNs, "li").Named("", ""));
            }

            return new XmpProperty(ns, name, kind, null, false, language, items, [], []);
        }

        if (child.Is(RdfNs, "Description"))
        {
            var attributes = child.Attributes.Where(a => a.Namespace is not (RdfNs or XmlNs)).ToList();
            return Resource(ns, name, language, FieldsOf(attributes, child.Children));
        }

        throw new MalformedFileException(
            $"The XMP property {name} holds a typed node <{child.Local}>, which this module does not read."
        );
    }

    // A resource is a structure, or a qualified simple value when one of its fields is rdf:value.
    private static XmpProperty Resource(string ns, string name, string? language, List<XmpProperty> fields)
    {
        int at = fields.FindIndex(f => f.Namespace == RdfNs && f.Name == "value");
        if (at < 0)
        {
            if (fields.Exists(f => f.Namespace == RdfNs))
            {
                throw new MalformedFileException($"The XMP structure {name} holds an RDF element as a field.");
            }

            return new XmpProperty(ns, name, XmpPropertyKind.Struct, null, false, language, [], fields, []);
        }

        var value = fields[at];
        fields.RemoveAt(at);
        if (fields.Exists(f => f.Namespace == RdfNs))
        {
            throw new MalformedFileException($"The XMP property {name} holds an RDF element as a qualifier.");
        }

        return new XmpProperty(
            ns,
            name,
            value.Kind,
            value.Value,
            value.IsUri,
            language ?? value.Language,
            value.Items,
            value.Fields,
            [.. value.Qualifiers, .. fields]
        );
    }

    private static List<XmpProperty> FieldsOf(List<Attribute> attributes, List<Node> elements)
    {
        var fields = new List<XmpProperty>(attributes.Count + elements.Count);
        foreach (var attribute in attributes)
        {
            fields.Add(SimpleOf(attribute));
        }

        foreach (var element in elements)
        {
            fields.Add(Property(element, element.Namespace, element.Local));
        }

        return fields;
    }

    private static XmpProperty SimpleOf(Attribute attribute) =>
        attribute.Namespace.Length == 0
            ? throw new MalformedFileException($"The XMP attribute {attribute.Local} has no namespace.")
            : new XmpProperty(
                attribute.Namespace,
                attribute.Local,
                XmpPropertyKind.Simple,
                attribute.Value,
                false,
                null,
                [],
                [],
                []
            );

    private static void CheckNodeAttributes(Node node)
    {
        foreach (var attribute in node.Attributes)
        {
            if (attribute.Namespace == RdfNs && attribute.Local != "about")
            {
                throw Unsupported("rdf:" + attribute.Local);
            }
        }
    }

    // The packet's first rdf:Description wins for a property repeated in a later one.
    private static void Add(List<XmpProperty> properties, HashSet<(string, string)> seen, XmpProperty property)
    {
        if (seen.Add((property.Namespace, property.Name)))
        {
            properties.Add(property);
        }
    }

    private static MalformedFileException Unsupported(string form) =>
        new($"The XMP packet uses {form}, which this module does not edit.");

    private readonly record struct Attribute(string Namespace, string Local, string Value);

    private sealed class Node(string ns, string local)
    {
        public string Namespace { get; } = ns;

        public string Local { get; } = local;

        public List<Attribute> Attributes { get; } = [];

        public List<Node> Children { get; } = [];

        public StringBuilder? Text { get; set; }

        public bool Is(string ns, string local) => Namespace == ns && Local == local;
    }
}
