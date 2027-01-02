using System.Buffers;
using System.Globalization;
using System.Text;

namespace Darkraise.Web.Networking;

/// <summary>Writes the headers of a step: those the network says itself, and what the page may add to them.</summary>
internal sealed class PageRequestHeaders
{
    private const int MaxCount = 200;
    private const int MaxLength = 128 * 1024;
    private const int MaxLanguages = 10;
    private const int MaxReferrer = 4096;

    private const string OfToken = "!#$%&'*+-.^_`|~0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

    private static readonly SearchValues<char> InToken = SearchValues.Create(OfToken);
    private static readonly SearchValues<byte> InTokenBytes = SearchValues.Create(Encoding.ASCII.GetBytes(OfToken));

    // The Fetch standard's forbidden request headers beside Proxy-* and Sec-*, and those the network writes itself.
    private static readonly HashSet<string> NotThePages = new(StringComparer.OrdinalIgnoreCase)
    {
        "Accept-Charset",
        "Accept-Encoding",
        "Access-Control-Request-Headers",
        "Access-Control-Request-Method",
        "Access-Control-Request-Private-Network",
        "Connection",
        "Content-Length",
        "Cookie",
        "Cookie2",
        "Date",
        "DNT",
        "Expect",
        "Host",
        "Keep-Alive",
        "Origin",
        "Referer",
        "Set-Cookie",
        "TE",
        "Trailer",
        "Transfer-Encoding",
        "Upgrade",
        "User-Agent",
        "Via",
    };

    private static readonly HashSet<string> OfTheBody = new(StringComparer.OrdinalIgnoreCase)
    {
        "Content-Encoding",
        "Content-Language",
        "Content-Location",
        "Content-Type",
    };

    private readonly NetworkHeader[] _always;

    public PageRequestHeaders(PageNetworkOptions options)
    {
        List<NetworkHeader> always = [new("User-Agent", options.UserAgent)];
        if (options.Languages.Count > 0)
            always.Add(new("Accept-Language", string.Join(",", options.Languages.Take(MaxLanguages).Select(Weighted))));
        _always = [.. always];
        SendsDoNotTrack = options.SendsDoNotTrack;
    }

    public bool SendsDoNotTrack { get; set; }

    public static bool IsToken(ReadOnlySpan<char> text) => !text.IsEmpty && !text.ContainsAnyExcept(InToken);

    public static bool IsToken(ReadOnlySpan<byte> text) => !text.IsEmpty && !text.ContainsAnyExcept(InTokenBytes);

    public List<NetworkHeader> For(PageStep step)
    {
        List<NetworkHeader> own = OfPage(step);
        List<NetworkHeader> headers = [.. _always.Where(header => !Has(own, header.Name))];
        if (SendsDoNotTrack)
            headers.Add(new("DNT", "1"));
        headers.AddRange(own);
        if (!Has(own, "Accept"))
            headers.Add(new("Accept", Accepted(step.Request.Destination)));
        if (OriginOf(step) is { } origin)
            headers.Add(new("Origin", origin));
        if (ReferrerFor(step) is { } referrer)
            headers.Add(new("Referer", referrer));
        if (step.IsTrustworthy)
        {
            NetworkDestination destination = step.Request.Destination;
            headers.Add(new("Sec-Fetch-Dest", NameOf(destination)));
            headers.Add(new("Sec-Fetch-Mode", ModeOf(step)));
            headers.Add(new("Sec-Fetch-Site", NameOf(step.Relation)));
        }
        headers.Add(new("Accept-Encoding", ContentCoding.Accepted));
        return headers;
    }

    /// <summary>Writes the question whether the server takes a step, with these names of headers.</summary>
    public List<NetworkHeader> ForQuestion(PageStep step, string[] names)
    {
        List<NetworkHeader> headers = For(step.Question());
        headers.Add(new("Access-Control-Request-Method", step.Method));
        if (names.Length > 0)
            headers.Add(new("Access-Control-Request-Headers", string.Join(",", names)));
        return headers;
    }

    /// <summary>
    /// Writes what a reload tells the caches on the way to the server (Fetch, HTTP-network-or-cache fetch). It says nothing
    /// about the answer, so it is no part of what the own cache compares.
    /// </summary>
    public static NetworkHeader[] ForCaches(NetworkRequest request) =>
        request.Headers.Any(static header => header.Name.Equals("Cache-Control", StringComparison.OrdinalIgnoreCase))
            ? []
            : request.CacheMode switch
            {
                NetworkCacheMode.Revalidate => [new("Cache-Control", "max-age=0")],
                NetworkCacheMode.Reload or NetworkCacheMode.NoStore =>
                [
                    new("Cache-Control", "no-cache"),
                    new("Pragma", "no-cache"),
                ],
                _ => [],
            };

