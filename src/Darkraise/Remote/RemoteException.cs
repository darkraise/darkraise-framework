using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>
/// The base of every failure the Remote module reports. Cancellation is never one: a cancelled operation throws
/// <see cref="OperationCanceledException"/>.
/// </summary>
/// <remarks>
/// <para>
/// It is an <see cref="IOException"/> because the module hands out streams, and code that works on any
/// <see cref="Stream"/> catches that type. A stream on a connection of the module, such as a tunnel, a subsystem or a remote
/// file, throws the <see cref="RemoteException"/> itself, never one wrapped in another exception.
/// </para>
/// <para>
/// The message is one or more English sentences for a person. It can be shown and logged as it is, because what it quotes of a
/// peer or a file is escaped, and it holds no secret. Its wording may change, so a program decides by the type and the members.
/// The messages of the inner exceptions are the system's.
/// </para>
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
    /// <remarks>
    /// Once a connection has ended, every call on it throws the exception that ended it. This then speaks of a new connect, and
    /// not of the same call.
    /// </remarks>
    public bool IsTransient { get; }

    /// <summary>The endpoint the failure concerns, or null when none is known.</summary>
    public RemoteEndpoint? Endpoint { get; }
}
