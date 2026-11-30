using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

/// <summary>An open or a command did not finish within its timeout.</summary>
[Experimental("DRDATA001")]
public sealed class DatabaseTimeoutException : DatabaseException
{
    /// <summary>Creates an exception that is neither transient nor of unknown outcome.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause, if any.</param>
    public DatabaseTimeoutException(string message, Exception? innerException = null)
        : base(message, innerException) { }

    internal DatabaseTimeoutException(string message, bool isTransient, bool outcomeUnknown, Exception? innerException = null)
        : base(message, isTransient, outcomeUnknown, innerException) { }
}
