namespace Darkraise.Web.Networking;

// What the network keeps between requests: the cookies and the answers.
public sealed partial class HttpPageNetwork
{
    private readonly CookieJar _cookies;
    private readonly AnswerCache _cache;

    // Held while an answer's headers are taken, so that none of them comes in after the network was cleared.
    private readonly Lock _clearing = new();
    private int _clears;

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
    /// Gets the hosts that asked for https alone (<c>Strict-Transport-Security</c>), for the host to save: until their word ends
    /// they are never asked over http. They tell which sites the user has opened, so they are kept as the cookies are.
    /// </summary>
    /// <returns>Those whose word has not ended.</returns>
    public IReadOnlyList<StrictHost> ExportStrictHosts() => _strictHosts.Export();

    /// <summary>
    /// Puts saved hosts back, the last 2,000 of them. One that no server could have made so, or that has ended, is left out
    /// without a word, because the file they come from may be damaged.
    /// </summary>
    /// <param name="hosts">The hosts.</param>
    /// <exception cref="ArgumentNullException"><paramref name="hosts"/> is null.</exception>
    public void ImportStrictHosts(IEnumerable<StrictHost> hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        _strictHosts.Import(hosts);
    }

    /// <summary>
    /// Forgets every cookie, every kept answer, every host that asked for https alone and every origin that
    /// <see cref="AllowLocalNetwork"/> was given, as when the user clears the browsing data. A request that is under way
    /// ends as it would; nothing of its answer is kept.
    /// </summary>
    public void Clear()
    {
        lock (_clearing)
        {
            _clears++;
            _cookies.Clear();
            _strictHosts.Clear();
        }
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
        lock (_clearing)
        {
            if (exchange.Clears != _clears)
                return answer;
            if (step.UsesCookies)
                // One answer sets no more than its site may have, however many it sends.
                foreach (string cookie in answer.Cookies.Take(_options.MaxCookiesPerSite))
                    _cookies.Take(step.Text, cookie, relation);
            // The page in the window alone, where the standard has every answer: its parts could name so many hosts that those
            // which matter are forgotten, or write a number that knows the user again into which of them they name.
            if (
                step.Address.Scheme == "https"
                && step.Request.Destination == NetworkDestination.Document
                && answer.Values("Strict-Transport-Security").FirstOrDefault() is { } strict
            )
                _strictHosts.Take(step.Host, strict);
        }
        return answer;
    }
}
