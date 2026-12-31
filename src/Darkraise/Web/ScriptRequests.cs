using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>
/// The requests of a page's scripts: how many run at once and wait, how much their answers hold, how long they take. They
/// end with the page, except for those that a script sent to outlive it. Used on the owner thread.
/// </summary>
internal sealed class ScriptRequests(
    IPageNetwork network,
    IWebHost host,
    WebLimits limits,
    Action<ScriptExchange> queue,
    Action<PageIssueKind, string> report,
    OutlivingRequests outliving,
    CancellationToken page
)
{
    internal const int MaxWaiting = 4096;

    private readonly List<ScriptExchange> _running = [];
    private readonly LinkedList<ScriptExchange> _waiting = new();
    private long _heldBytes;

    public TimeSpan TimeLimit => limits.ScriptRequestTimeout;

    /// <summary>What one that outlives its page has left when the page is gone or its scripts were stopped.</summary>
    public TimeSpan LastTime => limits.LastRequestTimeout;

    public int MaxBodyBytes => limits.MaxResourceBytes;

    /// <summary>The bytes of answers that no script has yet, and of the bodies that are to be sent.</summary>
    public long HeldBytes =>
        Interlocked.Read(ref _heldBytes)
        + _running.Concat(_waiting).Sum(static exchange => (long)(exchange.Request.Body?.Length ?? 0));

    /// <summary>When a request's time is over, on the page's clock.</summary>
    public TimeSpan? Due
    {
        get
        {
            TimeSpan? due = null;
            foreach (ScriptExchange exchange in _running.Concat(_waiting))
                if (exchange.Due is { } at && !(due <= at))
                    due = at;
            return due;
        }
    }

    /// <summary>Gets who still waits for something of a request: the heap walk goes through them.</summary>
    public IEnumerable<IScriptExchangeClient> Waiting =>
        _running.Concat(_waiting).Select(static exchange => exchange.Waiting).OfType<IScriptExchangeClient>();

    /// <summary>Whether a body of so many bytes may be sent by a request that outlives the page.</summary>
    public bool MayOutlive(long bytes) => outliving.HasRoomFor(bytes);

    /// <summary>
    /// Sends a request once it is its turn. Null, with the report told, when too many wait.
    /// </summary>
    /// <param name="make">Makes the request, whose sent bytes the exchange may count.</param>
    /// <param name="client">Who is told of what comes.</param>
    /// <param name="timeout">How long it may take; null for as long as any.</param>
    /// <param name="tellsProgress">Whether the client is told how much is sent and has arrived.</param>
    /// <param name="outlivesPage">Whether it goes on when the page is gone.</param>
    public ScriptExchange? Send(
        Func<ScriptExchange, NetworkRequest> make,
        IScriptExchangeClient client,
        TimeSpan? timeout = null,
        bool tellsProgress = false,
        bool outlivesPage = false
    )
    {
        if (_waiting.Count >= MaxWaiting)
        {
            report(PageIssueKind.Limit, $"The scripts ask for more than {MaxWaiting} things at once: the rest is refused.");
            return null;
        }
        var exchange = new ScriptExchange(this, client, host.Now, outlivesPage, page)
        {
            TellsProgress = tellsProgress,
            TimesOutAt = timeout is { } time ? host.Now + time : null,
        };
        NetworkRequest request = exchange.Request = make(exchange);
        if (outlivesPage)
            outliving.Take(request.Body?.Length ?? 0);
        // One that is to outlive the page does not wait for the others, which may take longer than the page is there.
        if (outlivesPage || _running.Count < limits.MaxScriptRequests)
            Start(exchange);
        else
            _waiting.AddLast(exchange);
        return exchange;
    }

    /// <summary>Tells the requests what time it is.</summary>
    public void CheckTimes()
    {
        TimeSpan now = host.Now;
        foreach (ScriptExchange exchange in _running.Concat(_waiting).Where(exchange => exchange.Due <= now).ToArray())
            exchange.CheckTime(now);
    }

    /// <summary>The loading was stopped: the requests fail, but for those that outlive the page.</summary>
    public void StopAll()
    {
        // Those that wait come first, so that none of them begins in the place of another.
        foreach (ScriptExchange exchange in _waiting.Concat(_running).Where(static exchange => !exchange.OutlivesPage).ToArray())
            exchange.Stop();
    }

    /// <summary>The page's scripts were stopped: nobody hears of the requests any more.</summary>
    public void CancelAll()
    {
        foreach (ScriptExchange exchange in _waiting.Concat(_running).ToArray())
            if (exchange.OutlivesPage)
                exchange.EndSoon();
            else
                exchange.Cancel();
    }

    internal void Forget(ScriptExchange exchange)
    {
        if (!_running.Remove(exchange))
            _waiting.Remove(exchange);
        while (_running.Count < limits.MaxScriptRequests && _waiting.First is { } next && !page.IsCancellationRequested)
        {
            _waiting.RemoveFirst();
            Start(next.Value);
        }
    }

    internal void Failed(ScriptExchange exchange) =>
        report(
            exchange.Failure == NetworkFailure.RefusedLocalNetwork ? PageIssueKind.LocalNetwork : PageIssueKind.Network,
            Refusal(WebAddress.Parse(exchange.Request.Address, null)!, exchange.Reason)
        );

    // Any thread.
    internal void Post(ScriptExchange exchange) => host.Post(() => queue(exchange));

    internal void RunBackground(Action work) => host.RunBackground(work);

    // Any thread.
    internal void HasEnded(ScriptExchange exchange)
    {
        if (exchange.OutlivesPage)
            outliving.Give(exchange.Request.Body?.Length ?? 0);
    }

    // Any thread. False when the answers hold more than a page's scripts may.
    internal bool Hold(long bytes) => Interlocked.Add(ref _heldBytes, bytes) <= limits.Scripts.MaxLiveBytes || bytes <= 0;

    private void Start(ScriptExchange exchange)
    {
        _running.Add(exchange);
        host.RunBackground(() => _ = exchange.RunAsync(network));
    }

    /// <summary>What the report says of a request that came to nothing, without what is secret in its address.</summary>
    internal static string Refusal(WebAddress address, string? reason) =>
        $"A script's request to {Shown(address)} failed: {reason}";

    // Without the user, the query and the fragment; the content of an address that is none of a server is no name either.
    private static string Shown(WebAddress address) =>
        address.Scheme is "http" or "https"
            ? WebReference.Shown(address.Origin + address.Path + (address.Query is null ? "" : "?…"))
            : address.Scheme + ":…";
}
