namespace Darkraise.Web.Networking;

/// <summary>Which requests from other sites a cookie goes with.</summary>
public enum CookieSameSite
{
    /// <summary>Those that open a page in the window with a safe method. What a cookie that says nothing gets.</summary>
    Lax,

    /// <summary>None.</summary>
    Strict,

    /// <summary>All.</summary>
    None,
}

/// <summary>How a request stands to the site it goes to, which decides what its cookies' <c>SameSite</c> lets through.</summary>
internal enum CookieRelation
{
    /// <summary>The user asks, or a page of the same site.</summary>
    SameSite,

    /// <summary>A page of another site opens the address in the window, with a safe method.</summary>
    CrossSiteNavigation,

    /// <summary>A page of another site opens the address in the window with another method, such as POST.</summary>
    CrossSiteSubmission,

    /// <summary>A page of another site asks for a part of itself.</summary>
    CrossSite,
}

/// <summary>
/// A cookie as an <see cref="HttpPageNetwork"/> keeps it, and as a host saves it in the user's profile
/// (<see cref="HttpPageNetwork.ExportCookies"/>).
/// </summary>
/// <param name="Name">The name; may be empty.</param>
/// <param name="Value">The value.</param>
/// <param name="Domain">The host it belongs to, as <see cref="WebOrigin.Host"/> gives it.</param>
/// <param name="IsHostOnly">Whether the hosts under <paramref name="Domain"/> do not get it.</param>
/// <param name="Path">The path it goes to, with the paths under it.</param>
/// <param name="Expires">When it ends; null for the end of the session.</param>
/// <param name="Created">When it was first set.</param>
/// <param name="LastUsed">When it was last sent, read or set.</param>
/// <param name="IsSecure">Whether it goes over https alone.</param>
/// <param name="IsHttpOnly">Whether scripts do not see it.</param>
/// <param name="SameSite">Which requests from other sites it goes with.</param>
public sealed record WebCookie(
    string Name,
    string Value,
    string Domain,
    bool IsHostOnly,
    string Path,
    DateTimeOffset? Expires,
    DateTimeOffset Created,
    DateTimeOffset LastUsed,
    bool IsSecure,
    bool IsHttpOnly,
    CookieSameSite SameSite
)
{
    // When a cookie that says no SameSite got its value; null for one that says it, and for a saved one.
    internal DateTimeOffset? LaxSince { get; init; }

    // Set at the word of another site's page, and not used by its own site since.
    internal bool IsForeign { get; init; }
}
