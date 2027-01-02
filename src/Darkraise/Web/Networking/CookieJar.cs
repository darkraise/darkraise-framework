using System.Buffers;
using System.Text;
using Darkraise.Web.Bindings;

namespace Darkraise.Web.Networking;

/// <summary>
/// The cookies of a network (RFC 6265bis). Their texts are what the bytes of the headers are as UTF-8, and a
/// <c>Cookie</c> header is written so. Every member may be called from any thread.
/// </summary>
/// <param name="clock">The clock.</param>
/// <param name="maxPerSite">The most cookies of one registrable domain.</param>
/// <param name="maxCount">The most cookies in all.</param>
internal sealed class CookieJar(TimeProvider clock, int maxPerSite = 180, int maxCount = 3000)
{
    // For how long a cookie that says no SameSite also goes with a form that another site sends, as in Chrome: a sign-in or a
    // payment comes back so, and its site has just set the cookie.
    private static readonly TimeSpan LaxPatience = TimeSpan.FromMinutes(2);

    // What would end the host in an address, or be decoded there.
    private static readonly SearchValues<char> NotInDomain = SearchValues.Create("/\\?#@:%");

    private readonly Lock _gate = new();

    // By the registrable domain, under which every cookie that a host may see or set is; each list in the order they were set.
    private readonly Dictionary<string, List<WebCookie>> _cookies = new(StringComparer.Ordinal);
    private int _count;

    /// <summary>Gets how a request, or a redirect of it, stands to the site it goes to.</summary>
    /// <param name="request">The request.</param>
    /// <param name="target">The origin that this step of the request goes to.</param>
    /// <param name="method">The method of this step, in upper case.</param>
    /// <returns>The relation.</returns>
    public static CookieRelation RelationOf(NetworkRequest request, WebOrigin target, string method)
    {
        if (request.Initiator is not { } initiator)
            return CookieRelation.SameSite;
        bool isSame = WebSite.AreSame(initiator.Origin, target);
        if (request.Destination == NetworkDestination.Document)
            return isSame ? CookieRelation.SameSite
                : method is "GET" or "HEAD" or "OPTIONS" or "TRACE" ? CookieRelation.CrossSiteNavigation
                : CookieRelation.CrossSiteSubmission;
        return PartOf(initiator, target);
    }

    // What a page asks for itself is of its site only when every page around it is too.
    private static CookieRelation PartOf(NetworkInitiator page, WebOrigin target) =>
        !page.IsBelowOtherSite && WebSite.AreSame(page.Origin, target) && WebSite.AreSame(page.TopLevel, target)
            ? CookieRelation.SameSite
            : CookieRelation.CrossSite;

    /// <summary>Gets the value of the <c>Cookie</c> header for a request.</summary>
    /// <param name="address">The http or https address it goes to.</param>
    /// <param name="relation">How the request stands to the site.</param>
    /// <returns>The value; null for no header.</returns>
    public string? HeaderFor(string address, CookieRelation relation) => Read(address, relation, isScript: false);

    /// <summary>Takes a <c>Set-Cookie</c> header; one that the server may not set is dropped.</summary>
    /// <param name="address">The address that answered.</param>
    /// <param name="header">The header's value.</param>
    /// <param name="relation">How the request stood to the site.</param>
    public void Take(string address, string header, CookieRelation relation) => Write(address, header, relation, isScript: false);

    /// <summary>Gets the cookies a script of a page may read.</summary>
    /// <param name="address">The page's address.</param>
    /// <param name="page">The page, and what stands around it.</param>
    /// <returns>The value of <c>document.cookie</c>.</returns>
    public string GetScriptCookies(string address, NetworkInitiator page) =>
        Read(address, PartOf(page, WebOrigin.Of(address)), isScript: true) ?? "";

    /// <summary>Sets a cookie as a script does; one that the page may not set is dropped.</summary>
    /// <param name="address">The page's address.</param>
    /// <param name="page">The page, and what stands around it.</param>
    /// <param name="cookie">The text given to <c>document.cookie</c>.</param>
    public void SetScriptCookie(string address, NetworkInitiator page, string cookie) =>
        Write(address, cookie, PartOf(page, WebOrigin.Of(address)), isScript: true);

