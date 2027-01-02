using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Darkraise.Pdf.Writing;

/// <summary>
/// Puts what a file says of itself into its XMP metadata (ISO 32000-2, 14.3.2), which programs believe before the older
/// dictionary. The rest of the metadata stays.
/// </summary>
internal static class MetadataEditor
{
    private const int MaxBytes = 4 << 20;

    private static readonly XNamespace s_rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace s_dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace s_xmp = "http://ns.adobe.com/xap/1.0/";
    private static readonly XNamespace s_pdf = "http://ns.adobe.com/pdf/1.3/";

    /// <summary>The metadata with what the options give; null when it cannot be read or is too long.</summary>
    internal static byte[]? Change(ReadOnlyMemory<byte> metadata, PdfWriterOptions options, CancellationToken cancellationToken)
    {
        if (metadata.Length > MaxBytes)
            return null;
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            // The packet around it stands in for a declaration.
            OmitXmlDeclaration = true,
            NewLineHandling = NewLineHandling.None,
        };
        using var written = new MemoryStream();
        try
        {
            using var bytes = new MemoryStream(metadata.ToArray());
            using var reader = XmlReader.Create(
                bytes,
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }
            );
            using var writer = XmlWriter.Create(written, settings);
            if (!Copy(reader, writer, options, cancellationToken))
                return null;
        }
        catch (XmlException)
        {
            return null;
        }

        return written.ToArray();
    }

    // Copies node by node, since a document of small elements takes many times its bytes when it is kept as a tree.
    private static bool Copy(XmlReader reader, XmlWriter writer, PdfWriterOptions options, CancellationToken cancellationToken)
    {
        (List<XElement> added, HashSet<XName> replaced) = Describe(options);
        int root = -1;
        bool hasRoot = false,
            isInDescription = false;
        string? about = null;

        writer.WriteStartDocument();
        bool hasNode = reader.Read();
        while (hasNode)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.NodeType == XmlNodeType.Element)
            {
                XName name = GetName();
                bool isDescription = root >= 0 && reader.Depth == root + 1 && name == s_rdf + "Description";
                if (reader.Depth == root + 1)
                    isInDescription = isDescription;
                if (isInDescription && reader.Depth == root + 2 && replaced.Contains(name))
                {
                    reader.Skip();
                    hasNode = !reader.EOF;
                    continue;
                }

                bool isRoot = !hasRoot && name == s_rdf + "RDF",
                    isEmpty = reader.IsEmptyElement;
                if (isDescription)
                    about ??= reader.GetAttribute("about", s_rdf.NamespaceName) ?? "";
                if (isRoot)
                    (hasRoot, root) = (true, reader.Depth);
                writer.WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                while (reader.MoveToNextAttribute())
                {
                    if (!isDescription || !replaced.Contains(GetName()))
                        writer.WriteAttributeString(reader.Prefix, reader.LocalName, reader.NamespaceURI, reader.Value);
                }

                reader.MoveToElement();
                if (isEmpty)
                    End(isRoot);
            }
            else if (reader.NodeType == XmlNodeType.EndElement)
            {
                End(reader.Depth == root);
            }
            else
            {
                CopyText(reader, writer);
            }

            hasNode = reader.Read();
        }

        writer.WriteEndDocument();
        return hasRoot;

        XName GetName() => XName.Get(reader.LocalName, reader.NamespaceURI);

        void End(bool isRoot)
        {
            if (isRoot)
            {
                (root, isInDescription) = (-1, false);
                Wrap(added, about ?? "").WriteTo(writer);
            }

            if (reader.NodeType == XmlNodeType.EndElement)
                writer.WriteFullEndElement();
            else
                writer.WriteEndElement();
        }
    }

    private static void CopyText(XmlReader reader, XmlWriter writer)
    {
        switch (reader.NodeType)
        {
            case XmlNodeType.Whitespace when reader.Depth == 0:
                writer.WriteWhitespace(reader.Value);
                break;
            case XmlNodeType.Text or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                writer.WriteString(reader.Value);
                break;
            case XmlNodeType.CDATA:
                writer.WriteCData(reader.Value);
                break;
            case XmlNodeType.Comment:
                writer.WriteComment(reader.Value);
                break;
            case XmlNodeType.ProcessingInstruction:
                writer.WriteProcessingInstruction(reader.Name, reader.Value);
                break;
        }
    }

    private static XElement Wrap(List<XElement> added, string about) =>
        new(
            s_rdf + "Description",
            new XAttribute(XNamespace.Xmlns + "rdf", s_rdf),
            new XAttribute(XNamespace.Xmlns + "dc", s_dc),
            new XAttribute(XNamespace.Xmlns + "xmp", s_xmp),
            new XAttribute(XNamespace.Xmlns + "pdf", s_pdf),
            // All of them are about the same thing.
            new XAttribute(s_rdf + "about", about),
            added
        );

    // What the options give, and the names of what that takes the place of.
    private static (List<XElement> Added, HashSet<XName> Replaced) Describe(PdfWriterOptions options)
    {
        var added = new List<XElement>();
        var replaced = new HashSet<XName>();
        Set(s_dc + "title", options.Title, text => List("Alt", text));
        Set(s_dc + "creator", options.Author, text => List("Seq", text));
        Set(s_dc + "description", options.Subject, text => List("Alt", text));
        Set(s_pdf + "Keywords", options.Keywords, text => text);
        // The same words one by one.
        if (options.Keywords is not null)
            replaced.Add(s_dc + "subject");
        Set(s_xmp + "CreatorTool", options.Creator, text => text);
        Set(s_xmp + "CreateDate", Write(options.Created), text => text);
        Set(s_xmp + "ModifyDate", Write(options.Modified), text => text);
        return (added, replaced);

        void Set(XName name, string? value, Func<string, object> write)
        {
            if (value is null)
                return;
            replaced.Add(name);
            added.Add(new XElement(name, write(Clean(value))));
        }
    }

    private static XElement List(string kind, string text)
    {
        var item = new XElement(s_rdf + "li", text);
        if (kind == "Alt")
            item.Add(new XAttribute(XNamespace.Xml + "lang", "x-default"));
        return new XElement(s_rdf + kind, item);
    }

    private static string? Write(DateTimeOffset? time) =>
        time?.ToString("yyyy-MM-dd'T'HH':'mm':'sszzz", CultureInfo.InvariantCulture);

    // XML has no place for most control characters.
    private static string Clean(string text)
    {
        var clean = new StringBuilder(text.Length);
        foreach (Rune rune in text.EnumerateRunes())
            clean.Append(rune.IsBmp && !XmlConvert.IsXmlChar((char)rune.Value) ? "\uFFFD" : rune.ToString());
        return clean.ToString();
    }
}
