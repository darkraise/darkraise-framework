using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

/// <summary>
/// The base of every failure a driver reports. Cancellation is never one: a cancelled operation throws
/// <see cref="OperationCanceledException"/>.
/// </summary>
[Experimental("DRDATA001")]
public class DatabaseException : Exception
{
    /// <summary>Creates an exception that is neither transient nor of unknown outcome.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause, if any.</param>
    public DatabaseException(string message, Exception? innerException = null)
        : base(message, innerException) { }

    internal DatabaseException(string message, bool isTransient, bool outcomeUnknown, Exception? innerException = null)
        : base(message, innerException)
    {
        IsTransient = isTransient;
        OutcomeUnknown = outcomeUnknown;
    }

    /// <summary>
    /// True only when the server did not apply the work and the cause can clear by itself, so running the same work
    /// again may succeed. Inside a transaction a retry replays the whole transaction, not the failed statement.
    /// </summary>
    public bool IsTransient { get; }

    /// <summary>
    /// True when the work may have run on the server: the connection failed or the operation was abandoned after the
    /// request was sent and before its outcome was read. Running it again may apply it twice.
    /// </summary>
    public bool OutcomeUnknown { get; }
}
