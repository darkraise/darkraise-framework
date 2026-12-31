using System.Xml;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

/// <summary>
/// Reads XML into a document for a script. No document type definition is read, so that no entity grows and nothing is
/// fetched; markup that is not well-formed ends in an error the document itself tells, as in Chrome. Processing
/// instructions and the document type are left out.
/// </summary>
internal static class XmlDocumentReader
{
    // Chrome reads no deeper either; putting a node in walks up to the root.
    private const int MaxDepth = 5000;

    private const string ErrorStyle =
        "display: block; white-space: pre; border: 2px solid #c77; padding: 0 1em 0 1em; margin: 1em; background-color: #fdd; color: black";

    /// <summary>Reads markup, whose nodes count to the task.</summary>
    public static HtmlDocument Read(string markup, InertDocument kind) => Read(markup, kind, out _);

    /// <summary>The same, telling whether it was read to its end and is not the document of an error.</summary>
    public static HtmlDocument Read(string markup, InertDocument kind, out bool isWhole)
    {
        isWhole = false;
        var document = new HtmlDocument { Inert = kind };
        HtmlNode parent = document;
        int depth = 0;
        try
        {
            using var reader = XmlReader.Create(
                new StringReader(markup),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null }
            );
            while (reader.Read())
            {
                HtmlNode? made = Node(reader, document, parent);
                if (reader.NodeType == XmlNodeType.EndElement)
                    (parent, depth) = (parent.ParentNode!, depth - 1);
                if (made is null)
                    continue;
                bool isOpen = reader is { NodeType: XmlNodeType.Element, IsEmptyElement: false };
                if (made is HtmlElement element)
                    ReadAttributes(reader, element);
                Heap.Allocate(DomBindings.SizeOf(made));
                Heap.Step(1 + depth / 16 + (int)(DomBindings.SizeOf(made) >> 8));
                parent.AppendChild(made);
                if (!isOpen)
                    continue;
                parent = made;
                if (++depth > MaxDepth)
                {
                    TellError(document, "Excessive node nesting.\n");
                    return document;
                }
            }
            isWhole = true;
        }
        catch (XmlException e)
        {
            TellError(document, $"error on line {e.LineNumber} at column {e.LinePosition}: {e.Message}\n");
        }
        return document;
    }

    private static HtmlNode? Node(XmlReader reader, HtmlDocument document, HtmlNode parent) =>
        reader.NodeType switch
        {
            XmlNodeType.Element => DomBindings.ElementIn(
                document,
                reader.NamespaceURI.Length == 0 ? null : reader.NamespaceURI,
                reader.Name
            ),
            XmlNodeType.Text
            or XmlNodeType.CDATA
            or XmlNodeType.Whitespace
            or XmlNodeType.SignificantWhitespace when parent is HtmlElement => document.CreateTextNode(reader.Value),
            XmlNodeType.Comment => document.CreateComment(reader.Value),
            _ => null,
        };

    private static void ReadAttributes(XmlReader reader, HtmlElement element)
    {
        while (reader.MoveToNextAttribute())
        {
            Heap.Step();
            element.SetAttribute(reader.Name, reader.Value);
        }
    }

    private static void TellError(HtmlDocument document, string message)
    {
        HtmlElement error = document.CreateElement("parsererror");
        error.SetAttribute("style", ErrorStyle);
        HtmlElement title = document.CreateElement("h3");
        title.AppendChild(document.CreateTextNode("This page contains the following errors:"));
        HtmlElement detail = document.CreateElement("div");
        detail.SetAttribute("style", "font-family:monospace;font-size:12px");
        detail.AppendChild(document.CreateTextNode(message));
        HtmlElement end = document.CreateElement("h3");
        end.AppendChild(document.CreateTextNode("Below is a rendering of the page up to the first error."));
        foreach (HtmlElement part in new[] { title, detail, end })
            error.AppendChild(part);
        Heap.Allocate(8 * DomBindings.SizeOf(error) + Heap.StringBytes(message.Length));
        if (document.DocumentElement is { } root)
        {
            if (root.FirstChild is { } first)
                root.InsertBefore(error, first);
            else
                root.AppendChild(error);
            return;
        }
        HtmlElement html = document.CreateElement("html");
        HtmlElement body = document.CreateElement("body");
        body.AppendChild(error);
        html.AppendChild(body);
        document.AppendChild(html);
    }
}
