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
    private readonly PageNetworkOptions _options;
    private readonly CancellationToken _caller;
    private readonly CancellationToken _network;

    // Not disposed: a late callback may still cancel it, and stopped it holds nothing.
    private readonly CancellationTokenSource _end;
    private readonly CancellationTokenRegistration _byCaller;
    private readonly CancellationTokenRegistration _byNetwork;
    private bool _isSending;
    private bool _isEnded;

    public PageExchange(PageNetworkOptions options, TimeProvider time, CancellationToken caller, CancellationToken network)
    {
        _options = options;
        (_caller, _network) = (caller, network);
        _end = new CancellationTokenSource(Timeout.InfiniteTimeSpan, time);
        _byCaller = caller.UnsafeRegister(static end => ((PageExchange)end!).Stop(), this);
        _byNetwork = network.UnsafeRegister(static end => ((PageExchange)end!).Stop(), this);
    }

    public CancellationToken Token => _end.Token;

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
                _end.CancelAfter(_options.AnswerTimeout);
    }

    public void Answered()
    {
        lock (_gate)
        {
            _isSending = false;
            _end.CancelAfter(Timeout.InfiniteTimeSpan);
        }
    }

    public void StartRead() => _end.CancelAfter(_options.IdleTimeout);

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