    /// <summary>Gets what the page adds, without what it may not say.</summary>
    public static List<NetworkHeader> OfPage(PageStep step)
    {
        List<NetworkHeader> headers = [];
        if (step.IsQuestion)
            return headers;
        int length = 0;
        int count = 0;
        foreach (NetworkHeader header in step.Request.Headers)
        {
            string value = header.Value.Trim(' ', '\t', '\r', '\n');
            if (
                !IsToken(header.Name)
                || value.AsSpan().ContainsAny('\r', '\n', '\0')
                || value.AsSpan().ContainsAnyExceptInRange('\0', '\u00ff')
                || IsForbidden(header.Name, value)
                || step.HasLostBody && OfTheBody.Contains(header.Name)
                || step.HasLeftOrigin && header.Name.Equals("Authorization", StringComparison.OrdinalIgnoreCase)
                || step is { Type: NetworkResponseType.Opaque, Request.Destination: not NetworkDestination.Report }
                    && !CrossOriginRules.IsSafeWithoutAsking(header.Name, value)
            )
                continue;
            length += header.Name.Length + value.Length;
            if (++count > MaxCount || length > MaxLength)
                throw new PageNetworkException(NetworkFailure.TooLarge, "The page asked with headers that are too large.");
            headers.Add(new(header.Name, value));
        }
        return headers;
    }

    private static bool Has(List<NetworkHeader> headers, string name) =>
        headers.Exists(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a page may not set a header, by its value for those that name a method.</summary>
    public static bool IsForbidden(string name, string value) =>
        NotThePages.Contains(name)
        || name.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Sec-", StringComparison.OrdinalIgnoreCase)
        || name.ToUpperInvariant() is "X-HTTP-METHOD" or "X-HTTP-METHOD-OVERRIDE" or "X-METHOD-OVERRIDE"
            && value.Split(',').Any(static method => HttpPageNetwork.IsForbiddenMethod(method.Trim()));

    // A request whose answer another server has to give the page names the page too.
    private static string? OriginOf(PageStep step)
    {
        if (step.Request.Initiator is not { } page)
            return null;
        if (step.Type == NetworkResponseType.Cors)
            return step.InitiatorText;
        if (step.Method is "GET" or "HEAD")
            return null;
        bool isHidden = step.ReferrerPolicy switch
        {
            NetworkReferrerPolicy.Origin or NetworkReferrerPolicy.OriginWhenCrossOrigin or NetworkReferrerPolicy.UnsafeUrl =>
                false,
            NetworkReferrerPolicy.NoReferrer => step.Request.Mode != NetworkMode.Cors,
            NetworkReferrerPolicy.SameOrigin when !page.Origin.Equals(step.Origin) => true,
            _ => page.Origin.Scheme == "https" && step.Address.Scheme != "https",
        };
        return isHidden ? "null" : step.InitiatorText;
    }

    /// <summary>Gets what the server of a step is told of the page (Referrer Policy §8.3); null for nothing.</summary>
    public static string? ReferrerFor(PageStep step)
    {
        if (step.Referrer is not { } text || Bindings.WebAddress.Parse(text, null) is not { Scheme: "http" or "https" } address)
            return null;
        address = address.With("username", "") ?? address;
        address = (address.With("password", "") ?? address) with { Fragment = null };
        string own = WebOrigin.Of(address.ToString()).ToString();
        string origin = $"{own}/";
        string whole = address.ToString();
        if (whole.Length > MaxReferrer)
            whole = origin;
        bool isSame = own == step.Origin.ToString();
        bool isDowngrade = address.Scheme == "https" && step.Address.Scheme != "https";
        return step.ReferrerPolicy switch
        {
            NetworkReferrerPolicy.NoReferrer => null,
            NetworkReferrerPolicy.NoReferrerWhenDowngrade => isDowngrade ? null : whole,
            NetworkReferrerPolicy.SameOrigin => isSame ? whole : null,
            NetworkReferrerPolicy.Origin => origin,
            NetworkReferrerPolicy.StrictOrigin => isDowngrade ? null : origin,
            NetworkReferrerPolicy.OriginWhenCrossOrigin => isSame ? whole : origin,
            NetworkReferrerPolicy.UnsafeUrl => whole,
            _ => isSame ? whole
            : isDowngrade ? null
            : origin,
        };
    }

    private static string Weighted(string language, int index) =>
        index == 0 ? language : string.Create(CultureInfo.InvariantCulture, $"{language};q=0.{10 - index}");

    private static string Accepted(NetworkDestination destination) =>
        destination switch
        {
            NetworkDestination.Document or NetworkDestination.Frame =>
                "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
            NetworkDestination.Image => "image/png,image/svg+xml,image/*;q=0.8,*/*;q=0.5",
            NetworkDestination.Style => "text/css,*/*;q=0.1",
            _ => "*/*",
        };

    private static string NameOf(NetworkDestination destination) =>
        destination switch
        {
            NetworkDestination.Document => "document",
            NetworkDestination.Frame => "iframe",
            NetworkDestination.Style => "style",
            NetworkDestination.Script => "script",
            NetworkDestination.Image => "image",
            NetworkDestination.Json => "json",
            NetworkDestination.Font => "font",
            NetworkDestination.Report => "report",
            _ => "empty",
        };

    private static string ModeOf(PageStep step) =>
        step.IsNavigation
            ? "navigate"
            : step.Request.Mode switch
            {
                NetworkMode.Cors => "cors",
                NetworkMode.SameOrigin => "same-origin",
                _ => "no-cors",
            };

    private static string NameOf(PageRelation relation) =>
        relation switch
        {
            PageRelation.None => "none",
            PageRelation.SameOrigin => "same-origin",
            PageRelation.SameSite => "same-site",
            _ => "cross-site",
        };
}
