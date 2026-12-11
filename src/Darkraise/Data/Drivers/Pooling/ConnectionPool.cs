using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using System.Globalization;
using Darkraise.Logging;

namespace Darkraise.Data.Drivers.Pooling;

// PoolName is host:port/database. Null times take the defaults of spec §3.4: idle lifetime 300 s, pruning every 10 s, a
// wait bounded by 15 s (the source's connect Timeout). Timeout.InfiniteTimeSpan turns pruning off, or lets a wait last
// until its token ends it.
[Experimental("DRDATA001")]
internal sealed record ConnectionPoolOptions(
    string PoolName,
    int MinimumSize = 0,
    int MaximumSize = 100,
    TimeSpan? IdleLifetime = null,
    TimeSpan? PruningInterval = null,
    TimeSpan? WaitTimeout = null,
    ISimpleLogger? Logger = null,
    TimeProvider? Time = null
);

// The one pool of a source (architecture §3.9, spec §3.4). Every count changes under one lock: _open counts the
// connections open or being opened, _inUse those rented or being opened, reset or closed for a renter. A slot freed
// while callers wait goes to the first of them, as a connection or as the right to open one, so waiters are served
// first come, first served and never wait on a free slot. Whoever removes a waiter from the queue completes it, so a
// hand-off and the waiter's timeout or token never both complete it: a connection handed over goes to the renter, and
// a waiter that expired first leaves the connection to the next waiter or the idle list.
[Experimental("DRDATA001")]
internal sealed class ConnectionPool<TConnection> : IAsyncDisposable
    where TConnection : class
{
    private readonly Lock _gate = new();
    private readonly PooledConnectionDriver<TConnection> _driver;
    private readonly string _name;
    private readonly int _minimum;
    private readonly int _maximum;
    private readonly TimeSpan _idleLifetime;
    private readonly TimeSpan _waitTimeout;
    private readonly ISimpleLogger? _logger;
    private readonly TimeProvider _time;

    // Oldest return first; a rent takes the newest, so pruning finds the connections idle longest at the front.
    private readonly List<(TConnection Connection, long ReturnedAt)> _idle = [];
    private readonly LinkedList<Waiter> _waiters = new();

    // The evictions, resets and closes started in the background; each removes itself when it completes.
    private readonly HashSet<Task> _background = [];
    private readonly ITimer _pruning;
    private readonly PoolMetrics _metrics;
    private int _open;
    private int _inUse;
    private bool _disposed;

    // Counts the ClearIdle calls: a connection whose reset began before the last one is closed when the reset ends.
    private long _clears;

    public ConnectionPool(ConnectionPoolOptions options, PooledConnectionDriver<TConnection> driver)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(driver);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaximumSize, 1, nameof(options.MaximumSize));
        ArgumentOutOfRangeException.ThrowIfNegative(options.MinimumSize, nameof(options.MinimumSize));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.MinimumSize, options.MaximumSize, nameof(options.MinimumSize));
        if (!string.Equals(driver.PoolName, options.PoolName, StringComparison.Ordinal))
        {
            throw new ArgumentException("The driver's pool name differs from the options' pool name.", nameof(driver));
        }

        TimeSpan pruning = PositiveOrInfinite(
            options.PruningInterval ?? TimeSpan.FromSeconds(10),
            nameof(options.PruningInterval)
        );
        _driver = driver;
        _name = options.PoolName;
        _minimum = options.MinimumSize;
        _maximum = options.MaximumSize;
        _idleLifetime = Positive(options.IdleLifetime ?? TimeSpan.FromSeconds(300), nameof(options.IdleLifetime));
        _waitTimeout = PositiveOrInfinite(options.WaitTimeout ?? TimeSpan.FromSeconds(15), nameof(options.WaitTimeout));
        _logger = options.Logger;
        _time = options.Time ?? TimeProvider.System;
        _metrics = new PoolMetrics(_name, Counts, () => Waiting);
        _pruning = _time.CreateTimer(static state => ((ConnectionPool<TConnection>)state!).Prune(), this, pruning, pruning);
    }

    internal Meter Meter => _metrics.Meter;

    internal int Open
    {
        get
        {
            lock (_gate)
            {
                return _open;
            }
        }
    }

    internal int InUse
    {
        get
        {
            lock (_gate)
            {
                return _inUse;
            }
        }
    }

    internal int Idle
    {
        get
        {
            lock (_gate)
            {
                return _idle.Count;
            }
        }
    }

    internal int Waiting
    {
        get
        {
            lock (_gate)
            {
                return _waiters.Count;
            }
        }
    }

    public async ValueTask<TConnection> RentAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long start = _time.GetTimestamp();
        TConnection connection = await AcquireAsync(cancellationToken).ConfigureAwait(false);
        _metrics.Waited(_time.GetElapsedTime(start));
        return connection;
    }

    // Takes back a rented connection: an idle one goes to the first waiter or the idle list, one that is not idle is
    // brought to idle by its driver or closed, and a broken one is closed (the idle rule).
    public void Return(TConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (_driver.IsBroken(connection, out string? reason))
        {
            Track(EvictAsync(connection, reason));
        }
        else if (!_driver.IsIdle(connection))
        {
            Track(BringToIdleAsync(connection));
        }
        else
        {
            _ = Release(connection);
        }
    }

    // Closes every idle connection, the minimum size notwithstanding, and returns how many; a connection being brought
    // to idle now is closed when that ends, and a rented one is untouched.
    internal int ClearIdle()
    {
        List<TConnection> idle;
        lock (_gate)
        {
            _clears++;
            idle = [.. _idle.Select(entry => entry.Connection)];
            _idle.Clear();
        }

        if (idle.Count > 0)
        {
            Track(CloseAllAsync(idle));
        }

        return idle.Count;
    }

    // Closes the idle connections, fails the waiters and waits for the background work started before it; rented
    // connections are closed as they come back, and that work is not waited for.
    public async ValueTask DisposeAsync()
    {
        List<(TConnection Connection, long ReturnedAt)> idle;
        List<Waiter> waiters;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            idle = [.. _idle];
            _idle.Clear();
            waiters = [.. _waiters];
            _waiters.Clear();
        }

        await _pruning.DisposeAsync().ConfigureAwait(false);
        foreach (Waiter waiter in waiters)
        {
            waiter.TrySetException(new ObjectDisposedException(nameof(ConnectionPool<TConnection>)));
        }

        foreach ((TConnection connection, _) in idle)
        {
            await CloseAsync(connection, rented: false).ConfigureAwait(false);
        }

        Task[] background;
        lock (_gate)
        {
            background = [.. _background];
        }

        await Task.WhenAll(background).ConfigureAwait(false);
        _metrics.Dispose();
    }

    private async ValueTask<TConnection> AcquireAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            TConnection? candidate = null;
            Waiter? waiter = null;
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _inUse++;
                if (_idle.Count > 0)
                {
                    candidate = _idle[^1].Connection;
                    _idle.RemoveAt(_idle.Count - 1);
                }
                else if (_open < _maximum)
                {
                    _open++;
                }
                else
                {
                    _inUse--;
                    waiter = new Waiter(this);
                    waiter.Node = _waiters.AddLast(waiter);
                }
            }

            if (candidate is not null)
            {
                // An idle connection is checked without a round trip before it is handed out (spec §3.4).
                if (!_driver.IsBroken(candidate, out string? reason))
                {
                    return candidate;
                }

                await EvictAsync(candidate, reason).ConfigureAwait(false);
                continue;
            }

            if (waiter is not null && await WaitAsync(waiter, cancellationToken).ConfigureAwait(false) is { } handed)
            {
                return handed;
            }

            return await OpenAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    // A null result is a slot handed over: the waiter opens the connection itself, under its own token.
    private async Task<TConnection?> WaitAsync(Waiter waiter, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(_waitTimeout, _time);
        using CancellationTokenRegistration timedOut = timeout.Token.UnsafeRegister(
            static state => ((Waiter)state!).Expire(cancellation: null),
            waiter
        );
        using CancellationTokenRegistration cancelled = cancellationToken.UnsafeRegister(
            static (state, token) => ((Waiter)state!).Expire(token),
            waiter
        );
        return await waiter.Task.ConfigureAwait(false);
    }

    private async ValueTask<TConnection> OpenAsync(CancellationToken cancellationToken)
    {
        TConnection connection;
        try
        {
            connection = await _driver.OpenAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            FreeSlot(rented: true);
            throw;
        }

        Log(LogLevel.Debug, $"Opened a pooled connection to {_name}.");
        return connection;
    }

    // Returns the close it starts once the pool is disposed, or once ClearIdle ran since clears was read, so a caller
    // can wait for it.
    private Task Release(TConnection connection, long? clears = null)
    {
        Waiter? waiter = null;
        lock (_gate)
        {
            if (!_disposed && (clears is null || clears == _clears))
            {
                if (_waiters.First is { } first)
                {
                    // The connection stays rented: it passes from the returning caller to the waiter.
                    _waiters.RemoveFirst();
                    waiter = first.Value;
                }
                else
                {
                    _inUse--;
                    _idle.Add((connection, _time.GetTimestamp()));
                    return Task.CompletedTask;
                }
            }
        }

        if (waiter is null)
        {
            return Track(CloseAsync(connection, rented: true));
        }

        waiter.TrySetResult(connection);
        return Task.CompletedTask;
    }

    // Runs unobserved, so every failure ends in an eviction that frees the slot.
    private async Task BringToIdleAsync(TConnection connection)
    {
        long clears;
        lock (_gate)
        {
            clears = _clears;
        }

        string? reason;
        try
        {
            bool idle = await _driver.ResetAsync(connection).ConfigureAwait(false);
            reason =
                !idle ? "it could not be brought to idle"
                : _driver.IsBroken(connection, out string? broken) ? broken
                : null;
        }
        catch (Exception e)
        {
            reason = $"bringing it to idle failed with {e.GetType().Name}";
        }

        if (reason is null)
        {
            await Release(connection, clears).ConfigureAwait(false);
        }
        else
        {
            await EvictAsync(connection, reason).ConfigureAwait(false);
        }
    }

    // Evicts a rented connection (one being handed out counts as rented).
    private async Task EvictAsync(TConnection connection, string reason)
    {
        Log(LogLevel.Information, $"Evicted a pooled connection to {_name}: {reason}.");
        await CloseAsync(connection, rented: true, logged: true).ConfigureAwait(false);
    }

    // Closes before the slot is freed, so no more than the maximum is ever open, even for a moment.
    private async Task CloseAsync(TConnection connection, bool rented, bool logged = false)
    {
        try
        {
            await _driver.CloseAsync(connection).ConfigureAwait(false);
        }
        // Closes run unobserved: a failure is logged by type and the slot is freed all the same.
        catch (Exception e)
        {
            Log(LogLevel.Warning, $"Closing a pooled connection to {_name} failed: {e.GetType().Name}.");
        }
        finally
        {
            FreeSlot(rented);
        }

        if (!logged)
        {
            Log(LogLevel.Debug, $"Closed a pooled connection to {_name}.");
        }
    }

    private void FreeSlot(bool rented)
    {
        Waiter? waiter = null;
        lock (_gate)
        {
            _open--;
            if (rented)
            {
                _inUse--;
            }

            if (!_disposed && _waiters.First is { } first)
            {
                _waiters.RemoveFirst();
                waiter = first.Value;
                _open++;
                _inUse++;
            }
        }

        waiter?.TrySetResult(null);
    }

    // Closes the connections idle for the idle lifetime, oldest first, down to the minimum size.
    private void Prune()
    {
        List<TConnection>? expired = null;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            long now = _time.GetTimestamp();
            int keep = _open;
            while (_idle.Count > 0 && keep > _minimum && _time.GetElapsedTime(_idle[0].ReturnedAt, now) >= _idleLifetime)
            {
                (expired ??= []).Add(_idle[0].Connection);
                _idle.RemoveAt(0);
                keep--;
            }
        }

        if (expired is not null)
        {
            Track(CloseAllAsync(expired));
        }
    }

    private async Task CloseAllAsync(List<TConnection> connections)
    {
        foreach (TConnection connection in connections)
        {
            await CloseAsync(connection, rented: false).ConfigureAwait(false);
        }
    }

    private Task Track(Task task)
    {
        if (task.IsCompleted)
        {
            return task;
        }

        lock (_gate)
        {
            _background.Add(task);
        }

        _ = task.ContinueWith(
            static (done, state) => ((ConnectionPool<TConnection>)state!).Untrack(done),
            this,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
        return task;
    }

    private void Untrack(Task task)
    {
        lock (_gate)
        {
            _background.Remove(task);
        }
    }

    private void Expire(Waiter waiter, CancellationToken? cancellation)
    {
        DatabaseTimeoutException? failure = null;
        lock (_gate)
        {
            if (waiter.Node?.List is null)
            {
                return;
            }

            if (cancellation is null)
            {
                failure = new DatabaseTimeoutException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The pool had no free connection within {_waitTimeout.TotalSeconds:0.###} s: {_name}, maximum size {_maximum}, {_inUse} in use, {_waiters.Count} waiting."
                    ),
                    isTransient: true,
                    outcomeUnknown: false
                );
            }

            _waiters.Remove(waiter.Node);
        }

        if (failure is null)
        {
            waiter.TrySetCanceled(cancellation!.Value);
            return;
        }

        _metrics.TimedOut();
        Log(LogLevel.Warning, failure.Message);
        waiter.TrySetException(failure);
    }

    private (int Idle, int Used) Counts()
    {
        lock (_gate)
        {
            return (_idle.Count, _inUse);
        }
    }

    private void Log(LogLevel level, string message)
    {
        if (_logger is { } logger && logger.IsEnabled(level))
        {
            logger.Log(level, message);
        }
    }

    private static TimeSpan Positive(TimeSpan value, string name)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero, name);
        return value;
    }

    private static TimeSpan PositiveOrInfinite(TimeSpan value, string name) =>
        value == Timeout.InfiniteTimeSpan ? value : Positive(value, name);

    private sealed class Waiter(ConnectionPool<TConnection> pool)
        : TaskCompletionSource<TConnection?>(TaskCreationOptions.RunContinuationsAsynchronously)
    {
        public LinkedListNode<Waiter>? Node;

        public void Expire(CancellationToken? cancellation) => pool.Expire(this, cancellation);
    }
}
