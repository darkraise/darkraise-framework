using System.Text;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Parsing.Tokens;

namespace Darkraise.Web;

/// <summary>
/// Finds the encoding that a page's own markup declares, where neither a byte order mark nor its server says one. As Chrome
/// does, it looks at the tags of the first 1,024 bytes and goes on for as long as they are those of the head.
/// </summary>
internal static class DeclaredCharset
{
    private const int AlwaysRead = 1024;

    // A head is not longer.
    private const int MostRead = 1024 * 1024;

    private const string Spaces = " \t\n\f\r";

    public static Encoding? Find(ReadOnlySpan<byte> markup)
    {
        if (Find(markup[..Math.Min(markup.Length, AlwaysRead)], stopsAfterHead: false) is { } found)
            return found;
        return markup.Length > AlwaysRead ? Find(markup[..Math.Min(markup.Length, MostRead)], stopsAfterHead: true) : null;
    }

    private static Encoding? Find(ReadOnlySpan<byte> markup, bool stopsAfterHead)
    {
        foreach (HtmlToken token in new HtmlTokenizer(Encoding.Latin1.GetString(markup)).Tokenize())
        {
            if (token is StartTagToken { TagName: "meta" } meta && OfMeta(meta.Attributes) is { } found)
                return found;
            if (stopsAfterHead && !IsOfHead(token))
                return null;
        }
        return null;
    }

    private static bool IsOfHead(HtmlToken token) =>
        token switch
        {
            StartTagToken start => start.TagName is "html" or "head" || IsOfHead(start.TagName),
            EndTagToken end => IsOfHead(end.TagName),
            _ => true,
        };

    private static bool IsOfHead(string tag) =>
        tag is "script" or "noscript" or "style" or "link" or "meta" or "object" or "title" or "base";

    // HTML §13.2.3.2: what content says counts only for the header that it stands for.
    private static Encoding? OfMeta(IReadOnlyDictionary<string, string> attributes)
    {
        string? label =
            attributes.GetValueOrDefault("charset")
            ?? (
                "content-type".Equals(attributes.GetValueOrDefault("http-equiv"), StringComparison.OrdinalIgnoreCase)
                    ? CharsetIn(attributes.GetValueOrDefault("content"))
                    : null
            );
        return label is null ? null : PageText.EncodingInMarkup(label);
    }

    // HTML §2.7.3: "text/html; charset=utf-8".
    private static string? CharsetIn(string? content)
    {
        const string Name = "charset";
        ReadOnlySpan<char> rest = content;
        while (rest.IndexOf(Name, StringComparison.OrdinalIgnoreCase) is >= 0 and var at)
        {
            rest = rest[(at + Name.Length)..].TrimStart(Spaces);
            if (rest is not ['=', .. var value])
                continue;
            value = value.TrimStart(Spaces);
            if (value is ['"' or '\'', ..])
            {
                int quote = value[1..].IndexOf(value[0]);
                return quote < 0 ? null : value[1..(quote + 1)].ToString();
            }
            int end = value.IndexOfAny($"{Spaces};");
            return (end < 0 ? value : value[..end]).ToString();
        }
        return null;
    }
}
