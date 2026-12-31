namespace Darkraise.Web.Networking;

// What the network keeps between requests: the cookies and the answers.
public sealed partial class HttpPageNetwork
{
    private readonly CookieJar _cookies;
    private readonly AnswerCache _cache;

    /// <inheritdoc/>
    public string GetScriptCookies(string address, NetworkInitiator page)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(page);
        return _cookies.GetScriptCookies(address, page);
    }

    /// <inheritdoc/>
    public void SetScriptCookie(string address, NetworkInitiator page, string cookie)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(cookie);
        _cookies.SetScriptCookie(address, page, cookie);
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
        _agreements.Clear();
        _allowed.Clear();
    }

    /// <summary>Gets the answer of one step, a kept one where it holds.</summary>
    private async Task<NetworkResponse> AnswerAsync(PageStep step, PageExchange exchange)
    {
        CookieRelation relation = CookieJar.RelationOf(step.Request, step.Origin, step.Method);
        List<NetworkHeader> headers = _headers.For(step);
        if (step.UsesCookies && _cookies.HeaderFor(step.Text, relation) is { } cookies)
            headers.Add(new NetworkHeader("Cookie", cookies));
        NetworkCacheMode mode = step.Request.CacheMode;
        if (step.Method != "GET" && mode == NetworkCacheMode.OnlyKept)
            throw NotKept();
        if (step.Method != "GET")
        {
            StepAnswer done = await AskAsync(step, headers, relation, exchange).ConfigureAwait(false);
            _cache.Invalidate(step.Method, step.Text, done.Status, done.Headers);
            return Open(step, done, exchange);
        }
        var request = new CacheRequest(AnswerCache.PartitionOf(step.Request, step.Text, step.UsesCookies), step.Text, headers);
        CacheHit? hit = _cache.Find(request, mode);
        // To another page than the one it was kept for the answer may be out of reach.
        if (hit is { Answer.IsLocalNetwork: true } && !MayReachLocalNetwork(step))
            hit = null;
        // It may have been kept for a request that did not ask whether the page may read it.
        if (mode != NetworkCacheMode.OnlyKept && hit is { } found && !MayRead(step, found.Answer.Headers))
            hit = null;
        if (hit is null && mode == NetworkCacheMode.OnlyKept)
            throw NotKept();
        if (hit is { NeedsCheck: false } kept)
            return kept.Answer.Open(step.Address.ToString(), step.HasLeftOrigin);
        List<NetworkHeader> sent = [.. headers, .. hit?.Answer.Conditions ?? [], .. PageRequestHeaders.ForCaches(step.Request)];
        CacheMoment asked = _cache.Begin(step.Text);
        StepAnswer answer = await AskAsync(step, sent, relation, exchange).ConfigureAwait(false);
        if (mode == NetworkCacheMode.NoStore)
            return Open(step, answer, exchange);
        if (answer.Status != 304)
            return _cache.Keep(request, Open(step, answer, exchange), asked);
        if (hit is not { } old)
            return Open(step, answer, exchange);
        answer.Dispose();
        return _cache.Refresh(request, old.Answer, answer.Headers, asked).Open(step.Address.ToString(), step.HasLeftOrigin);
    }

    private static PageNetworkException NotKept() =>
        new(NetworkFailure.ConnectionFailed, "The page asked for an answer that was kept, and none is.");

    private async Task<StepAnswer> AskAsync(
        PageStep step,
        List<NetworkHeader> headers,
        CookieRelation relation,
        PageExchange exchange
    )
    {
        StepAnswer answer = await SendAsync(step, headers, exchange).ConfigureAwait(false);
        if (step.UsesCookies)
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
