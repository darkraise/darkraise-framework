using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>
/// The base of every failure the Remote module reports. Cancellation is never one: a cancelled operation throws
/// <see cref="OperationCanceledException"/>.
/// </summary>
[Experimental("DRREMOTE001")]
public class RemoteException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message.</param>
    /// <param name="isTransient">Whether the same attempt may succeed when it is made again.</param>
    /// <param name="endpoint">The endpoint the failure concerns, if one is known.</param>
    /// <param name="innerException">The cause, if any.</param>
    public RemoteException(string message, bool isTransient, RemoteEndpoint? endpoint = null, Exception? innerException = null)
        : base(message, innerException)
    {
        IsTransient = isTransient;
        Endpoint = endpoint;
    }

    /// <summary>True when the cause can clear by itself, so the same attempt may succeed when it is made again.</summary>
    public bool IsTransient { get; }

    /// <summary>The endpoint the failure concerns, or null when none is known.</summary>
    public RemoteEndpoint? Endpoint { get; }
}