    /// <summary>Forgets every cookie.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _cookies.Clear();
            _count = 0;
        }
    }

    /// <summary>Gets the cookies that outlive the session, to save them.</summary>
    /// <returns>Those with an expiry that has not come.</returns>
    public IReadOnlyList<WebCookie> Export()
    {
        DateTimeOffset now = clock.GetUtcNow();
        lock (_gate)
            return [.. _cookies.Values.SelectMany(cookies => cookies).Where(cookie => cookie.Expires > now)];
    }

    /// <summary>
    /// Puts saved cookies back. One that could not have been set, has ended or has no expiry is left out, because the file they
    /// come from may be damaged.
    /// </summary>
    /// <param name="cookies">The cookies.</param>
    public void Import(IEnumerable<WebCookie> cookies)
    {
        DateTimeOffset now = clock.GetUtcNow();
        foreach (WebCookie cookie in cookies)
        {
            if (!IsSound(cookie) || cookie.Expires is not { } expires || expires <= now)
                continue;
            WebCookie kept = cookie with
            {
                Expires = Earlier(expires, now + CookieText.MaxLifetime),
                Created = Earlier(cookie.Created, now),
                LastUsed = Earlier(cookie.LastUsed, now),
            };
            lock (_gate)
            {
                string owner = WebSite.OwnerOf(kept.Domain);
                Purge(owner, now);
                _cookies.TryGetValue(owner, out List<WebCookie>? own);
                if (Find(own, kept) is { } old)
                    Replace(own!, old, kept);
                else
                    Add(owner, kept, now);
            }
        }
    }

    private static DateTimeOffset Earlier(DateTimeOffset one, DateTimeOffset other) => one < other ? one : other;

    private string? Read(string address, CookieRelation relation, bool isScript)
    {
        if (HttpAddress(address) is not { } url)
            return null;
        DateTimeOffset now = clock.GetUtcNow();
        lock (_gate)
        {
            if (!_cookies.TryGetValue(WebSite.OwnerOf(url.Hostname!), out List<WebCookie>? cookies))
                return null;
            var found = new List<WebCookie>();
            for (int i = 0; i < cookies.Count; i++)
                if (Matches(cookies[i], url, now) && !(isScript && cookies[i].IsHttpOnly) && Passes(cookies[i], relation, now))
                    found.Add(
                        cookies[i] = cookies[i] with
                        {
                            LastUsed = now,
                            IsForeign = cookies[i].IsForeign && relation != CookieRelation.SameSite,
                        }
                    );
            if (found.Count == 0)
                return null;
            var text = new StringBuilder();
            foreach (WebCookie cookie in found.OrderByDescending(cookie => cookie.Path.Length).ThenBy(cookie => cookie.Created))
            {
                if (text.Length > 0)
                    text.Append("; ");
                if (cookie.Name.Length > 0)
                    text.Append(cookie.Name).Append('=');
                text.Append(cookie.Value);
            }
            return text.ToString();
        }
    }

    private static bool Matches(WebCookie cookie, WebAddress url, DateTimeOffset now) =>
        (cookie.Expires is not { } expires || expires > now)
        && (!cookie.IsSecure || LocalNetwork.IsTrustworthy(url))
        && (cookie.IsHostOnly ? cookie.Domain == url.Hostname : IsUnder(url.Hostname!, cookie.Domain))
        && IsPathUnder(url.Path, cookie.Path);

    private static bool Passes(WebCookie cookie, CookieRelation relation, DateTimeOffset now) =>
        relation switch
        {
            CookieRelation.SameSite => true,
            CookieRelation.CrossSiteNavigation => cookie.SameSite != CookieSameSite.Strict,
            CookieRelation.CrossSiteSubmission => cookie.SameSite == CookieSameSite.None || now - cookie.LaxSince < LaxPatience,
            _ => cookie.SameSite == CookieSameSite.None,
        };

    // §5.7, the steps of which decide in this order.
    private void Write(string address, string text, CookieRelation relation, bool isScript)
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (HttpAddress(address) is not { } url || CookieText.Parse(text, now) is not { } given)
            return;
        string host = url.Hostname!;
        string owner = WebSite.OwnerOf(host);
        string? domain = InAscii(given.Domain);
        bool isHostOnly = domain is null;
        if (domain is not null && PublicSuffixes.RegistrableDomain(domain) is null)
        {
            // Nobody owns the domain, but its own host may name it.
            if (domain != host)
                return;
            isHostOnly = true;
        }
        // Of a host under a public suffix that is itself under a registered name, as those that a cloud lets to anybody, the name
        // above belongs to another.
        if (!isHostOnly && (!IsUnder(host, domain!) || WebSite.OwnerOf(domain!) != owner) || isScript && given.IsHttpOnly)
            return;
        bool isSecureAddress = LocalNetwork.IsTrustworthy(url);
        if (given.IsSecure && !isSecureAddress || relation == CookieRelation.CrossSite && given.SameSite != CookieSameSite.None)
            return;
        var cookie = new WebCookie(
            given.Name,
            given.Value,
            isHostOnly ? host : domain!,
            isHostOnly,
            given.Path ?? DefaultPath(url.Path),
            given.Expires,
            now,
            now,
            given.IsSecure,
            given.IsHttpOnly,
            given.SameSite
        )
        {
            LaxSince = given.SaysSameSite ? null : now,
            IsForeign = relation != CookieRelation.SameSite,
        };
        if (
            cookie.Path.Length > CookieText.MaxAttribute
            || !KeepsPromises(cookie, isRoot: given.Path == "/")
            // A server reads "=a=b", a cookie without a name, as one named so: over http it could stand in for a secure one.
            || !isSecureAddress && cookie.Name.Length == 0 && cookie.Value.Contains('=')
        )
            return;
        bool hasEnded = cookie.Expires <= now;
        lock (_gate)
        {
            Purge(owner, now);
            _cookies.TryGetValue(owner, out List<WebCookie>? own);
            if (!isSecureAddress && HidesSecure(own, cookie))
                return;
            if (Find(own, cookie) is { } old)
            {
                if (isScript && old.IsHttpOnly)
                    return;
                if (hasEnded)
                    Remove(owner, old);
                else
                    Replace(
                        own!,
                        old,
                        cookie with
                        {
                            Created = old.Created,
                            // A site that sets its cookie with every answer would otherwise never leave these minutes.
                            LaxSince = cookie.LaxSince is not null && cookie.Value == old.Value ? old.LaxSince : cookie.LaxSince,
                            IsForeign = cookie.IsForeign && old.IsForeign,
                        }
                    );
            }
            else if (!hasEnded)
                Add(owner, cookie, now);
        }
    }

    // As the host of an address is written; one that cannot be is left as it is, and no host is under it.
    private static string? InAscii(string? domain) =>
        domain is null || Ascii.IsValid(domain) || domain.AsSpan().ContainsAny(NotInDomain)
            ? domain
            : WebAddress.Parse($"https://{domain}/", null)?.Hostname ?? domain;

    // What SameSite=None and the prefixes of a name promise a server: "Store a Cookie" of draft-ietf-httpbis-layered-cookies, which
    // adds the two of __Http- to those of RFC 6265bis.
    private static bool KeepsPromises(WebCookie cookie, bool isRoot)
    {
        if (cookie.SameSite == CookieSameSite.None && !cookie.IsSecure)
            return false;
        // A server reads such a value, sent without a name, as a name with its prefix.
        if (cookie.Name.Length == 0)
            return !(Begins(cookie.Value, "__Secure-") || Begins(cookie.Value, "__Host-") || Begins(cookie.Value, "__Http-"));
        // A server alone sets those, for a script sets no HttpOnly.
        bool isHttp = Begins(cookie.Name, "__Http-") || Begins(cookie.Name, "__Host-Http-");
        bool isHost = Begins(cookie.Name, "__Host-");
        bool isSecure = isHttp || isHost || Begins(cookie.Name, "__Secure-");
        return (!isSecure || cookie.IsSecure) && (!isHttp || cookie.IsHttpOnly) && (!isHost || cookie.IsHostOnly && isRoot);

        static bool Begins(string text, string prefix) => text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static bool HidesSecure(List<WebCookie>? cookies, WebCookie cookie) =>
        cookies is not null
        && cookies.Exists(old =>
            old.IsSecure
            && old.Name == cookie.Name
            && (IsUnder(old.Domain, cookie.Domain) || IsUnder(cookie.Domain, old.Domain))
            && IsPathUnder(cookie.Path, old.Path)
        );

    private static WebCookie? Find(List<WebCookie>? cookies, WebCookie cookie) =>
        cookies?.Find(old =>
            old.Name == cookie.Name
            && old.Domain == cookie.Domain
            && old.IsHostOnly == cookie.IsHostOnly
            && old.Path == cookie.Path
        );

    private static void Replace(List<WebCookie> cookies, WebCookie old, WebCookie cookie) =>
        cookies[cookies.IndexOf(old)] = cookie;

    private void Remove(string owner, WebCookie cookie)
    {
        _count--;
        _cookies[owner].Remove(cookie);
        if (_cookies[owner].Count == 0)
            _cookies.Remove(owner);
    }

    private void Purge(string owner, DateTimeOffset now)
    {
        if (!_cookies.TryGetValue(owner, out List<WebCookie>? cookies))
            return;
        _count -= cookies.RemoveAll(cookie => cookie.Expires <= now);
        if (cookies.Count == 0)
            _cookies.Remove(owner);
    }

    // After the purge of the cookie's owner.
    private void Add(string owner, WebCookie cookie, DateTimeOffset now)
    {
        if (!_cookies.TryGetValue(owner, out List<WebCookie>? cookies))
            _cookies[owner] = cookies = [];
        cookies.Add(cookie);
        _count++;
        // Those over https go last, so that an http page cannot push them out.
        if (cookies.Count > maxPerSite)
            Remove(owner, cookies.MinBy(old => (old.IsSecure, old.LastUsed))!);
        if (_count <= maxCount)
            return;
        foreach (string key in _cookies.Keys.ToArray())
            Purge(key, now);
        if (_count > maxCount)
            RemoveOne();
    }

    // Of what pages of other sites have set, as long as there is any, and from the site that has the most: neither one site with
    // many cookies nor many sites with a few that one page brings along push out what signs the user in elsewhere.
    private void RemoveOne()
    {
        bool isForeign = _cookies.Values.Any(cookies => cookies.Exists(cookie => cookie.IsForeign));
        (string owner, List<WebCookie> most) = _cookies.MaxBy(site =>
            (site.Value.Count(cookie => cookie.IsForeign || !isForeign), -site.Value.Min(cookie => cookie.LastUsed).UtcTicks)
        );
        Remove(owner, most.Where(cookie => cookie.IsForeign || !isForeign).MinBy(cookie => cookie.LastUsed)!);
    }

    private static bool IsSound(WebCookie cookie) =>
        cookie is { Name: not null, Value: not null, Domain: not null, Path: not null }
        && cookie.SameSite is CookieSameSite.Lax or CookieSameSite.Strict or CookieSameSite.None
        && (cookie.Name.Length > 0 || cookie.Value.Length > 0)
        && CookieText.Fits(cookie.Name, cookie.Value)
        && !cookie.Name.AsSpan().ContainsAny('=', ';')
        && !cookie.Value.Contains(';')
        && !CookieText.HasControl(cookie.Name)
        && !CookieText.HasControl(cookie.Value)
        && !CookieText.HasControl(cookie.Path)
        && cookie.Path.StartsWith('/')
        && cookie.Path.Length <= CookieText.MaxAttribute
        && WebOrigin.Of($"https://{cookie.Domain}").Host == cookie.Domain
        && (cookie.IsHostOnly || PublicSuffixes.RegistrableDomain(cookie.Domain) is not null)
        && KeepsPromises(cookie, isRoot: cookie.Path == "/");

    private static WebAddress? HttpAddress(string address) =>
        WebAddress.Parse(address, null) is { Scheme: "http" or "https", Hostname.Length: > 0 } url ? url : null;

    private static bool IsUnder(string host, string domain) =>
        host == domain
        || host.Length > domain.Length
            && host.EndsWith(domain, StringComparison.Ordinal)
            && host[^(domain.Length + 1)] == '.'
            && !PublicSuffixes.IsNumber(host);

    private static bool IsPathUnder(string path, string parent) =>
        path.StartsWith(parent, StringComparison.Ordinal)
        && (path.Length == parent.Length || parent.EndsWith('/') || path[parent.Length] == '/');

    private static string DefaultPath(string path) => path.LastIndexOf('/') is > 0 and var end ? path[..end] : "/";
}
