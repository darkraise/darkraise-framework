using System.Globalization;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>
/// Whether a server lets other pages show its page in a frame: <c>frame-ancestors</c> of its Content-Security-Policy and, where
/// no policy has that, <c>X-Frame-Options</c> (CSP 3 §6.4.2, HTML §7.4.2.3).
/// </summary>
internal static class FramingRules
{
    // More than a server sends; what comes after them is as good as a refusal.
    private const int MaxSources = 1000;

    /// <summary>Decides for one answer.</summary>
    /// <param name="headers">The answer's headers.</param>
    /// <param name="own">The origin of the page's address.</param>
    /// <param name="around">The origins of all pages around the frame.</param>
    /// <returns>Whether each of them may show it.</returns>
    public static bool Allow(IReadOnlyList<NetworkHeader> headers, WebOrigin own, IReadOnlyList<WebOrigin> around)
    {
        bool hasPolicy = false;
        foreach (string policy in ValuesOf(headers, "Content-Security-Policy"))
        {
            if (AncestorsOf(policy) is not { } sources)
                continue;
            hasPolicy = true;
            if (sources.Length > MaxSources || !around.All(page => sources.Any(source => Matches(source, page, own))))
                return false;
        }
        if (hasPolicy)
            return true;
        HashSet<string> options = [.. ValuesOf(headers, "X-Frame-Options").Select(value => value.ToLowerInvariant())];
        if (options.Count > 1 && options.Overlaps(["deny", "sameorigin", "allowall"]) || options.Contains("deny"))
            return false;
        return !options.Contains("sameorigin") || around.All(page => page.Equals(own));
    }

    private static IEnumerable<string> ValuesOf(IReadOnlyList<NetworkHeader> headers, string name) =>
        headers
            .Where(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            .SelectMany(header => header.Value.Split(','))
            .Select(value => value.Trim())
            .Where(value => value.Length > 0);

    // The first directive of a name counts.
    private static string[]? AncestorsOf(string policy)
    {
        foreach (string directive in policy.Split(';'))
        {
            string[] words = directive.Split([' ', '\t', '\n', '\f', '\r'], StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 0 && words[0].Equals("frame-ancestors", StringComparison.OrdinalIgnoreCase))
                return words[1..];
        }
        return null;
    }

    private static bool Matches(string source, WebOrigin page, WebOrigin own)
    {
        if (page.IsOpaque)
            return false;
        source = source.ToLowerInvariant();
        if (source == "*")
            return true;
        if (source == "'self'")
            return page.Equals(own);
        if (source.EndsWith(':'))
            return IsScheme(source[..^1], page);
        int start = source.IndexOf("://", StringComparison.Ordinal);
        if (!IsScheme(start < 0 ? own.Scheme : source[..start], page))
            return false;
        string rest = start < 0 ? source : source[(start + 3)..];
        int path = rest.IndexOf('/');
        rest = path < 0 ? rest : rest[..path];
        int colon = rest.LastIndexOf(':');
        string? port = colon < 0 || rest.EndsWith(']') ? null : rest[(colon + 1)..];
        string host = port is null ? rest : rest[..colon];
        return IsHost(host, page.Host) && IsPort(port, page);
    }

    // A rule for http holds for the same place over https too.
    private static bool IsScheme(string scheme, WebOrigin page) =>
        page.Scheme == scheme || scheme == "http" && page.Scheme == "https";

    private static bool IsHost(string pattern, string host) =>
        pattern.StartsWith("*.", StringComparison.Ordinal)
            ? pattern.Length > 2 && host.Length >= pattern.Length && host.EndsWith(pattern[1..], StringComparison.Ordinal)
            : pattern == "*" || pattern == host;

    private static bool IsPort(string? port, WebOrigin page)
    {
        int usual = page.Scheme == "https" ? 443 : 80;
        if (port is null)
            return page.Port == usual;
        return port == "*"
            || port == page.Port.ToString(CultureInfo.InvariantCulture)
            || port == "80" && page is { Scheme: "https", Port: 443 };
    }
}
