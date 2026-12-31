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
    private static readonly XNamespace s_rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace s_dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace s_xmp = "http://ns.adobe.com/xap/1.0/";
    private static readonly XNamespace s_pdf = "http://ns.adobe.com/pdf/1.3/";

    /// <summary>The metadata with what the options give; null when it cannot be read.</summary>
    internal static byte[]? Change(ReadOnlyMemory<byte> metadata, PdfWriterOptions options)
    {
        XDocument document;
        try
        {
            using var bytes = new MemoryStream(metadata.ToArray());
            using var reader = XmlReader.Create(
                bytes,
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }
            );
            document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException)
        {
            return null;
        }

        if (document.Descendants(s_rdf + "RDF").FirstOrDefault() is not { } root)
            return null;
        XElement[] descriptions = [.. root.Elements(s_rdf + "Description")];
        var added = new XElement(
            s_rdf + "Description",
            new XAttribute(XNamespace.Xmlns + "rdf", s_rdf),
            new XAttribute(XNamespace.Xmlns + "dc", s_dc),
            new XAttribute(XNamespace.Xmlns + "xmp", s_xmp),
            new XAttribute(XNamespace.Xmlns + "pdf", s_pdf),
            // All of them are about the same thing.
            new XAttribute(s_rdf + "about", descriptions.FirstOrDefault()?.Attribute(s_rdf + "about")?.Value ?? "")
        );
        Set(s_dc + "title", options.Title, text => List("Alt", text));
        Set(s_dc + "creator", options.Author, text => List("Seq", text));
        Set(s_dc + "description", options.Subject, text => List("Alt", text));
        Set(s_pdf + "Keywords", options.Keywords, text => text);
        // The same words one by one.
        if (options.Keywords is not null)
            Remove(s_dc + "subject");
        Set(s_xmp + "CreatorTool", options.Creator, text => text);
        Set(s_xmp + "CreateDate", Write(options.Created), text => text);
        Set(s_xmp + "ModifyDate", Write(options.Modified), text => text);
        root.Add(added);

        using var written = new MemoryStream();
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            // The packet around it stands in for a declaration.
            OmitXmlDeclaration = true,
            NewLineHandling = NewLineHandling.None,
        };
        using (var writer = XmlWriter.Create(written, settings))
            document.WriteTo(writer);
        return written.ToArray();

        void Set(XName name, string? value, Func<string, object> write)
        {
            if (value is null)
                return;
            Remove(name);
            added.Add(new XElement(name, write(Clean(value))));
        }

        void Remove(XName name)
        {
            descriptions.Elements(name).Remove();
            descriptions.Attributes(name).Remove();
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
