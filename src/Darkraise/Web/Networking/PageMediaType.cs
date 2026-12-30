using System.Text;

namespace Darkraise.Web.Networking;

/// <summary>Reads a <c>Content-Type</c> as the Fetch standard does (extract a MIME type), as far as a page asks.</summary>
internal static class PageMediaType
{
    private const string Blanks = " \t\r\n";

    /// <summary>Gets the type in lower case and the charset as it was written; nulls for what is not there.</summary>
    /// <param name="header">
    /// The value; those of more than one header with a comma between them, as some servers on the way join them. The last one
    /// that is a type counts.
    /// </param>
    public static (string? Type, string? Charset) Parse(string header)
    {
        (string? Type, string? Charset) found = default;
        for (int start = 0; start <= header.Length; )
        {
            int end = EndOfValue(header, start);
            (string? type, string? charset) = ParseOne(header[start..end]);
            if (type is not (null or "*/*"))
                found = (type, charset ?? (type == found.Type ? found.Charset : null));
            start = end + 1;
        }
        return found;
    }

    // A comma inside of quotes ends no value.
    private static int EndOfValue(string header, int at)
    {
        for (bool isQuoted = false; at < header.Length && (header[at] != ',' || isQuoted); at++)
            if (header[at] == '"')
                isQuoted = !isQuoted;
            else if (header[at] == '\\' && isQuoted && at + 1 < header.Length)
                at++;
        return at;
    }

    private static (string? Type, string? Charset) ParseOne(string header)
    {
        int end = header.IndexOf(';');
        ReadOnlySpan<char> type = header.AsSpan(0, end < 0 ? header.Length : end).Trim(Blanks);
        int slash = type.IndexOf('/');
        if (slash < 0 || !PageRequestHeaders.IsToken(type[..slash]) || !PageRequestHeaders.IsToken(type[(slash + 1)..]))
            return default;
        return (type.ToString().ToLowerInvariant(), end < 0 ? null : CharsetOf(header.AsSpan(end + 1)));
    }

    private static string? CharsetOf(ReadOnlySpan<char> rest)
    {
        while (!rest.IsEmpty)
        {
            int mark = rest.IndexOfAny(';', '=');
            if (mark < 0)
                return null;
            ReadOnlySpan<char> name = rest[..mark].Trim(Blanks);
            bool hasValue = rest[mark] == '=';
            rest = rest[(mark + 1)..];
            if (!hasValue)
                continue;
            string value;
            if (rest is ['"', ..])
            {
                value = Quoted(ref rest);
            }
            else
            {
                int end = rest.IndexOf(';');
                value = (end < 0 ? rest : rest[..end]).TrimEnd(Blanks).ToString();
                rest = end < 0 ? default : rest[(end + 1)..];
            }
            if (name.Equals("charset", StringComparison.OrdinalIgnoreCase) && value.Length > 0)
                return value;
        }
        return null;
    }

    // Moves behind the semicolon after the string.
    private static string Quoted(ref ReadOnlySpan<char> rest)
    {
        var value = new StringBuilder();
        int at = 1;
        for (; at < rest.Length && rest[at] != '"'; at++)
        {
            if (rest[at] == '\\' && at + 1 < rest.Length)
                at++;
            value.Append(rest[at]);
        }
        rest = rest[Math.Min(at + 1, rest.Length)..];
        int end = rest.IndexOf(';');
        rest = end < 0 ? default : rest[(end + 1)..];
        return value.ToString();
    }
}
