using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>
/// The far end, or a proxy on the way to it, did not accept the identity it was offered. It is never transient.
/// </summary>
/// <remarks>
/// <see cref="RemoteException.Endpoint"/> tells the two apart: it is the proxy when the login was one at a proxy, also when the
/// proxy wants a user name and a password and none were given, when its protocol cannot carry them, or when the connection ended
/// in place of the proxy's answer to them. Otherwise it is the host of the connection.
/// </remarks>
[Experimental("DRREMOTE001")]
public class RemoteAuthenticationException : RemoteException
{
    internal RemoteAuthenticationException(string message, RemoteEndpoint? endpoint = null, Exception? innerException = null)
        : base(message, false, endpoint, innerException) { }
}
