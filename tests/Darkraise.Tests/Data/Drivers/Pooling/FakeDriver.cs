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

    public TaskCompletionSource? CloseGate { get; set; }

    public TaskCompletionSource? ResetGate { get; set; }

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

    public override async ValueTask<bool> ResetAsync(FakeConnection connection)
    {
        if (ResetGate is { } gate)
        {
            await gate.Task.ConfigureAwait(false);
        }

        if (ResetThrows)
        {
            throw new InvalidOperationException("The fake reset failed.");
        }

        connection.Idle = ResetSucceeds;
        return ResetSucceeds;
    }

    public override bool IsBroken(FakeConnection connection, [NotNullWhen(true)] out string? reason)
    {
        reason = connection.Broken ? "the fake socket broke" : null;
        return connection.Broken;
    }

    public override async ValueTask CloseAsync(FakeConnection connection)
    {
        if (CloseGate is { } gate)
        {
            await gate.Task.ConfigureAwait(false);
        }

        if (!connection.Closed)
        {
            connection.Closed = true;
            Interlocked.Decrement(ref _open);
        }
    }
}
