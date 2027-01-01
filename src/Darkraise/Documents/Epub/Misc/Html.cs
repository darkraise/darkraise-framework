using System.Text;
using System.Xml.Linq;

namespace Darkraise.Documents.Epub;

internal static class Html
{
    private static readonly HashSet<string> s_blocks =
    [
        .. (
            "address article aside blockquote body caption dd div dl dt fieldset figcaption figure footer form h1 h2 h3 h4 h5 h6 "
            + "header hr li main nav ol p pre section table tr ul"
        ).Split(' '),
    ];

    /// <summary>The text of the body of a document; empty when there is none.</summary>
    public static string GetContentAsPlainText(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        XElement? root = LooseXml.Read(html, Format.Constants.XhtmlNamespace, isHtml: true, out _, CancellationToken.None);
        if (root?.DescendantsAndSelf().FirstOrDefault(one => Is(one, "body")) is not { } body)
            return "";
        var text = new StringBuilder();
        Append(text, body, isPreformatted: false);
        return text.ToString().Trim(' ', '\n');
    }

    // The depth of the tree is limited by its reader.
    private static void Append(StringBuilder text, XElement element, bool isPreformatted)
    {
        string name = element.Name.LocalName.ToLowerInvariant();
        if (name is "script" or "style" or "template")
            return;
        if (name == "br")
        {
            EndLine(text, isForced: true);
            return;
        }

        bool isBlock = s_blocks.Contains(name);
        if (isBlock)
            EndLine(text, isForced: false);
        else if (name is "td" or "th")
            AppendCollapsed(text, " ");
        foreach (XNode node in element.Nodes())
        {
            if (node is XElement child)
                Append(text, child, isPreformatted || name == "pre");
            else if (node is not XText words)
                continue;
            else if (isPreformatted || name == "pre")
                text.Append(words.Value.ReplaceLineEndings("\n"));
            else
                AppendCollapsed(text, words.Value);
        }

        if (isBlock)
            EndLine(text, isForced: false);
    }

    private static void AppendCollapsed(StringBuilder text, string words)
    {
        foreach (char letter in words)
        {
            if (letter is not (' ' or '\t' or '\r' or '\n' or '\f' or '\u00A0'))
                text.Append(letter);
            else if (text.Length > 0 && text[^1] is not (' ' or '\n'))
                text.Append(' ');
        }
    }

    private static void EndLine(StringBuilder text, bool isForced)
    {
        while (text.Length > 0 && text[^1] == ' ')
            text.Length--;
        if (isForced || (text.Length > 0 && text[^1] != '\n'))
            text.Append('\n');
    }

    private static bool Is(XElement element, string name) =>
        element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase);
}
