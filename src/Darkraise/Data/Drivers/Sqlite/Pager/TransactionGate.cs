using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

// The in-process half of SQLite's locking (D8): readers share, one writer works beside them, and in rollback mode the
// writer's commit or spill takes the exclusive state once every reader has ended. While it waits for that, the pending
// state holds new readers back, so steady overlapping reads cannot starve it. In WAL mode only a switch out of it takes
// the exclusive state. Every wait is bounded by the busy timeout and honours its token.
[Experimental("DRDATA001")]
internal sealed class TransactionGate(TimeSpan busyTimeout)
{
    private readonly Lock _gate = new();
    private readonly List<TaskCompletionSource> _waiters = [];
    private int _readers;
    private bool _writer;
    private bool _pending;
    private bool _exclusive;

    public int Readers
    {
        get
        {
            lock (_gate)
                return _readers;
        }
    }

    public bool HasWriter
    {
        get
        {
            lock (_gate)
                return _writer;
        }
    }

    public bool IsExclusive
    {
        get
        {
            lock (_gate)
                return _exclusive;
        }
    }

    public bool IsPending
    {
        get
        {
            lock (_gate)
                return _pending;
        }
    }

    public async ValueTask EnterReadAsync(CancellationToken cancellationToken)
    {
        bool entered = await WaitAsync(
                () =>
                {
                    if (_pending || _exclusive)
                        return false;
                    _readers++;
                    return true;
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!entered)
            throw StorageErrors.Busy();
    }

    public void ExitRead()
    {
        lock (_gate)
        {
            _readers--;
            SignalLocked();
        }
    }

    public async ValueTask EnterWriteAsync(CancellationToken cancellationToken)
    {
        bool entered = await WaitAsync(
                () =>
                {
                    if (_writer)
                        return false;
                    _writer = true;
                    return true;
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!entered)
            throw StorageErrors.Busy();
    }

    public void ExitWrite()
    {
        lock (_gate)
        {
            _writer = false;
            _pending = false;
            _exclusive = false;
            SignalLocked();
        }
    }

    // The writer's exclusive state, kept until ExitWrite. False when readers outlasted the busy timeout; a cancelled
    // wait throws. Either way the pending state is given up, and new readers proceed.
    public async ValueTask<bool> TryEnterExclusiveAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_exclusive)
                return true;
            _pending = true;
        }
        bool entered = false;
        try
        {
            entered = await WaitAsync(
                    () =>
                    {
                        if (_readers > 0)
                            return false;
                        _exclusive = true;
                        return true;
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);
            return entered;
        }
        finally
        {
            if (!entered)
            {
                lock (_gate)
                {
                    _pending = false;
                    SignalLocked();
                }
            }
        }
    }

    // Runs the step under the gate until it succeeds; false when the busy timeout ran out first.
    private async ValueTask<bool> WaitAsync(Func<bool> step, CancellationToken cancellationToken)
    {
        long start = Environment.TickCount64;
        while (true)
        {
            TaskCompletionSource waiter;
            lock (_gate)
            {
                if (step())
                    return true;
                waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiters.Add(waiter);
            }
            TimeSpan left = busyTimeout - TimeSpan.FromMilliseconds(Environment.TickCount64 - start);
            try
            {
                if (left <= TimeSpan.Zero)
                    return false;
                await waiter.Task.WaitAsync(left, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return false;
            }
            finally
            {
                lock (_gate)
                    _waiters.Remove(waiter);
            }
        }
    }

    private void SignalLocked()
    {
        foreach (TaskCompletionSource waiter in _waiters)
            waiter.TrySetResult();
        _waiters.Clear();
    }
}
