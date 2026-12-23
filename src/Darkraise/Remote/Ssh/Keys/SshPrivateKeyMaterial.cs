using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

// The private half of a key in the form that signs, together with the public half that belongs to it: one class for each way of
// signing, beside those of the public halves. SshPrivateKey lets one call in at a time, so none of them has a lock.
[Experimental("DRREMOTE001")]
internal abstract class SshPrivateKeyMaterial(SshPublicKey publicKey) : IDisposable
{
    public SshPublicKey PublicKey { get; } = publicKey;

    // Writes what stands behind the algorithm's name in a signature blob, the signature as an SSH string. `algorithm` is one that
    // the key can make.
    public abstract void Sign(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, WireBuffer blob);

    // Clears the private half.
    public abstract void Dispose();
}
