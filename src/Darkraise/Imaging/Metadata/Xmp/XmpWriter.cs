using System.Text;
using System.Xml;

namespace Darkraise.Imaging.Metadata.Xmp;

// Writes an XmpPacket as canonical RDF/XML (spec §3): one rdf:Description holding every namespace declaration, each
// property in element form, a URI as rdf:resource, qualifiers and qualified values through rdf:parseType="Resource"
// and rdf:value, UTF-8 without a byte order mark, inside an <?xpacket?> wrapper with whitespace padding.
internal static class XmpWriter
{
    private const string RdfNs = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private const string PacketBegin = "<?xpacket begin=\"﻿\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n";
    private const string PacketEnd = "<?xpacket end=\"w\"?>";
    private const int PaddingLine = 100;

    public static byte[] Write(XmpPacket packet, int padding, bool wrapper = true) =>
        Encoding.UTF8.GetBytes(Serialize(packet, packet.Properties, padding, wrapper));

    // The size one top-level property adds to a serialized packet, prefix declarations aside.
    public static int MeasureProperty(XmpPacket packet, XmpProperty property)
    {
        var prefixes = Prefixes(packet, [property]);
        var builder = new StringBuilder();
        Value(builder, prefixes, Qualified(prefixes, property), property, 3);
        return Encoding.UTF8.GetByteCount(builder.ToString());
    }

