using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>The connection to an endpoint could not be made, or was lost.</summary>
/// <remarks>
/// One that an SFTP client throws may be about its session alone. Whether the SSH connection has ended too,
/// <c>SshConnection.Closed</c> tells.
/// </remarks>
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
    /// What the connect was doing when it failed. Null when the connection had been open, and also when the failure names no
    /// phase, as on the way to an SSH agent or for the end of an SFTP session alone, after which the connection goes on. So null
    /// alone does not say that anything was open, or that it is gone.
    /// </summary>
    public RemotePhase? Phase { get; init; }

    /// <summary>
    /// The reason code of the far end's own disconnect message, or null when it sent none. A code is 32 bits without a
    /// sign on the wire, so one of 2,147,483,648 or more is negative here. The codes are those of RFC 4253 section 11.1.
    /// </summary>
    public int? DisconnectCode { get; init; }

    /// <summary>
    /// The text of the far end's own disconnect message, or null when it sent none. It is empty when the message had no text, and
    /// at most 256 characters of it are kept, followed by how many were cut. It is escaped, so it can be shown and logged as it
    /// is; it is the peer's word and proves nothing.
    /// </summary>
    public string? DisconnectMessage { get; init; }
}
