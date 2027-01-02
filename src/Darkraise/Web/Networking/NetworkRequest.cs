using Darkraise.Web.Bindings;

namespace Darkraise.Web.Networking;

/// <summary>A header's name, compared without regard to case, and its value.</summary>
/// <param name="Name">The name.</param>
/// <param name="Value">The value.</param>
public readonly record struct NetworkHeader(string Name, string Value);

/// <summary>What a request is for: it decides the headers a server is told and what may be blocked.</summary>
public enum NetworkDestination
{
    /// <summary>The page itself, as a link, a form or the user opens it.</summary>
    Document,

    /// <summary>A page inside the page.</summary>
    Frame,

    /// <summary>A style sheet.</summary>
    Style,

    /// <summary>A script.</summary>
    Script,

    /// <summary>An image.</summary>
    Image,

    /// <summary>What a script asks for.</summary>
    Fetch,

    /// <summary>A module that is JSON.</summary>
    Json,

    /// <summary>A file of another kind.</summary>
    Other,

    /// <summary>A font. It is asked for with <see cref="NetworkMode.Cors"/>.</summary>
    Font,

    /// <summary>What a page tells its server went against its policies. Nobody reads the answer.</summary>
    Report,
}

/// <summary>What another origin's server has to agree to (the Fetch standard's modes). A page and a frame need no word of it.</summary>
public enum NetworkMode
{
    /// <summary>
    /// Any origin answers, and the answer of another one is <see cref="NetworkResponseType.Opaque"/>. It is asked with GET, HEAD
    /// or POST alone, and with no header that a form could not send.
    /// </summary>
    NoCors,

    /// <summary>
    /// Another origin says in its answer whether the page may read it, and is asked before when a form could not send the
    /// request. A script module is asked for so too.
    /// </summary>
    Cors,

    /// <summary>Another origin is not asked.</summary>
    SameOrigin,
}

/// <summary>Whose cookies go along with a request and are taken from its answer.</summary>
public enum NetworkCredentials
{
    /// <summary>Those of every server, where <c>SameSite</c> lets them.</summary>
    Include,

    /// <summary>Those of the page's own origin, until a redirect leads to another one.</summary>
    SameOrigin,

    /// <summary>None.</summary>
    Omit,
}

/// <summary>What a redirect does.</summary>
public enum NetworkRedirect
{
    /// <summary>It is followed.</summary>
    Follow,

    /// <summary>It ends the request with <see cref="NetworkFailure.RefusedRedirect"/>.</summary>
    Error,

    /// <summary>It is the answer, a <see cref="NetworkResponseType.OpaqueRedirect"/>.</summary>
    Manual,
}

/// <summary>How a request uses what the network has kept.</summary>
public enum NetworkCacheMode
{
    /// <summary>A kept answer while it is fresh; an old one is asked about.</summary>
    Default,

    /// <summary>A kept answer however old: going back and forward.</summary>
    PreferKept,

    /// <summary>A kept answer only after the server said that it still holds: a reload.</summary>
    Revalidate,

    /// <summary>Never a kept answer; the new one is kept: a reload that also skips the cache.</summary>
    Reload,

    /// <summary>Never a kept answer, and the new one is not kept.</summary>
    NoStore,

    /// <summary>A kept answer however old, and no server is asked when there is none.</summary>
    OnlyKept,
}

/// <summary>Who asks: the page a request comes from. A request of the user's own has none.</summary>
/// <param name="Origin">The page's origin.</param>
/// <param name="TopLevel">The origin of the page in the window; the same as <paramref name="Origin"/> outside of frames.</param>
/// <param name="IsLocalNetwork">
/// Whether the page came from this computer or the local network (<see cref="NetworkResponse.IsLocalNetwork"/>), or is a
/// local file: only such a page reaches there without the user's word.
/// </param>
public sealed record NetworkInitiator(WebOrigin Origin, WebOrigin TopLevel, bool IsLocalNetwork)
{
    /// <summary>
    /// Gets whether the page is a frame with a page of another site somewhere around it: to that page it is a part of
    /// another site, whatever the page in the window is.
    /// </summary>
    public bool IsBelowOtherSite { get; init; }

