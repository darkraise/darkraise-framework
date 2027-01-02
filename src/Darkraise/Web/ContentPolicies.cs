using System.Text;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>Reads what a server says in its <c>Content-Security-Policy</c> headers (CSP 3 §2.2).</summary>
internal static class ContentPolicies
{
    private static readonly char[] Blanks = [' ', '\t', '\n', '\f', '\r'];

    /// <summary>Gets whether a policy may say who shows the page in a frame, if only to have it reported.</summary>
    public static bool HasFraming(IReadOnlyList<NetworkHeader> headers) =>
        headers.Any(static header =>
            header.Name.StartsWith("Content-Security-Policy", StringComparison.OrdinalIgnoreCase)
            && header.Value.Contains("frame-ancestors", StringComparison.OrdinalIgnoreCase)
        );

    /// <summary>Gets what stands in a directive of each policy that has it, of which the first one of the name counts.</summary>
    public static IEnumerable<string[]> Of(IReadOnlyList<NetworkHeader> headers, string directive)
    {
        foreach (string policy in ValuesOf(headers, "Content-Security-Policy"))
            if (DirectiveOf(policy, directive) is { } found)
                yield return WordsOf(found)[1..];
    }

    /// <summary>Gets the first directive of a name in one policy, as written; null when it has none.</summary>
    public static string? DirectiveOf(string policy, string name) =>
        policy
            .Split(';')
            .Select(part => part.Trim(Blanks))
            .FirstOrDefault(part => WordsOf(part) is [var first, ..] && first.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Gets the words of a directive, the first of which is its name.</summary>
    public static string[] WordsOf(string directive) => directive.Split(Blanks, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Gets the parts of a header that is a list, however many headers they stand in.</summary>
    public static IEnumerable<string> ValuesOf(IReadOnlyList<NetworkHeader> headers, string name) =>
        headers
            .Where(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            .SelectMany(header => header.Value.Split(','))
            .Select(value => value.Trim())
            .Where(value => value.Length > 0);

    /// <summary>
    /// Gets the names and addresses of <c>Reporting-Endpoints</c> (Reporting API §3.3), a dictionary of strings (RFC 9651 §3.2), the
    /// last of each name; whatever else it holds is passed over.
    /// </summary>
    public static Dictionary<string, string> EndpointsOf(IReadOnlyList<NetworkHeader> headers)
    {
        var endpoints = new Dictionary<string, string>(StringComparer.Ordinal);
        string text = string.Join(
            ',',
            headers
                .Where(static header => header.Name.Equals("Reporting-Endpoints", StringComparison.OrdinalIgnoreCase))
                .Select(static header => header.Value)
        );
        ReadOnlySpan<char> rest = text.AsSpan().Trim(" \t");
        while (!rest.IsEmpty)
        {
            int length = 0;
            while (length < rest.Length && IsOfKey(rest[length], isFirst: length == 0))
                length++;
            if (length == 0)
                return [];
            string name = rest[..length].ToString();
            rest = rest[length..];
            if (rest.StartsWith("=\""))
            {
                if (ReadText(ref rest) is not { } value)
                    return [];
                endpoints[name] = value;
            }
            else
                endpoints.Remove(name);
            // Whatever else it is, and its parameters, up to the next: no string in it holds the comma that ends it.
            while (!rest.IsEmpty && rest[0] != ',')
            {
                if (rest[0] != '"')
                    rest = rest[1..];
                else if (ReadText(ref rest, mark: 0) is null)
                    return [];
            }
            if (rest.IsEmpty)
                break;
            rest = rest[1..].TrimStart(" \t");
            if (rest.IsEmpty)
                return [];
        }
        return endpoints;
    }

    private static bool IsOfKey(char c, bool isFirst) =>
        char.IsAsciiLetterLower(c) || c == '*' || !isFirst && (char.IsAsciiDigit(c) || c is '_' or '-' or '.');

    // Reads a string that starts behind a mark of so many characters; null when it does not end.
    private static string? ReadText(ref ReadOnlySpan<char> rest, int mark = 1)
    {
        var read = new StringBuilder();
        for (int i = mark + 1; i < rest.Length; i++)
        {
            char c = rest[i];
            if (c == '"')
            {
                rest = rest[(i + 1)..];
                return read.ToString();
            }
            if (c == '\\' && (++i == rest.Length || rest[i] is not ('"' or '\\')) || c is < ' ' or > '~')
                return null;
            read.Append(rest[i]);
        }
        return null;
    }
}
