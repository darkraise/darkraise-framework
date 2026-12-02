using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

/// <summary>The server could not be reached, refused the connection or authentication, or the connection broke.</summary>
[Experimental("DRDATA001")]
public sealed class DatabaseConnectionException : DatabaseException
{
    /// <summary>Creates an exception that is neither transient nor of unknown outcome.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause, if any.</param>
    public DatabaseConnectionException(string message, Exception? innerException = null)
        : base(message, innerException) { }

    internal DatabaseConnectionException(string message, bool isTransient, bool outcomeUnknown, Exception? innerException = null)
        : base(message, isTransient, outcomeUnknown, innerException) { }
}
