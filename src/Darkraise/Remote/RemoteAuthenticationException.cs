using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>The far end did not accept the identity it was offered. It is never transient.</summary>
[Experimental("DRREMOTE001")]
public class RemoteAuthenticationException : RemoteException
{
    internal RemoteAuthenticationException(string message, RemoteEndpoint? endpoint = null, Exception? innerException = null)
        : base(message, false, endpoint, innerException) { }
}
