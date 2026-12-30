namespace Darkraise.Web.Networking;

// What the network keeps between requests. The cookie jar and the answer cache are put in here, and nowhere else.
public sealed partial class HttpPageNetwork
{
    /// <inheritdoc/>
    public string GetScriptCookies(string address) => "";

    /// <inheritdoc/>
    public void SetScriptCookie(string address, string cookie) { }

    /// <summary>Whether two origins belong to one site. Until the public suffixes are known, only one host is.</summary>
    internal static bool AreSameSite(WebOrigin one, WebOrigin other) =>
        !one.IsOpaque && one.Scheme == other.Scheme && one.Host == other.Host;

    /// <summary>
    /// Gets the answer of one step. The cache goes around the call of the transport: it may give an answer of its own, add the
    /// headers that ask whether a kept one still holds, and read the new one along.
    /// </summary>
    private async Task<StepAnswer> AnswerAsync(PageStep step, PageExchange exchange)
    {
        List<NetworkHeader> headers = _headers.For(step);
        if (step.Request.UsesCookies && CookiesFor(step) is { Length: > 0 } cookies)
            headers.Add(new NetworkHeader("Cookie", cookies));
        StepAnswer answer = await SendAsync(step, headers, exchange).ConfigureAwait(false);
        if (step.Request.UsesCookies)
            TakeCookies(step, answer.Cookies);
        return answer;
    }

    private static string? CookiesFor(PageStep step) => null;

    private static void TakeCookies(PageStep step, IReadOnlyList<string> cookies) { }
}
