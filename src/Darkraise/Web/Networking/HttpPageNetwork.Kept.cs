namespace Darkraise.Web.Networking;

// What the network keeps between requests: the cookies and the answers.
public sealed partial class HttpPageNetwork
{
    private readonly CookieJar _cookies;
    private readonly AnswerCache _cache;

    /// <inheritdoc/>
    public string GetScriptCookies(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return _cookies.GetScriptCookies(address);
    }

    /// <inheritdoc/>
    public void SetScriptCookie(string address, string cookie)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(cookie);
        _cookies.SetScriptCookie(address, cookie);
    }

    /// <summary>
    /// Gets the cookies that outlive the session, for the host to save. They sign the user in to servers, so they are kept as
    /// safely as passwords are.
    /// </summary>
    /// <returns>Those with an expiry that has not come.</returns>
    public IReadOnlyList<WebCookie> ExportCookies() => _cookies.Export();

    /// <summary>
    /// Puts saved cookies back. One that no server could have set, that has ended or has no expiry is left out without a word,
    /// because the file they come from may be damaged.
    /// </summary>
    /// <param name="cookies">The cookies.</param>
    /// <exception cref="ArgumentNullException"><paramref name="cookies"/> is null.</exception>
    public void ImportCookies(IEnumerable<WebCookie> cookies)
    {
        ArgumentNullException.ThrowIfNull(cookies);
        _cookies.Import(cookies);
    }

    /// <summary>
    /// Forgets every cookie, every kept answer and every origin that <see cref="AllowLocalNetwork"/> was given, as when the user
    /// clears the browsing data. A request that is under way ends as it would; its answer is not kept.
    /// </summary>
    public void Clear()
    {
        _cookies.Clear();
        _cache.Clear();
        _allowed.Clear();
    }

    /// <summary>Gets the answer of one step, a kept one where it holds.</summary>
    private async Task<NetworkResponse> AnswerAsync(PageStep step, PageExchange exchange)
    {
        CookieRelation relation = CookieJar.RelationOf(step.Request, step.Origin, step.Method);
        List<NetworkHeader> headers = _headers.For(step);
        if (step.Request.UsesCookies && _cookies.HeaderFor(step.Text, relation) is { } cookies)
            headers.Add(new NetworkHeader("Cookie", cookies));
        if (step.Method != "GET")
        {
            StepAnswer done = await AskAsync(step, headers, relation, exchange).ConfigureAwait(false);
            _cache.Invalidate(step.Method, step.Text, done.Status, done.Headers);
            return Open(step, done, exchange);
        }
        var request = new CacheRequest(AnswerCache.PartitionOf(step.Request, step.Text), step.Text, headers);
        CacheHit? hit = _cache.Find(request, step.Request.CacheMode);
        // To another page than the one it was kept for the answer may be out of reach.
        if (hit is { Answer.IsLocalNetwork: true } && !MayReachLocalNetwork(step))
            hit = null;
        if (hit is { NeedsCheck: false } kept)
            return kept.Answer.Open(step.Address.ToString(), step.HasLeftOrigin);
        List<NetworkHeader> sent = [.. headers, .. hit?.Answer.Conditions ?? [], .. PageRequestHeaders.ForCaches(step.Request)];
        CacheMoment asked = _cache.Begin(step.Text);
        StepAnswer answer = await AskAsync(step, sent, relation, exchange).ConfigureAwait(false);
        if (answer.Status != 304)
            return _cache.Keep(request, Open(step, answer, exchange), asked);
        if (hit is not { } old)
            return Open(step, answer, exchange);
        answer.Dispose();
        return _cache.Refresh(request, old.Answer, answer.Headers, asked).Open(step.Address.ToString(), step.HasLeftOrigin);
    }

    private async Task<StepAnswer> AskAsync(
        PageStep step,
        List<NetworkHeader> headers,
        CookieRelation relation,
        PageExchange exchange
    )
    {
        StepAnswer answer = await SendAsync(step, headers, exchange).ConfigureAwait(false);
        if (step.Request.UsesCookies)
            // One answer sets no more than its site may have, however many it sends.
            foreach (string cookie in answer.Cookies.Take(_options.MaxCookiesPerSite))
                _cookies.Take(step.Text, cookie, relation);
        // The page in the window alone: its parts could name so many hosts that those which matter are forgotten.
        if (
            step.Address.Scheme == "https"
            && step.Request.Destination == NetworkDestination.Document
            && answer.Values("Strict-Transport-Security").FirstOrDefault() is { } strict
        )
            _strictHosts.Take(step.Host, strict);
        return answer;
    }
}
