using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>An operation did not finish in the time it was given. It is always transient.</summary>
[Experimental("DRREMOTE001")]
public class RemoteTimeoutException : RemoteException
{
    internal RemoteTimeoutException(string message, RemoteEndpoint? endpoint = null, Exception? innerException = null)
        : base(message, true, endpoint, innerException) { }
}
