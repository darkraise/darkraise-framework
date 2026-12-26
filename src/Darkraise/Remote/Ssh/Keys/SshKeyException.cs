using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>
/// A public key, a private key or a certificate could not be read, or a certificate does not belong to its key. It is never
/// transient.
/// </summary>
[Experimental("DRREMOTE001")]
public sealed class SshKeyException : RemoteException
{
    internal SshKeyException(string message, SshKeyError reason, Exception? innerException = null)
        : base(message, isTransient: false, endpoint: null, innerException) => Reason = reason;

    /// <summary>What was wrong with the key.</summary>
    public SshKeyError Reason { get; }

    // The bits of an RSA key that was refused for having too few of them, which the owner of a device has to read. Null otherwise.
    internal int? ShortRsaKeySize { get; init; }
}
