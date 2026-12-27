using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Sanitizing;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>What HTML must be after it was made harmless: read again, it has nothing but what the sanitizer keeps.</summary>
internal static class HarmlessHtml
{
    private static readonly HashSet<string> s_tags = [.. HtmlSanitizerOptions.DefaultTags];
    private static readonly HashSet<string> s_attributes = [.. HtmlSanitizerOptions.DefaultAttributes];
    private static readonly HashSet<string> s_schemes = [.. HtmlSanitizerOptions.Default.AllowedSchemes];

    /// <summary>Throws when something in it could run.</summary>
    public static void Check(string html)
    {
        HtmlNode root = HtmlParser.ParseFragmentInto(html, new HtmlDocument().CreateElement("div"));
        foreach (HtmlNode node in root.Descendants())
        {
            if (node is HtmlComment)
                throw new InvalidOperationException("A comment was left.");
            if (node is not HtmlElement element)
                continue;
            // The parser adds the bodies of tables; the sanitizer keeps them.
            if (!s_tags.Contains(element.LocalName) || element.NamespaceUri != "http://www.w3.org/1999/xhtml")
                throw new InvalidOperationException($"<{element.LocalName}> was left.");
            foreach (HtmlAttribute attribute in element.Attributes)
                CheckAttribute(element.LocalName, attribute.Name, attribute.Value ?? "");
        }
    }

    private static void CheckAttribute(string tag, string name, string value)
    {
        bool isKept = (tag, name) switch
        {
            ("input", "type") => value == "checkbox",
            ("input", _) => name is "checked" or "disabled",
            ("code", "class") => value.StartsWith("language-", StringComparison.Ordinal),
            _ => s_attributes.Contains(name),
        };
        if (!isKept)
            throw new InvalidOperationException($"{name} of <{tag}> was left.");
        if (name is not ("href" or "src" or "cite"))
            return;
        string plain = string.Concat(value.Where(character => character > ' ')).ToLowerInvariant();
        string scheme = plain.Split('/', '\\', '?', '#')[0];
        int colon = scheme.IndexOf(':', StringComparison.Ordinal);
        bool isPicture = tag == "img" && name == "src" && plain.StartsWith("data:image/", StringComparison.Ordinal);
        if (
            colon >= 0
            && !s_schemes.Contains(scheme[..colon])
            && !(isPicture && !plain.StartsWith("data:image/svg", StringComparison.Ordinal))
        )
            throw new InvalidOperationException($"The address {value} was left.");
    }
}
