using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Pooling;

// What a driver supplies to the pool (architecture §3.9): how to open, bring to idle, test and close a connection.
[Experimental("DRDATA001")]
internal abstract class PooledConnectionDriver<TConnection>
    where TConnection : class
{
    // host:port/database; the pool's options carry the same name (C-13).
    public abstract string PoolName { get; }

    public abstract ValueTask<TConnection> OpenAsync(CancellationToken cancellationToken);

    // Whether a returned connection is idle: no command or reader running, no transaction open.
    public abstract bool IsIdle(TConnection connection);

    // Brings a connection that came back not idle to idle within the driver's own time and byte bounds. False when it
    // could not, and the pool then closes it.
    public abstract ValueTask<bool> ResetAsync(TConnection connection);

    // Whether a connection must not be handed out: its socket broke, it failed a protocol check, or it is readable while
    // idle. The reason goes into the eviction's log line, so it names no secret and no value.
    public abstract bool IsBroken(TConnection connection, [NotNullWhen(true)] out string? reason);

    public abstract ValueTask CloseAsync(TConnection connection);
}
