using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>
/// The far end, or a proxy on the way to it, did not accept the identity it was offered. It is never transient.
/// </summary>
/// <remarks>
/// <see cref="RemoteException.Endpoint"/> tells the two apart: it is the proxy when the login was one at a proxy, also when the
/// proxy wants a user name and a password and none were given, when its protocol cannot carry them, or when the connection ended
/// in place of the proxy's answer to them. That of a login at an SSH server is a <c>SshAuthenticationException</c>, which has what
/// was tried, and its endpoint is that server, which may be a jump host.
/// </remarks>
[Experimental("DRREMOTE001")]
public class RemoteAuthenticationException : RemoteException
{
    /// <summary>Creates the exception. A <see cref="Connections.ConnectionRoute"/> of the application's own may throw it.</summary>
    /// <param name="message">What was refused. Text of the far end in it is escaped by whoever writes it.</param>
    /// <param name="endpoint">The endpoint that did not accept the identity, such as a proxy, if it is known.</param>
    /// <param name="innerException">The cause, if any.</param>
    public RemoteAuthenticationException(string message, RemoteEndpoint? endpoint = null, Exception? innerException = null)
        : base(message, false, endpoint, innerException) { }
}
