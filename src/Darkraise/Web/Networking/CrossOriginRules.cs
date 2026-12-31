using System.Globalization;

namespace Darkraise.Web.Networking;

/// <summary>What a page may ask of another origin and read of its answer (the Fetch standard's CORS protocol).</summary>
internal static class CrossOriginRules
{
    private const int MaxSafeValue = 128;
    private const int MaxSafeValues = 1024;

    // Nobody lists more names than these for one address, and a header may be as long as its server likes.
    private const int MaxNames = 1000;

    private static readonly HashSet<string> SafeResponseHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cache-Control",
        "Content-Language",
        "Content-Length",
        "Content-Type",
        "Expires",
        "Last-Modified",
        "Pragma",
    };

    /// <summary>Whether a form could send the method.</summary>
    public static bool IsSafe(string method) => method is "GET" or "HEAD" or "POST";

    /// <summary>Whether a form could send the header (a CORS-safelisted request-header).</summary>
    public static bool IsSafe(string name, string value) =>
        value.Length <= MaxSafeValue
        && name.ToLowerInvariant() switch
        {
            "accept" => !value.Any(IsUnsafe),
            "accept-language" or "content-language" => value.All(static c =>
                char.IsAsciiLetterOrDigit(c) || c is ' ' or '*' or ',' or '-' or '.' or ';' or '='
            ),
            // One type and no list, which a server may read in another way.
            "content-type" => !value.Any(static c => c == ',' || IsUnsafe(c))
                && PageMediaType.Parse(value).Type
                    is "application/x-www-form-urlencoded"
                        or "multipart/form-data"
                        or "text/plain",
            "range" => IsSimpleRange(value),
            _ => false,
        };

    /// <summary>Whether a request that does not ask for the server's word may have the header.</summary>
    public static bool IsSafeWithoutAsking(string name, string value) =>
        !name.Equals("Range", StringComparison.OrdinalIgnoreCase) && IsSafe(name, value);

    /// <summary>Gets the names, in lower case, sorted and each once, that the server is asked about first.</summary>
    public static string[] UnsafeNames(IReadOnlyList<NetworkHeader> headers)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        int length = 0;
        foreach (NetworkHeader header in headers)
            if (!IsSafe(header.Name, header.Value))
                names.Add(header.Name.ToLowerInvariant());
            else
                length += header.Value.Length;
        if (length > MaxSafeValues)
            foreach (NetworkHeader header in headers)
                names.Add(header.Name.ToLowerInvariant());
        return [.. names];
    }

    /// <summary>Whether an answer says that the page may read it (the CORS check).</summary>
    public static bool Allows(string origin, bool withCredentials, IEnumerable<NetworkHeader> headers)
    {
        string? allowed = Joined(headers, "Access-Control-Allow-Origin");
        return allowed is not null
            && (
                allowed == "*" && !withCredentials
                || allowed == origin && (!withCredentials || Joined(headers, "Access-Control-Allow-Credentials") == "true")
            );
    }

    /// <summary>Gets the headers that a script may read of another origin's answer.</summary>
    public static IReadOnlyList<NetworkHeader> Exposed(IReadOnlyList<NetworkHeader> headers, bool withCredentials)
    {
        string[] named = ListOf(headers, "Access-Control-Expose-Headers") ?? [];
        bool isAny = !withCredentials && named.Contains("*");
        var names = named.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. headers.Where(header => isAny || SafeResponseHeaders.Contains(header.Name) || names.Contains(header.Name))];
    }

    /// <summary>
    /// Reads a header that lists names, however often it was sent: null when one of them is none, empty without the header.
    /// </summary>
    public static string[]? ListOf(IEnumerable<NetworkHeader> headers, string name)
    {
        if (Joined(headers, name) is not { } text)
            return [];
        var list = new List<string>();
        foreach (Range part in text.AsSpan().Split(','))
        {
            ReadOnlySpan<char> word = text.AsSpan(part).Trim(" \t");
            if (word.IsEmpty)
                continue;
            if (!PageRequestHeaders.IsToken(word))
                return null;
            if (list.Count == MaxNames)
                break;
            list.Add(word.ToString());
        }
        return [.. list];
    }

    /// <summary>
    /// Whether an answer says that pages of other origins or sites may not have it as a part of theirs (the
    /// <c>Cross-Origin-Resource-Policy</c> header).
    /// </summary>
    public static bool IsKeptFrom(WebOrigin page, WebOrigin server, IEnumerable<NetworkHeader> headers) =>
        Joined(headers, "Cross-Origin-Resource-Policy") switch
        {
            "same-origin" => !page.Equals(server),
            // Of http and https alike, but a secure server does not count a page of http to its own.
            "same-site" => page.IsOpaque
                || WebSite.OwnerOf(page.Host) != WebSite.OwnerOf(server.Host)
                || page.Scheme != "https" && server.Scheme == "https",
            _ => false,
        };

    /// <summary>Gets a header's values with commas between them, as one that was sent once; null when it was not sent.</summary>
    public static string? Joined(IEnumerable<NetworkHeader> headers, string name)
    {
        List<string> values =
        [
            .. headers
                .Where(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                .Select(static header => header.Value.Trim(' ', '\t')),
        ];
        return values.Count == 0 ? null : string.Join(", ", values);
    }

    private static bool IsUnsafe(char c) =>
        c
            is < ' '
                and not '\t'
                or '"'
                or '('
                or ')'
                or ':'
                or '<'
                or '>'
                or '?'
                or '@'
                or '['
                or '\\'
                or ']'
                or '{'
                or '}'
                or '\x7f';

    // bytes=a- or bytes=a-b.
    private static bool IsSimpleRange(string value)
    {
        if (!value.StartsWith("bytes=", StringComparison.Ordinal) || value.IndexOf('-') is not (> 6 and var dash))
            return false;
        ReadOnlySpan<char> last = value.AsSpan(dash + 1);
        return long.TryParse(value.AsSpan(6, dash - 6), NumberStyles.None, CultureInfo.InvariantCulture, out long from)
            && (last.IsEmpty || long.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out long to) && from <= to);
    }
}
