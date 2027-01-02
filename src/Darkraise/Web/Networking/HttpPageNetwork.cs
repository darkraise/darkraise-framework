using System.Collections.Concurrent;
using Darkraise.Web.Bindings;

namespace Darkraise.Web.Networking;

/// <summary>
/// Reaches web servers over HTTP/1.1 and HTTP/2, for the pages of one browser. Give it as a page's network only where pages
/// of the internet are to be read: without one, a page reads local files alone.
/// </summary>
/// <remarks>
/// Every step of a request is checked, redirects included: only http and https are opened, no port of another protocol, no
/// http part of an https page, and no server of the local network unless the request may go there. A certificate that the
/// system does not trust ends the request, and nothing gets past it. Cookies, answers and the hosts that want https alone
/// are kept in memory; a host program saves the first with <see cref="ExportCookies"/> and the last with
/// <see cref="ExportStrictHosts"/>. Disposing the network ends its requests as if they were cancelled.
/// </remarks>
public sealed partial class HttpPageNetwork : IPageNetwork, IDisposable
{
    private readonly PageNetworkOptions _options;
    private readonly PageNetworkSeams _seams;
    private readonly PageRequestHeaders _headers;
    private readonly ConcurrentDictionary<WebOrigin, bool> _allowed = new();
    private readonly StrictHosts _strictHosts;

    // Cancelled and never disposed: requests look at it until they have ended.
    private readonly CancellationTokenSource _ended = new();

    /// <inheritdoc/>
    public string UserAgent => _options.UserAgent;

    /// <summary>Creates a network.</summary>
    /// <param name="options">Its settings, read now; null for the defaults.</param>
    /// <exception cref="ArgumentException">A setting is not usable.</exception>
    public HttpPageNetwork(PageNetworkOptions? options = null)
        : this(options ?? new PageNetworkOptions(), new PageNetworkSeams()) { }

    internal HttpPageNetwork(PageNetworkOptions options, PageNetworkSeams seams)
    {
        options.Validate();
        _options = options.Copy();
        _seams = seams;
        _headers = new PageRequestHeaders(_options);
        _dialer = new PageDialer(seams, _options.ConnectTimeout);
        _connections = new PageConnections(seams.Time, MaxConnections);
        _strictHosts = new StrictHosts(seams.Time);
        _cookies = new CookieJar(seams.Time, _options.MaxCookiesPerSite, _options.MaxCookies);
        _cache = new AnswerCache(
            seams.Time,
            _options.MaxCacheBytes,
            (int)Math.Min(_options.MaxCacheBytes, _options.MaxCachedAnswerBytes),
            _options.MaxHeaderKiB * 1024
        );
        _agreements = new AgreementCache(seams.Time);
        _revoked = new RevocationLists(ReadListAsync, seams.Time);
        _checksRevocation = _options.ChecksRevocation;
        _internet = Opened(NetworkSide.Internet);
        _localNetwork = Opened(NetworkSide.LocalNetwork);

        HttpMessageInvoker Opened(NetworkSide side) => seams.Transport is { } transport ? new(transport()) : CreateClient(side);
    }

    /// <summary>
    /// Gets or sets whether servers are asked not to track the user, from the next request; at first what
    /// <see cref="PageNetworkOptions.SendsDoNotTrack"/> says.
    /// </summary>
    public bool SendsDoNotTrack
    {
        get => _headers.SendsDoNotTrack;
        set => _headers.SendsDoNotTrack = value;
    }

    /// <summary>
    /// Lets the pages of an origin reach this computer and the local network, for as long as this network lives or until
    /// <see cref="Clear"/>. Only the user gives this permission.
    /// </summary>
    /// <param name="origin">The origin of the pages that ask.</param>
    /// <exception cref="ArgumentNullException"><paramref name="origin"/> is null.</exception>
    public void AllowLocalNetwork(WebOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        _allowed[origin] = true;
    }

    /// <inheritdoc/>
    public Task<NetworkResponse> SendAsync(NetworkRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        // The system may take its time to say which proxy it uses, and the caller is often a window's thread.
        return _ended.IsCancellationRequested
            ? Task.FromCanceled<NetworkResponse>(_ended.Token)
            : Task.Run(() => FollowAsync(request, cancellationToken), cancellationToken);
    }

    /// <summary>Ends every request and closes the connections.</summary>
    public void Dispose()
    {
        if (_ended.IsCancellationRequested)
            return;
        _ended.Cancel();
        _internet.Dispose();
        _localNetwork.Dispose();
        DisposeProxies();
    }

    internal static bool IsForbiddenMethod(string method) => method.ToUpperInvariant() is "CONNECT" or "TRACE" or "TRACK";

