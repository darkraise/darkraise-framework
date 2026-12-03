using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.ChangeTracking;

/// <summary>
/// The context's connection held by an open stream from its first row until it is disposed or reaches its end (spec
/// §3.8): any other operation that needs I/O is refused meanwhile, never sent as a second command on that connection.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class ConnectionHold
{
    private string? holder;

    /// <summary>Whether a stream holds the connection.</summary>
    public bool IsHeld => Volatile.Read(ref holder) is not null;

    /// <summary>Takes the connection for <paramref name="holder"/>.</summary>
    /// <exception cref="InvalidOperationException">Another stream holds it.</exception>
    public void Take(string holder)
    {
        if (Interlocked.CompareExchange(ref this.holder, holder, null) is { } other)
            throw Held(holder, other);
    }

    /// <summary>Releases the connection.</summary>
    public void Release() => Interlocked.Exchange(ref holder, null);

    /// <summary>Refuses <paramref name="operation"/> while a stream holds the connection.</summary>
    /// <exception cref="InvalidOperationException">A stream holds the connection.</exception>
    public void ThrowIfHeld(string operation)
    {
        if (Volatile.Read(ref holder) is { } other)
            throw Held(operation, other);
    }

    private static InvalidOperationException Held(string operation, string other) =>
        new(
            $"'{operation}' needs the context's connection, which an open stream started by '{other}' holds until it is "
                + "disposed or reaches its end."
        );
}