    public static string Serialize(XmpPacket packet, IReadOnlyList<XmpProperty> properties, int padding, bool wrapper)
    {
        ArgumentNullException.ThrowIfNull(packet);
        ArgumentOutOfRangeException.ThrowIfNegative(padding);
        var prefixes = Prefixes(packet, properties);
        var builder = new StringBuilder();
        if (wrapper)
        {
            builder.Append(PacketBegin);
        }

        builder.Append("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">\n");
        builder.Append(" <rdf:RDF xmlns:rdf=\"").Append(RdfNs).Append("\">\n");
        builder.Append("  <rdf:Description rdf:about=\"");
        Escape(builder, packet.About, attribute: true);
        builder.Append('"');
        foreach (var (uri, prefix) in prefixes)
        {
            if (uri != RdfNs)
            {
                builder.Append("\n    xmlns:").Append(prefix).Append("=\"");
                Escape(builder, uri, attribute: true);
                builder.Append('"');
            }
        }

        if (properties.Count == 0)
        {
            builder.Append("/>\n");
        }
        else
        {
            builder.Append(">\n");
            foreach (var property in properties)
            {
                Value(builder, prefixes, Qualified(prefixes, property), property, 3);
            }

            builder.Append("  </rdf:Description>\n");
        }

        builder.Append(" </rdf:RDF>\n</x:xmpmeta>");
        if (wrapper)
        {
            for (int written = 0; written < padding; written += PaddingLine)
            {
                int line = Math.Min(PaddingLine, padding - written);
                builder.Append(' ', line - 1).Append('\n');
            }

            builder.Append(PacketEnd);
        }

        return builder.ToString();
    }

    private static void Value(
        StringBuilder builder,
        Dictionary<string, string> prefixes,
        string element,
        XmpProperty property,
        int depth
    )
    {
        builder.Append(' ', depth).Append('<').Append(element);
        if (property.Language is not null)
        {
            builder.Append(" xml:lang=\"");
            Escape(builder, property.Language, attribute: true);
            builder.Append('"');
        }

        if (property.Qualifiers.Count > 0)
        {
            builder.Append(" rdf:parseType=\"Resource\">\n");
            var bare = new XmpProperty(
                "",
                "",
                property.Kind,
                property.Value,
                property.IsUri,
                null,
                property.Items,
                property.Fields,
                []
            );
            Value(builder, prefixes, "rdf:value", bare, depth + 1);
            foreach (var qualifier in property.Qualifiers)
            {
                Value(builder, prefixes, Qualified(prefixes, qualifier), qualifier, depth + 1);
            }

            Close(builder, element, depth);
            return;
        }

        switch (property.Kind)
        {
            case XmpPropertyKind.Simple when property.IsUri:
                builder.Append(" rdf:resource=\"");
                Escape(builder, property.Value ?? "", attribute: true);
                builder.Append("\"/>\n");
                break;
            case XmpPropertyKind.Simple:
                builder.Append('>');
                Escape(builder, property.Value ?? "", attribute: false);
                builder.Append("</").Append(element).Append(">\n");
                break;
            case XmpPropertyKind.Struct when property.Fields.Count == 0:
                builder.Append(" rdf:parseType=\"Resource\"/>\n");
                break;
            case XmpPropertyKind.Struct:
                builder.Append(" rdf:parseType=\"Resource\">\n");
                foreach (var field in property.Fields)
                {
                    Value(builder, prefixes, Qualified(prefixes, field), field, depth + 1);
                }

                Close(builder, element, depth);
                break;
            default:
                string array = "rdf:" + property.Kind;
                builder.Append(">\n").Append(' ', depth + 1).Append('<').Append(array);
                if (property.Items.Count == 0)
                {
                    builder.Append("/>\n");
                }
                else
                {
                    builder.Append(">\n");
                    foreach (var item in property.Items)
                    {
                        Value(builder, prefixes, "rdf:li", item, depth + 2);
                    }

                    Close(builder, array, depth + 1);
                }

                Close(builder, element, depth);
                break;
        }
    }

    private static void Close(StringBuilder builder, string element, int depth) =>
        builder.Append(' ', depth).Append("</").Append(element).Append(">\n");

    private static string Qualified(Dictionary<string, string> prefixes, XmpProperty property) =>
        prefixes[property.Namespace] + ":" + property.Name;

    // Every namespace the properties use, in first-use order, with the packet's prefix, else the common prefix, else
    // a generated one; a prefix already taken by another namespace is never reused.
    private static Dictionary<string, string> Prefixes(XmpPacket packet, IReadOnlyList<XmpProperty> properties)
    {
        var prefixes = new Dictionary<string, string>(StringComparer.Ordinal) { [RdfNs] = "rdf" };
        var taken = new HashSet<string>(StringComparer.Ordinal) { "rdf", "x", "xml", "xmlns" };
        foreach (var property in properties)
        {
            Collect(packet, property, prefixes, taken);
        }

        return prefixes;
    }

    private static void Collect(
        XmpPacket packet,
        XmpProperty property,
        Dictionary<string, string> prefixes,
        HashSet<string> taken
    )
    {
        if (property.Namespace.Length > 0 && !prefixes.ContainsKey(property.Namespace))
        {
            string ns = property.Namespace;
            string? prefix = null;
            if (packet.Namespaces.TryGetValue(ns, out var declared) && IsUsable(declared, taken))
            {
                prefix = declared;
            }
            else if (XmpPacket.CommonPrefix(ns) is { } common && IsUsable(common, taken))
            {
                prefix = common;
            }

            for (int n = 1; prefix is null; n++)
            {
                prefix = taken.Contains("ns" + n) ? null : "ns" + n;
            }

            prefixes[ns] = prefix;
            taken.Add(prefix);
        }

        foreach (var child in property.Items.Concat(property.Fields).Concat(property.Qualifiers))
        {
            Collect(packet, child, prefixes, taken);
        }
    }

    private static bool IsUsable(string prefix, HashSet<string> taken)
    {
        if (prefix.Length == 0 || taken.Contains(prefix))
        {
            return false;
        }

        try
        {
            XmlConvert.VerifyNCName(prefix);
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private static void Escape(StringBuilder builder, string text, bool attribute)
    {
        try
        {
            XmlConvert.VerifyXmlChars(text);
        }
        catch (XmlException)
        {
            throw new NotSupportedException("An XMP value holds a character XML cannot represent.");
        }

        foreach (char c in text)
        {
            switch (c)
            {
                case '&':
                    builder.Append("&amp;");
                    break;
                case '<':
                    builder.Append("&lt;");
                    break;
                case '>':
                    builder.Append("&gt;");
                    break;
                case '"' when attribute:
                    builder.Append("&quot;");
                    break;
                case '\r':
                    builder.Append("&#xD;");
                    break;
                case '\n' when attribute:
                    builder.Append("&#xA;");
                    break;
                case '\t' when attribute:
                    builder.Append("&#x9;");
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }
    }
}
