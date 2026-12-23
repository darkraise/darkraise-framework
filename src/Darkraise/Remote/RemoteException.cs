using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>
/// The base of every failure the Remote module reports. Cancellation is never one: a cancelled operation throws
/// <see cref="OperationCanceledException"/>.
/// </summary>
/// <remarks>
/// It is an <see cref="IOException"/> because the module hands out streams, and code that works on any
/// <see cref="Stream"/> catches that type. A stream of the module throws the <see cref="RemoteException"/> itself, never
/// one wrapped in another exception.
/// </remarks>
[Experimental("DRREMOTE001")]
public class RemoteException : IOException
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
