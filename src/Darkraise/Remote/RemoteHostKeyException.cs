using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>The host's key was not accepted. It is never transient.</summary>
[Experimental("DRREMOTE001")]
public class RemoteHostKeyException : RemoteException
{
    internal RemoteHostKeyException(string message, RemoteEndpoint? endpoint = null, Exception? innerException = null)
        : base(message, false, endpoint, innerException) { }
}
