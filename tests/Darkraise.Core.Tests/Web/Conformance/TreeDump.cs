using System.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Web.Conformance;

/// <summary>A document in html5lib's text form: a line per node, two spaces per level, attributes sorted.</summary>
internal static class TreeDump
{
    public static string Of(HtmlNode root)
    {
        StringBuilder text = new();
        Children(text, root, 0);
        return text.ToString().TrimEnd('\n');
    }

    // The parser keeps SVG and MathML names in lower case and a namespaced attribute under its written name.
    public static string WithForeignNamesAsParsed(string document)
    {
        string[] lines = document.Split('\n');
        bool foreign = false;
        int firstAttribute = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            string content = lines[i].TrimStart('|', ' ');
            if (content.StartsWith("<svg ", StringComparison.Ordinal) || content.StartsWith("<math ", StringComparison.Ordinal))
            {
                foreign = true;
                firstAttribute = i + 1;
                lines[i] = lines[i].ToLowerInvariant();
            }
            else if (content.StartsWith('<') || content.StartsWith('"'))
                foreign = false;
            else if (foreign && content.IndexOf("=\"", StringComparison.Ordinal) is > 0 and int name)
            {
                int start = lines[i].Length - content.Length;
                string written = content[..name].ToLowerInvariant().Replace(' ', ':');
                lines[i] = lines[i][..start] + written + content[name..];
                Array.Sort(lines, firstAttribute, i + 1 - firstAttribute, StringComparer.Ordinal);
            }
        }
        return string.Join('\n', lines);
    }

    private static void Children(StringBuilder text, HtmlNode parent, int depth)
    {
        for (HtmlNode? node = parent.FirstChild; node is not null; node = node.NextSibling)
        {
            Line(text, depth);
            switch (node)
            {
                case HtmlDocumentType type:
                    text.Append("<!DOCTYPE ").Append(type.Name);
                    if (type.PublicId.Length > 0 || type.SystemId.Length > 0)
                        text.Append(" \"").Append(type.PublicId).Append("\" \"").Append(type.SystemId).Append('"');
                    text.Append(">\n");
                    break;
                case HtmlComment comment:
                    text.Append("<!-- ").Append(comment.NodeValue).Append(" -->\n");
                    break;
                case HtmlTextNode run:
                    text.Append('"').Append(run.NodeValue).Append("\"\n");
                    break;
                case HtmlElement element:
                    Element(text, element, depth);
                    break;
            }
        }
    }

    private static void Element(StringBuilder text, HtmlElement element, int depth)
    {
        text.Append('<')
            .Append(
                element.IsSvg ? "svg "
                : element.IsMathMl ? "math "
                : ""
            )
            .Append(element.LocalName)
            .Append(">\n");
        foreach (HtmlAttribute attribute in element.Attributes.OrderBy(a => a.Name, StringComparer.Ordinal))
        {
            Line(text, depth + 1);
            text.Append(attribute.Name).Append("=\"").Append(attribute.Value).Append("\"\n");
        }
        if (element.TemplateContent is { } content)
        {
            Line(text, depth + 1);
            text.Append("content\n");
            Children(text, content, depth + 2);
        }
        Children(text, element, depth + 1);
    }

    private static void Line(StringBuilder text, int depth) => text.Append("| ").Append(' ', depth * 2);
}
