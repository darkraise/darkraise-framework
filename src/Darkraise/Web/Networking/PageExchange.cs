namespace Darkraise.Web.Networking;

/// <summary>
/// The time limits and the cancellation of one request, from its first step to the end of the last answer's body. The
/// transport is given one token, and this says afterwards what ended it.
/// </summary>
internal sealed class PageExchange : IDisposable
{
    // For a free connection to a server that gets no more of them, which other requests of the page may hold for long.
    private static readonly TimeSpan QueueTimeout = TimeSpan.FromMinutes(5);

    private readonly Lock _gate = new();
    private readonly TimeSpan _answerTimeout;
    private readonly TimeSpan _idleTimeout;
    private readonly TimeProvider _time;

    private readonly TimeSpan _partTimeout;

    // Null where the body may take as long as it likes.
    private TimeSpan? _bodyTimeout;
    private long? _bodyStart;
    private readonly CancellationToken _caller;
    private readonly CancellationToken _network;

    // Not disposed: a late callback may still cancel it, and stopped it holds nothing.
    private readonly CancellationTokenSource _end;
    private readonly CancellationTokenRegistration _byCaller;
    private readonly CancellationTokenRegistration _byNetwork;
    private bool _isSending;
    private bool _isEnded;

    public PageExchange(
        PageNetworkOptions options,
        TimeProvider time,
        NetworkRequest request,
        CancellationToken caller,
        CancellationToken network
    )
    {
        // A script may hold a request open until its server has something to say.
        bool isScripts = request.Destination == NetworkDestination.Fetch;
        _answerTimeout = isScripts ? options.FetchTimeout : options.AnswerTimeout;
        _idleTimeout = isScripts ? options.FetchTimeout : options.IdleTimeout;
        _partTimeout = options.PartTimeout;
        _bodyTimeout = isScripts || request.Destination == NetworkDestination.Document ? null : _partTimeout;
        _time = time;
        Site =
            request.Destination != NetworkDestination.Document && request.Initiator is { } page
                ? WebSite.Of(page.TopLevel)
                : null;
        (_caller, _network) = (caller, network);
        _end = new CancellationTokenSource(Timeout.InfiniteTimeSpan, time);
        _byCaller = caller.UnsafeRegister(static end => ((PageExchange)end!).Stop(), this);
        _byNetwork = network.UnsafeRegister(static end => ((PageExchange)end!).Stop(), this);
    }

    public CancellationToken Token => _end.Token;

    /// <summary>Gets the site in the window whose page asks for a part of itself; null for the user and for a page itself.</summary>
    public string? Site { get; }

    /// <summary>Gets how often the network had been cleared when the request came.</summary>
    public int Clears { get; init; }

    /// <summary>Gets or sets whether the body of the last answer ends this, and no longer the request.</summary>
    public bool BelongsToBody { get; set; }

    public bool IsTimedOut
    {
        get
        {
            lock (_gate)
                return _end.IsCancellationRequested && !_isEnded;
        }
    }

    // A step waits for its connection.
    public void Queue()
    {
        lock (_gate)
        {
            _isSending = true;
            _end.CancelAfter(QueueTimeout);
        }
    }

    // Something of the request went out. A body goes on being sent after an early answer, which has other limits.
    public void Sent()
    {
        lock (_gate)
            if (_isSending)
                _end.CancelAfter(_answerTimeout);
    }

    public void Answered()
    {
        lock (_gate)
        {
            _isSending = false;
            _end.CancelAfter(Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Says between two reads whether the body is a page, which has to be whole in time, or a file to save.</summary>
    public void LimitBody(bool isPage) => _bodyTimeout = isPage ? _partTimeout : null;

    public void StartRead()
    {
        TimeSpan limit = _idleTimeout;
        if (_bodyTimeout is { } whole)
        {
            TimeSpan left = whole - _time.GetElapsedTime(_bodyStart ??= _time.GetTimestamp());
            if (left <= TimeSpan.Zero)
            {
                // Bytes that are there already would be given before a timer ends the read.
                _end.Cancel();
                return;
            }
            limit = left < limit ? left : limit;
        }
        _end.CancelAfter(limit);
    }

    public void EndRead() => _end.CancelAfter(Timeout.InfiniteTimeSpan);

    // On a thread of the pool: whoever cancels may be a window's thread, and what follows is not its work.
    public void Stop()
    {
        lock (_gate)
            _isEnded = true;
        _ = _end.CancelAsync();
    }

    public void ThrowIfCancelled()
    {
        _caller.ThrowIfCancellationRequested();
        _network.ThrowIfCancellationRequested();
    }

    public void Dispose()
    {
        _byCaller.Dispose();
        _byNetwork.Dispose();
        Answered();
    }
}
