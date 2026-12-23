using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>A public or a private key could not be read. It is never transient.</summary>
[Experimental("DRREMOTE001")]
public sealed class SshKeyException : RemoteException
{
    internal SshKeyException(string message, SshKeyError reason, Exception? innerException = null)
        : base(message, isTransient: false, endpoint: null, innerException) => Reason = reason;

    /// <summary>What was wrong with the key.</summary>
    public SshKeyError Reason { get; }
}
