using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>The connection to an endpoint could not be made, or was lost.</summary>
[Experimental("DRREMOTE001")]
public class RemoteConnectionException : RemoteException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message.</param>
    /// <param name="isTransient">Whether the same attempt may succeed when it is made again.</param>
    /// <param name="endpoint">The endpoint the failure concerns, if one is known.</param>
    /// <param name="innerException">The cause, if any.</param>
    public RemoteConnectionException(
        string message,
        bool isTransient,
        RemoteEndpoint? endpoint = null,
        Exception? innerException = null
    )
        : base(message, isTransient, endpoint, innerException) { }
}