    /// <summary>
    /// Gets whether the page or one around it came over https, which a page whose origin a sandbox took does not tell: it takes
    /// no parts over http (Mixed Content §4.3).
    /// </summary>
    internal bool IsSecurePage { get; init; }
}

/// <summary>A request of a page to a web server.</summary>
public sealed class NetworkRequest
{
    /// <summary>Gets the http or https address, whose fragment is not sent.</summary>
    public required string Address { get; init; }

    /// <summary>Gets what the request is for.</summary>
    public required NetworkDestination Destination { get; init; }

    /// <summary>Gets who asks; null for the user: a typed address, a bookmark.</summary>
    public NetworkInitiator? Initiator { get; init; }

    /// <summary>Gets the method, in upper case. Defaults to GET.</summary>
    public string Method { get; init; } = "GET";

    /// <summary>
    /// Gets the headers beside those the network writes itself: <c>Host</c>, <c>Cookie</c>, <c>Origin</c>, <c>Referer</c>,
    /// <c>User-Agent</c>, <c>Accept-Encoding</c>, <c>Accept-Language</c> and, unless it is given here, <c>Accept</c>.
    /// </summary>
    public IReadOnlyList<NetworkHeader> Headers { get; init; } = [];

    /// <summary>Gets the body, whose type is a <c>Content-Type</c> of <see cref="Headers"/>; null for none.</summary>
    public ReadOnlyMemory<byte>? Body { get; init; }

    /// <summary>
    /// Gets what is told the bytes of <see cref="Body"/> that were sent so far, on any thread; it starts again when the body is
    /// sent again. Null for nobody.
    /// </summary>
    public Action<long>? BodySent { get; init; }

    /// <summary>
    /// Gets the address of the page to name as the referrer, or null for none. The network cuts it for the server it goes to
    /// as <see cref="ReferrerPolicy"/> says, at every redirect again.
    /// </summary>
    public string? Referrer { get; init; }

    /// <summary>Gets what the servers are told of <see cref="Referrer"/>; a redirect may name another policy.</summary>
    public NetworkReferrerPolicy ReferrerPolicy { get; init; }

    /// <summary>Gets what another origin's server has to agree to; without meaning for a page and a frame.</summary>
    public NetworkMode Mode { get; init; }

    /// <summary>Gets whose cookies are sent and taken. Defaults to those of every server.</summary>
    public NetworkCredentials Credentials { get; init; }

    /// <summary>Gets what a redirect does. Of another origin it is only followed, unless <see cref="Mode"/> is Cors.</summary>
    public NetworkRedirect Redirect { get; init; }

    /// <summary>
    /// Gets what is asked, on any thread, with the address of each redirect before it is followed: false ends the request with
    /// <see cref="NetworkFailure.RefusedRedirect"/>. Null where the page follows any. A page that has
    /// <c>upgrade-insecure-requests</c> takes no answer from an address over http that it would have asked for over https.
    /// </summary>
    public Func<string, bool>? MayRedirectTo { get; init; }

    // Gives, on any thread, the address to ask for in place of one that a redirect leads to (Upgrade Insecure Requests §4.1).
    internal Func<WebAddress, WebAddress>? Upgraded { get; init; }

    /// <summary>
    /// Gets whether another origin is asked before the request in <see cref="NetworkMode.Cors"/>, though a form could have sent
    /// it too: an upload that is watched tells whether there is a server.
    /// </summary>
    public bool AsksFirst { get; init; }

    /// <summary>Gets how a kept answer is used.</summary>
    public NetworkCacheMode CacheMode { get; init; }

    // Of a list that its authority has signed: a secure connection to fetch it would need a check of its own.
    internal bool StaysOnHttp { get; init; }
}
