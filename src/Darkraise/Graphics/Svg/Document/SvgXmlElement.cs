using System.Xml;
using Darkraise.Imaging;
using Darkraise.Imaging.Svg;
using Darkraise.IO;

namespace Darkraise.Graphics.Svg.Document;

internal readonly record struct SvgXmlAttribute(string Name, string Namespace, string Value);

/// <summary>An element of the file as it is written, or a piece of text between elements.</summary>
internal sealed class SvgXmlElement
{
    internal const string XLink = "http://www.w3.org/1999/xlink";
    internal const string Xml = "http://www.w3.org/XML/1998/namespace";

    private const int MaxDepth = 512;

    private SvgXmlElement(SvgXmlElement? parent, SvgXmlElement? previous)
    {
        Parent = parent;
        Previous = previous;
    }

    internal SvgXmlElement? Parent { get; }

    /// <summary>The element before this one in the same parent.</summary>
    internal SvgXmlElement? Previous { get; }

    /// <summary>The name without its prefix; empty for text.</summary>
    internal string Name { get; private init; } = "";

    /// <summary>Whether the element is SVG's, or has no namespace.</summary>
    internal bool IsSvg { get; private init; }

    internal IReadOnlyList<SvgXmlAttribute> Attributes
    {
        get;
        private init
        {
            field = value;
            Link = ParseLink(FindLink());
        }
    } = [];

    internal List<SvgXmlElement> Children { get; } = [];

    internal bool IsText => Name.Length == 0;

    internal string Text { get; private init; } = "";

    internal string? Get(string name)
    {
        foreach (SvgXmlAttribute attribute in Attributes)
        {
            if (attribute.Name == name && attribute.Namespace.Length == 0)
                return attribute.Value;
        }

        return null;
    }

    /// <summary>The id the element's <c>href</c> names in this file.</summary>
    internal string? Link { get; private init; }

    private string? FindLink()
    {
        string? link = Get("href");
        foreach (SvgXmlAttribute attribute in Attributes)
        {
            if (attribute is { Name: "href", Namespace: XLink })
                link = attribute.Value;
        }

        return link;
    }

    internal static string? ParseLink(string? link)
    {
        ReadOnlySpan<char> text = link.AsSpan().Trim();
        return text.Length > 1 && text[0] == '#' && !text.Contains(' ') ? text[1..].ToString() : null;
    }

    /// <summary>This element and everything in it, in the order of the file.</summary>
    internal IEnumerable<SvgXmlElement> Descendants()
    {
        var rest = new Stack<SvgXmlElement>([this]);
        while (rest.TryPop(out SvgXmlElement? element))
        {
            yield return element;
            for (int i = element.Children.Count - 1; i >= 0; i--)
                rest.Push(element.Children[i]);
        }
    }

    internal static SvgXmlElement Read(ReadOnlyMemory<byte> document, SvgWork work)
    {
        try
        {
            using XmlReader reader = SvgDocument.OpenXml(document);
            return Read(reader, work);
        }
        catch (XmlException error)
        {
            throw new MalformedFileException($"The SVG document is not well-formed XML: {error.Message}", error);
        }
    }

    private static SvgXmlElement Read(XmlReader reader, SvgWork work)
    {
        SvgXmlElement? root = null,
            open = null;
        // The last element read in each open parent.
        var last = new Stack<SvgXmlElement?>();
        do
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    work.AddElement();
                    var element = new SvgXmlElement(open, last.TryPop(out SvgXmlElement? previous) ? previous : null)
                    {
                        Name = reader.LocalName,
                        IsSvg = reader.NamespaceURI is "" or SvgDocument.Namespace,
                        Attributes = ReadAttributes(reader),
                    };
                    last.Push(element);
                    root ??= element;
                    open?.Children.Add(element);
                    if (reader.IsEmptyElement)
                        break;
                    open = element;
                    last.Push(null);
                    if (last.Count > MaxDepth)
                        throw new LimitExceededException($"The SVG document nests elements more than {MaxDepth} deep.");
                    break;
                case XmlNodeType.EndElement:
                    last.Pop();
                    open = open!.Parent;
                    break;
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                    open?.Children.Add(new SvgXmlElement(open, null) { Text = reader.Value });
                    break;
            }
        } while (reader.Read());

        return root ?? throw new MalformedFileException("The SVG document has no element.");
    }

    private static SvgXmlAttribute[] ReadAttributes(XmlReader reader)
    {
        if (!reader.HasAttributes)
            return [];
        var attributes = new SvgXmlAttribute[reader.AttributeCount];
        for (int i = 0; reader.MoveToNextAttribute(); i++)
            attributes[i] = new SvgXmlAttribute(reader.LocalName, reader.NamespaceURI, reader.Value);
        reader.MoveToElement();
        return attributes;
    }
}
