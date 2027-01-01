namespace Darkraise.Web.Networking;

/// <summary>
/// What a page reaches web servers through. A page has none unless its host gives it one, and then reads local files and
/// <c>data:</c> URIs only. The network keeps the cookies and the cache, and applies the rules that hold for each step of a
/// request, redirects included: certificates, http parts of an https page, the local network and the refused ports and
/// schemes. Every member may be called from any thread.
/// </summary>
public interface IPageNetwork
{
    /// <summary>
    /// Gets what the servers are told as <c>User-Agent</c>, which a page's scripts read as <c>navigator.userAgent</c>.
    /// </summary>
    string UserAgent => PageNetworkOptions.DefaultUserAgent;

    /// <summary>
    /// Sends a request, follows its redirects and gives the answer once its headers are there. An answer the server gives,
    /// whatever its status, is no failure.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Ends the request, also while the body is read.</param>
    /// <returns>The answer, or why there is none; the caller disposes it. The task fails only by being cancelled.</returns>
    Task<NetworkResponse> SendAsync(NetworkRequest request, CancellationToken cancellationToken = default);

    /// <summary>Gets the cookies a script of a page may read, as <c>document.cookie</c> gives them.</summary>
    /// <param name="address">The page's address.</param>
    /// <param name="page">Who the page is: a frame of another site reads the cookies with <c>SameSite=None</c> alone.</param>
    /// <returns>The pairs with <c>"; "</c> between them, without those that are <c>HttpOnly</c>; empty when there are none.</returns>
    string GetScriptCookies(string address, NetworkInitiator page);

    /// <summary>
    /// Sets a cookie as an assignment to <c>document.cookie</c> does; one the page may not set is dropped without a word, as
    /// in a browser.
    /// </summary>
    /// <param name="address">The page's address.</param>
    /// <param name="page">Who the page is: a frame of another site sets cookies with <c>SameSite=None</c> alone.</param>
    /// <param name="cookie">The cookie and its attributes, in the form of a <c>Set-Cookie</c> header.</param>
    void SetScriptCookie(string address, NetworkInitiator page, string cookie);
}
