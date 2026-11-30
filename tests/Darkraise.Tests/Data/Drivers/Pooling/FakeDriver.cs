using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Pooling;

namespace Darkraise.Tests.Data.Drivers.Pooling;

internal sealed class FakeConnection(int id)
{
    public int Id { get; } = id;

    public volatile bool Broken;

    public volatile bool Idle = true;

    public volatile bool Closed;

    // Set by a renter while it holds the connection, to catch a connection handed to two renters at once.
    public int Held;
}

internal sealed class FakeDriver : PooledConnectionDriver<FakeConnection>
{
    public const string Secret = "s3cr3t-password";

    private int _open;
    private int _maxOpen;
    private int _nextId;
    private int _opened;
    private int _failures;

    public int Open => Volatile.Read(ref _open);

    public int MaxOpen => Volatile.Read(ref _maxOpen);

    public int Opened => Volatile.Read(ref _opened);

    public bool ResetSucceeds { get; set; } = true;

    public bool ResetThrows { get; set; }

    public override string PoolName => "host:5432/db";

    // The next opens to fail with a DatabaseConnectionException.
    public void FailOpens(int count) => Volatile.Write(ref _failures, count);

    public override ValueTask<FakeConnection> OpenAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _failures) > 0 && Interlocked.Decrement(ref _failures) >= 0)
        {
            throw new DatabaseConnectionException("The fake server refused the connection.");
        }

        int open = Interlocked.Increment(ref _open);
        int max = Volatile.Read(ref _maxOpen);
        while (open > max && Interlocked.CompareExchange(ref _maxOpen, open, max) != max)
        {
            max = Volatile.Read(ref _maxOpen);
        }

        Interlocked.Increment(ref _opened);
        return ValueTask.FromResult(new FakeConnection(Interlocked.Increment(ref _nextId)));
    }

    public override bool IsIdle(FakeConnection connection) => connection.Idle;

    public override ValueTask<bool> ResetAsync(FakeConnection connection)
    {
        if (ResetThrows)
        {
            throw new InvalidOperationException("The fake reset failed.");
        }

        connection.Idle = ResetSucceeds;
        return ValueTask.FromResult(ResetSucceeds);
    }

    public override bool IsBroken(FakeConnection connection, [NotNullWhen(true)] out string? reason)
    {
        reason = connection.Broken ? "the fake socket broke" : null;
        return connection.Broken;
    }

    public override ValueTask CloseAsync(FakeConnection connection)
    {
        if (!connection.Closed)
        {
            connection.Closed = true;
            Interlocked.Decrement(ref _open);
        }

        return ValueTask.CompletedTask;
    }
}

// A clock the test moves by hand; its timers fire on the thread that moves it.
internal sealed class FakeTime : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<FakeTimer> _timers = [];
    private long _now;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref _now);

    public override DateTimeOffset GetUtcNow() =>
        new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero).AddTicks(GetTimestamp());

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new FakeTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    public void Advance(TimeSpan by)
    {
        long end = GetTimestamp() + by.Ticks;
        while (true)
        {
            FakeTimer? next = null;
            lock (_gate)
            {
                foreach (FakeTimer timer in _timers)
                {
                    if (timer.Due <= end && (next is null || timer.Due < next.Due))
                    {
                        next = timer;
                    }
                }

                if (next is null)
                {
                    Interlocked.Exchange(ref _now, end);
                    return;
                }

                Interlocked.Exchange(ref _now, Math.Max(next.Due, GetTimestamp()));
                if (next.Period > 0)
                {
                    next.Due += next.Period;
                }
                else
                {
                    _timers.Remove(next);
                }
            }

            next.Fire();
        }
    }

    private sealed class FakeTimer(FakeTime time, TimerCallback callback, object? state) : ITimer
    {
        public long Due;
        public long Period;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (time._gate)
            {
                time._timers.Remove(this);
                if (dueTime != Timeout.InfiniteTimeSpan)
                {
                    Due = time.GetTimestamp() + dueTime.Ticks;
                    Period = period == Timeout.InfiniteTimeSpan ? 0 : period.Ticks;
                    time._timers.Add(this);
                }
            }

            return true;
        }

        public void Fire() => callback(state);

        public void Dispose()
        {
            lock (time._gate)
            {
                time._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
