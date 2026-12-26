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

    /// <summary>
    /// What the connect was doing when it failed, or null when the connection had been open. Null does not say that the
    /// connection is gone: the end of an SFTP session alone has no phase either, and the connection goes on.
    /// </summary>
    public RemotePhase? Phase { get; init; }

    /// <summary>
    /// The reason code of the far end's own disconnect message, or null when it sent none. A code is 32 bits without a
    /// sign on the wire, so one of 2,147,483,648 or more is negative here.
    /// </summary>
    public int? DisconnectCode { get; init; }

    /// <summary>
    /// The text of the far end's own disconnect message, or null when it sent none. Its control characters are escaped, so it
    /// can be shown and logged as it is.
    /// </summary>
    public string? DisconnectMessage { get; init; }
}