    private async Task<NetworkResponse> FollowAsync(NetworkRequest request, CancellationToken cancellationToken)
    {
        if (!PageRequestHeaders.IsToken(request.Method) || IsForbiddenMethod(request.Method))
            return NetworkResponse.Failed(request.Address, NetworkFailure.RefusedAddress, "A page may not ask with this method.");
        if (WebAddress.Parse(request.Address, null) is not { } address)
            return NetworkResponse.Failed(request.Address, NetworkFailure.RefusedAddress, "The address is not a valid one.");
        PageStep step = PageStep.First(request, Secured(request, address));
        var exchange = new PageExchange(_options, _seams.Time, request, cancellationToken, _ended.Token)
        {
            Clears = Volatile.Read(ref _clears),
        };
        try
        {
            while (true)
            {
                if (step.Refusal() is { } refusal)
                    throw refusal;
                await AskFirstAsync(step, exchange).ConfigureAwait(false);
                NetworkResponse answer = await AnswerAsync(step, exchange).ConfigureAwait(false);
                if (FaultOf(step, answer) is { } fault)
                {
                    answer.Dispose();
                    throw fault;
                }
                string[] locations = LocationsOf(answer.Status, answer.Headers);
                if (request.Redirect == NetworkRedirect.Manual && IsRedirect(answer.Status))
                {
                    answer.Dispose();
                    return Unfollowed(step, answer);
                }
                if (locations.Length == 0)
                    return ForPage(step, answer);
                // The cache takes an answer once its body, which is empty here, was read to its end.
                await answer.ReadAsync(1, cancellationToken: cancellationToken).ConfigureAwait(false);
                answer.Dispose();
                if (step.Redirects == _options.MaxRedirects)
                    throw new PageNetworkException(
                        NetworkFailure.TooManyRedirects,
                        $"{PageFault.Named(step.Host)} sends the request from one address to the next without an end."
                    );
                // Of two different ones none is followed: whoever can add a header to an answer could choose.
                if (locations.Length > 1 || WebAddress.Parse(locations[0], step.Address) is not { } location)
                    throw new PageNetworkException(
                        NetworkFailure.BadAnswer,
                        $"{PageFault.Named(step.Host)} sends the request on to an address that is not valid."
                    );
                WebAddress named = Secured(request, location);
                PageStep next = step.Redirected(
                    answer.Status,
                    request.Upgraded?.Invoke(named) ?? named,
                    NetworkReferrerPolicies.OfHeaders(ValuesOf(answer.Headers, "Referrer-Policy")),
                    (answer.IsLocalNetwork, answer.MayBeLocal)
                );
                // A name and a password in an address would reach a server that nobody asked for its word about them.
                if (
                    location is not { Username: "", Password: "" }
                    && (step.Type == NetworkResponseType.Cors || next.Type == NetworkResponseType.Cors)
                )
                    throw new PageNetworkException(
                        NetworkFailure.RefusedCrossOrigin,
                        $"{PageFault.Named(step.Host)} sends the request on to an address with a user name."
                    );
                if (request.MayRedirectTo?.Invoke(PageStep.WithoutUser(named).ToString()) == false)
                    throw new PageNetworkException(
                        NetworkFailure.RefusedRedirect,
                        $"{PageFault.Named(step.Host)} sends the request on to an address that the page does not allow."
                    );
                step = next;
            }
        }
        catch (PageNetworkException fault)
        {
            return NetworkResponse.Failed(step.Address.ToString(), fault.Failure, fault.Message);
        }
        finally
        {
            if (!exchange.BelongsToBody)
                exchange.Dispose();
        }
    }

    // Asked for over https in place of http: what a server that wants https alone has, and, as browsers do, the images of a secure
    // page, of which old pages have many. Another part of a secure page is refused whatever its server wants, as in the Fetch
    // standard: what loads would tell the page which sites the user has been to.
    private WebAddress Secured(NetworkRequest request, WebAddress address) =>
        address is { Scheme: "http", Hostname: { Length: > 0 } host }
        && !request.StaysOnHttp
        && !LocalNetwork.IsTrustworthy(address)
        && (
            request.Destination == NetworkDestination.Image && IsImageSecured(request.Initiator, host)
            || (request.Destination == NetworkDestination.Document || !PageStep.IsSecurePage(request.Initiator))
                && _strictHosts.Contains(host)
        )
            ? address.With("protocol", "https") ?? address
            : address;

    private static bool IsImageSecured(NetworkInitiator? page, string host) =>
        PageStep.IsSecurePage(page) && !PublicSuffixes.IsNumber(host);

    /// <summary>Gets the address that the image of a page is asked for at.</summary>
    internal static WebAddress ImageAddressOf(NetworkInitiator page, WebAddress address) =>
        address is { Scheme: "http", Hostname: { Length: > 0 } host }
        && !LocalNetwork.IsTrustworthy(address)
        && IsImageSecured(page, host)
            ? address.With("protocol", "https") ?? address
            : address;

    // Empty for an answer that is no redirect, or one that does not say where to.
    private static string[] LocationsOf(int status, IReadOnlyList<NetworkHeader> headers) =>
        IsRedirect(status)
            ? [.. ValuesOf(headers, "Location").Where(static value => value.Length > 0).Distinct(StringComparer.Ordinal)]
            : [];

    private static bool IsRedirect(int status) => status is 301 or 302 or 303 or 307 or 308;

    private static IEnumerable<string> ValuesOf(IReadOnlyList<NetworkHeader> headers, string name) =>
        headers
            .Where(header => header.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            .Select(static header => header.Value);

    private static NetworkResponse Open(PageStep step, StepAnswer answer, PageExchange exchange)
    {
        // Nobody sees the body of a redirect, and a slow one would hold the request up.
        bool isRedirect = LocationsOf(answer.Status, answer.Headers).Length > 0;
        if (isRedirect)
            answer.Dispose();
        else
            exchange.BelongsToBody = true;
        (string? type, string? charset) = PageMediaType.Parse(string.Join(", ", answer.Values("Content-Type")));
        return new NetworkResponse(
            step.Address.ToString(),
            answer.Status,
            isRedirect ? Stream.Null : new AnswerBody(answer.Content, answer, exchange, step.Host)
        )
        {
            StatusText = answer.StatusText,
            Headers = answer.Headers,
            MediaType = type,
            Charset = charset,
            Length = isRedirect ? 0 : answer.Length,
            Method = step.Method,
            IsLocalNetwork = answer.IsLocalNetwork,
            MayBeLocal = answer.MayBeLocal,
            HasLeftOrigin = step.HasLeftOrigin,
            LimitBody = isRedirect ? null : exchange.LimitBody,
        };
    }
}
