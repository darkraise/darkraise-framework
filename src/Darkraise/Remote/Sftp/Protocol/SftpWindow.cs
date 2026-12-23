using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Protocol;

// How much one transfer may have under way: bytes asked for and not used yet, or sent and not acknowledged. A whole tree is one
// transfer. It starts at 2 MiB and doubles for as long as that is what holds the transfer up, so that a long line is filled and
// a slow one is not clogged.
[Experimental("DRREMOTE001")]
internal sealed class SftpWindow
{
    private const int InitialSize = 2 * 1024 * 1024;

    private readonly SftpSession _session;

    // What follows is guarded by the lock. A waiter goes on elsewhere, so it may be told under it.
    private readonly Lock _gate = new();
    private readonly LinkedList<Waiter> _waiting = new();
    private long _size;
    private long _taken;

    // A round lasts until as much came back as the window holds: how much has so far, since when, and whether somebody has found
    // too little room meanwhile.
    private long _returned;
    private long _roundStartedAt;
    private bool _wasShort;

    public SftpWindow(SftpSession session)
    {
        _session = session;
        _size = Math.Min(InitialSize, session.Settings.Limits.MaxTransferWindow);
    }

    public long Size
    {
        get
        {
            lock (_gate)
            {
                return _size;
            }
        }
    }

    // Takes room for so many bytes, unless there is too little or somebody waits for it.
    public bool TryTake(int bytes)
    {
        lock (_gate)
        {
            return TryTakeLocked(bytes);
        }
    }

    // The same, but it waits, and those who wait are served in their order. Whoever holds room himself must not wait here: two of
    // them could wait for each other. A cancelled wait has taken nothing.
    public ValueTask TakeAsync(int bytes, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        Waiter waiter;
        lock (_gate)
        {
            if (TryTakeLocked(bytes))
            {
                return ValueTask.CompletedTask;
            }

            waiter = new Waiter(this, bytes);
            _waiting.AddLast(waiter.Node);
        }

        return new ValueTask(WaitAsync(waiter, cancellationToken));
    }

    // Gives room back. The receive loop does so too, for an answer that nobody waits for.
    public void Give(int bytes)
    {
        if (bytes == 0)
        {
            return;
        }

        lock (_gate)
        {
            _taken -= bytes;
            _returned += bytes;
            if (_returned >= _size)
            {
                EndRound();
            }

            Serve();
        }
    }

    private bool TryTakeLocked(int bytes)
    {
        if (_waiting.Count == 0 && Fits(bytes))
        {
            Take(bytes);
            return true;
        }

        _wasShort = true;
        return false;
    }

    // A request that is larger than the window has to go out as well, and goes alone.
    private bool Fits(int bytes) => _taken == 0 || _taken + bytes <= _size;

    private void Take(int bytes)
    {
        if (_taken == 0)
        {
            // Nothing was under way, so the time until now says nothing about the line.
            StartRound(_session.Settings.Time.GetTimestamp());
        }

        _taken += bytes;
    }

    private void StartRound(long now)
    {
        _returned = 0;
        _roundStartedAt = now;
        _wasShort = false;
    }

    // A window that comes back within two round trips, and in which somebody was short of room, is what holds the transfer up.
    // One that takes longer waits for the line itself or for a disk, where more of it would only stand in a queue.
    private void EndRound()
    {
        TimeProvider time = _session.Settings.Time;
        long now = time.GetTimestamp();
        TimeSpan roundTrip = _session.RoundTrip;
        // This is elapsed <= 2 * roundTrip, which could overflow.
        if (_wasShort && time.GetElapsedTime(_roundStartedAt, now) - roundTrip <= roundTrip)
        {
            _size = Math.Min(2 * _size, _session.Settings.Limits.MaxTransferWindow);
        }

        StartRound(now);
    }

    private void Serve()
    {
        while (_waiting.First is { } first && Fits(first.Value.Bytes))
        {
            _waiting.RemoveFirst();
            Take(first.Value.Bytes);
            first.Value.TrySetResult();
        }

        // Whoever still waits is short of room in the round that may have begun just now.
        _wasShort |= _waiting.Count > 0;
    }

    private static async Task WaitAsync(Waiter waiter, CancellationToken cancellationToken)
    {
        using (cancellationToken.UnsafeRegister(static (state, token) => ((Waiter)state!).Cancel(token), waiter))
        {
            await waiter.Task.ConfigureAwait(false);
        }
    }

    // Without effect once the waiter was served. Behind it may stand one who needs less, and who fits now.
    private void Withdraw(Waiter waiter, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (waiter.Node.List is not null)
            {
                _waiting.Remove(waiter.Node);
                waiter.TrySetCanceled(cancellationToken);
                Serve();
            }
        }
    }

    private sealed class Waiter : TaskCompletionSource
    {
        private readonly SftpWindow _window;

        public Waiter(SftpWindow window, int bytes)
            : base(TaskCreationOptions.RunContinuationsAsynchronously)
        {
            _window = window;
            Bytes = bytes;
            Node = new LinkedListNode<Waiter>(this);
        }

        public int Bytes { get; }

        public LinkedListNode<Waiter> Node { get; }

        public void Cancel(CancellationToken cancellationToken) => _window.Withdraw(this, cancellationToken);
    }
}
