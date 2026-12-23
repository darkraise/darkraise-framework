using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

/// <summary>The server sent bytes, or a database file holds bytes, that break the protocol or the file format or exceed a <see cref="DatabaseLimits"/> cap; the connection is closed.</summary>
[Experimental("DRDATA001")]
public sealed class DatabaseProtocolException : DatabaseException
{
    /// <summary>Creates an exception that is neither transient nor of unknown outcome.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause, if any.</param>
    public DatabaseProtocolException(string message, Exception? innerException = null)
        : base(message, innerException) { }

    internal DatabaseProtocolException(string message, bool isTransient, bool outcomeUnknown, Exception? innerException = null)
        : base(message, isTransient, outcomeUnknown, innerException) { }
}
