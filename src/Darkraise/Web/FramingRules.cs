using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>
/// Whether a server lets other pages show its page in a frame: <c>frame-ancestors</c> of its Content-Security-Policy and, where
/// no policy has that, <c>X-Frame-Options</c> (CSP 3 §6.4.2, HTML §7.4.2.3).
/// </summary>
internal static class FramingRules
{
    /// <summary>Decides for one answer.</summary>
    /// <param name="headers">The answer's headers.</param>
    /// <param name="own">The origin of the page's address.</param>
    /// <param name="around">The origins of all pages around the frame.</param>
    /// <returns>Whether each of them may show it.</returns>
    public static bool Allow(IReadOnlyList<NetworkHeader> headers, WebOrigin own, IReadOnlyList<WebOrigin> around)
    {
        bool hasPolicy = false;
        foreach (string[] words in ContentPolicies.Of(headers, "frame-ancestors"))
        {
            hasPolicy = true;
            if (!Allow(words, own, around))
                return false;
        }
        if (hasPolicy)
            return true;
        HashSet<string> options =
        [
            .. ContentPolicies.ValuesOf(headers, "X-Frame-Options").Select(value => value.ToLowerInvariant()),
        ];
        if (options.Count > 1 && options.Overlaps(["deny", "sameorigin", "allowall"]) || options.Contains("deny"))
            return false;
        return !options.Contains("sameorigin") || around.All(page => page.Equals(own));
    }

    /// <summary>Decides for the sources of one <c>frame-ancestors</c>.</summary>
    public static bool Allow(ReadOnlySpan<string> sources, WebOrigin own, IReadOnlyList<WebOrigin> around)
    {
        var list = new SourceList(sources);
        WebAddress self = AddressOf(own);
        foreach (WebOrigin page in around)
            // An origin has no path that a source could be held to.
            if (page.IsOpaque || !list.Matches(AddressOf(page), self, isRedirected: true))
                return false;
        return true;
    }

    private static WebAddress AddressOf(WebOrigin origin) =>
        WebAddress.Parse(origin.IsOpaque ? "about:blank" : origin.ToString(), null)!;
}
