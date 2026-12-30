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
}

/// <summary>Who asks: the page a request comes from. A request of the user's own has none.</summary>
/// <param name="Origin">The page's origin.</param>
/// <param name="TopLevel">The origin of the page in the window; the same as <paramref name="Origin"/> outside of frames.</param>
/// <param name="IsLocalNetwork">
/// Whether the page came from this computer or the local network (<see cref="NetworkResponse.IsLocalNetwork"/>), or is a
/// local file: only such a page reaches there without the user's word.
/// </param>
public sealed record NetworkInitiator(WebOrigin Origin, WebOrigin TopLevel, bool IsLocalNetwork);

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
    /// Gets the address of the page to name as the referrer, or null for none. The network cuts it for the server it goes
    /// to, at every redirect again: the whole address without its fragment within one origin, the origin alone to another,
    /// and nothing from https to http.
    /// </summary>
    public string? Referrer { get; init; }

    /// <summary>Gets whether cookies are sent and taken. Defaults to true.</summary>
    public bool UsesCookies { get; init; } = true;

    /// <summary>Gets how a kept answer is used.</summary>
    public NetworkCacheMode CacheMode { get; init; }
}
