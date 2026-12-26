using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>The host's key was not accepted. It is never transient.</summary>
/// <remarks>
/// It is always a <c>SshHostKeyException</c> of <c>Darkraise.Remote.Ssh.Keys</c>, whose <c>Status</c> says whether the host was
/// known with another key, and whose <c>Context</c> has the key.
/// </remarks>
[Experimental("DRREMOTE001")]
public class RemoteHostKeyException : RemoteException
{
    internal RemoteHostKeyException(string message, RemoteEndpoint? endpoint = null, Exception? innerException = null)
        : base(message, false, endpoint, innerException) { }
}
