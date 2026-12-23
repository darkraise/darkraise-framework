using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>An operation did not finish in the time it was given. It is always transient.</summary>
[Experimental("DRREMOTE001")]
public class RemoteTimeoutException : RemoteException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message. It names the phase that <see cref="Phase"/> holds.</param>
    /// <param name="endpoint">The endpoint the failure concerns, if one is known.</param>
    /// <param name="innerException">The cause, if any.</param>
    public RemoteTimeoutException(string message, RemoteEndpoint? endpoint = null, Exception? innerException = null)
        : base(message, true, endpoint, innerException) { }

    /// <summary>What was under way when the time ran out.</summary>
    public RemotePhase Phase { get; init; }
}
