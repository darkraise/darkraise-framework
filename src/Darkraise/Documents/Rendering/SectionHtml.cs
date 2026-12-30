using System.Text;
using System.Xml.Linq;

namespace Darkraise.Documents.Rendering;

/// <summary>
/// Writes a book's XHTML as HTML for the page runtime, whose parser reads HTML only: <c>&lt;title/&gt;</c> would swallow the
/// document there, and entities in a style sheet would stay as they are.
/// </summary>
internal static class SectionHtml
{
    internal static XNamespace Namespace => s_html;

    private const double MaxSide = 200_000;

    private static readonly XNamespace s_html = "http://www.w3.org/1999/xhtml";

    private static readonly HashSet<string> s_void =
    [
        .. "area base br col embed hr img input link meta param source track wbr".Split(' '),
    ];

    /// <summary>Writes a document.</summary>
    /// <param name="text">The XHTML, well formed or not.</param>
    /// <param name="before">A style sheet the document's own ones go over.</param>
    /// <param name="after">A style sheet that goes over the document's own ones.</param>
    /// <param name="read">Gives the bytes of the file that a reference in the document names; null for none.</param>
    /// <param name="viewport">The size its <c>viewport</c> meta element gives; null for none.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    internal static string Write(
        string text,
        string before,
        string after,
        Func<string, byte[]?> read,
        out (double Width, double Height)? viewport,
        CancellationToken cancellationToken
    )
    {
        XElement? root = LooseXml.Read(text, s_html, isHtml: true, out _, cancellationToken);
        if (root is not null)
            SvgPictures.Settle(root, s_html, read, cancellationToken);
        var html = new StringBuilder(text.Length + before.Length + after.Length + 256).Append("<!DOCTYPE html>\n");
        XElement? head = root?.Elements().FirstOrDefault(child => NameOf(child) == "head"),
            body = root?.Elements().FirstOrDefault(child => NameOf(child) == "body");
        viewport = head is null ? null : ViewportOf(head);
        html.Append("<html");
        WriteAttributes(html, root);
        html.Append("><head");
        WriteAttributes(html, head);
        html.Append('>');
        WriteStyle(html, before);
        WriteNodes(html, head);
        WriteStyle(html, after);
        html.Append("</head>");
        if (body is null)
        {
            html.Append("<body>");
            foreach (XNode node in root?.Nodes() ?? [])
                if (node != head)
                    WriteNode(html, node);
        }
        else
        {
            html.Append("<body");
            WriteAttributes(html, body);
            html.Append('>');
            WriteNodes(html, body);
        }

        return html.Append("</body></html>").ToString();
    }

    private static (double, double)? ViewportOf(XElement head)
    {
        foreach (XElement meta in head.Elements().Where(child => NameOf(child) == "meta"))
        {
            if (!string.Equals((string?)meta.Attribute("name"), "viewport", StringComparison.OrdinalIgnoreCase))
                continue;
            double width = 0,
                height = 0;
            foreach (string part in ((string?)meta.Attribute("content") ?? "").Split(',', ';'))
            {
                string[] pair = part.Split('=', 2, StringSplitOptions.TrimEntries);
                if (
                    pair.Length != 2
                    || !double.TryParse(Digits(pair[1]), System.Globalization.CultureInfo.InvariantCulture, out double value)
                )
                    continue;
                if (pair[0].Equals("width", StringComparison.OrdinalIgnoreCase))
                    width = value;
                else if (pair[0].Equals("height", StringComparison.OrdinalIgnoreCase))
                    height = value;
            }

            // Comics are published as strips a hundred times as long as they are wide.
            if (width >= 1 && height >= 1)
                return (Math.Min(width, MaxSide), Math.Min(height, MaxSide));
        }

        return null;

        static string Digits(string value) => value.EndsWith("px", StringComparison.OrdinalIgnoreCase) ? value[..^2] : value;
    }

    private static string NameOf(XElement element) => element.Name.LocalName.ToLowerInvariant();

    private static void WriteStyle(StringBuilder html, string css)
    {
        if (css.Length > 0)
            html.Append("<style>").Append(css.Replace("</", "<\\/", StringComparison.Ordinal)).Append("</style>");
    }

    private static void WriteNodes(StringBuilder html, XElement? parent)
    {
        foreach (XNode node in parent?.Nodes() ?? [])
            WriteNode(html, node);
    }

    // LooseXml bounds the depth.
    private static void WriteNode(StringBuilder html, XNode node)
    {
        if (node is XText text)
        {
            Escape(html, text.Value, isAttribute: false);
            return;
        }

        if (node is not XElement element)
            return;
        bool isHtml = element.Name.Namespace == s_html || element.Name.Namespace == XNamespace.None;
        string name = isHtml ? NameOf(element) : element.Name.LocalName;
        // Scripts are not run. Of the ways an epub:switch offers, the default one is what every reader knows.
        if (name is "script" || (element.Name.Namespace == LooseXml.Ops && name is "case"))
            return;
        if (name == "style")
        {
            html.Append("<style");
            WriteAttributes(html, element);
            html.Append('>').Append(element.Value.Replace("</", "<\\/", StringComparison.Ordinal)).Append("</style>");
            return;
        }

        html.Append('<').Append(name);
        WriteAttributes(html, element);
        html.Append('>');
        if (isHtml && s_void.Contains(name))
            return;
        // The parser drops the first line break of these.
        if (name is "pre" or "textarea" or "listing" && element.FirstNode is XText { Value: ['\n', ..] })
            html.Append('\n');
        WriteNodes(html, element);
        html.Append("</").Append(name).Append('>');
    }

    private static void WriteAttributes(StringBuilder html, XElement? element)
    {
        foreach (XAttribute attribute in element?.Attributes() ?? [])
        {
            if (attribute.IsNamespaceDeclaration)
                continue;
            string name =
                attribute.Name.Namespace == LooseXml.XLink ? "xlink:" + attribute.Name.LocalName
                : attribute.Name.Namespace == LooseXml.Ops ? "epub:" + attribute.Name.LocalName
                : attribute.Name.LocalName;
            // xml:lang says the same as lang.
            if (attribute.Name.Namespace == XNamespace.Xml && element!.Attribute(attribute.Name.LocalName) is not null)
                continue;
            html.Append(' ').Append(name).Append("=\"");
            Escape(html, attribute.Value, isAttribute: true);
            html.Append('"');
        }
    }

    private static void Escape(StringBuilder html, string text, bool isAttribute)
    {
        foreach (char c in text)
            _ = c switch
            {
                '&' => html.Append("&amp;"),
                '<' => html.Append("&lt;"),
                '"' when isAttribute => html.Append("&quot;"),
                '\u00A0' => html.Append("&nbsp;"),
                _ => html.Append(c),
            };
    }
}
