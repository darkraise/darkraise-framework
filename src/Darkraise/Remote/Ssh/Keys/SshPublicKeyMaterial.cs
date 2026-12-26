using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

// The numbers of a public key whose type the module knows, in the form that checks a signature: one class for each way of
// signing. The class for security keys wraps one of the others. The private halves are classes of their own beside these.
//
// A key may be used by several threads at once. Nothing in it changes, but .NET promises nothing when two threads use one ECDsa
// or RSA object. So the first signature that is checked makes that object, it stays with the key, and every use of it is under
// a lock that belongs to the key alone. Nobody disposes of a public key: the platform's half of the object goes with its
// finalizer.
[Experimental("DRREMOTE001")]
internal abstract class SshPublicKeyMaterial
{
    // In bits.
    public abstract int KeySize { get; }

    // Reads the fields behind the type of a key blob, for the key type that `algorithm` goes with. What follows them is left to
    // the caller: a key blob ends there, and a certificate, which holds the same fields, goes on.
    public static SshPublicKeyMaterial Read(SshSignatureAlgorithm algorithm, ref WireReader fields) =>
        algorithm switch
        {
            SshSignatureAlgorithm.Ed25519 => SshPublicKeyEd25519.Read(ref fields),
            SshSignatureAlgorithm.EcdsaNistP256 => SshPublicKeyEcdsa.Read(SshCurve.NistP256, ref fields),
            SshSignatureAlgorithm.EcdsaNistP384 => SshPublicKeyEcdsa.Read(SshCurve.NistP384, ref fields),
            SshSignatureAlgorithm.EcdsaNistP521 => SshPublicKeyEcdsa.Read(SshCurve.NistP521, ref fields),
            SshSignatureAlgorithm.RsaSha512 or SshSignatureAlgorithm.RsaSha256 or SshSignatureAlgorithm.RsaSha1 =>
                SshPublicKeyRsa.Read(ref fields),
            SshSignatureAlgorithm.SecurityKeyEd25519 => SshPublicKeySecurityKey.Read(
                SshSignatureAlgorithm.Ed25519,
                SshPublicKeyEd25519.Read(ref fields),
                ref fields
            ),
            SshSignatureAlgorithm.SecurityKeyEcdsaNistP256 => SshPublicKeySecurityKey.Read(
                SshSignatureAlgorithm.EcdsaNistP256,
                SshPublicKeyEcdsa.Read(SshCurve.NistP256, ref fields),
                ref fields
            ),
            _ => throw new UnreachableException(),
        };

    // `signature` is everything behind the name in a signature blob, what SshPrivateKeyMaterial.Sign writes, and `algorithm` one
    // that this key can make. Where a signature ends is for each class to say: nothing may follow it. A signature that does not
    // hold is false. Bytes that are no signature at all, and numbers of the key that the platform cannot use, may end in an
    // exception of the reader or of .NET, which SshPublicKey.Verify makes false. An SshKeyException is what RsaSha1Signatures
    // throws on a system that lets nobody use SHA-1, and leaves SshPublicKey.Verify too.
    public abstract bool Verify(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature);

    // The signature of a key type that writes it as one string.
    protected static ReadOnlySpan<byte> ReadSingleString(ReadOnlySpan<byte> signature)
    {
        var reader = new WireReader(signature, "The signature");
        ReadOnlySpan<byte> value = reader.ReadString();
        reader.ExpectEnd();
        return value;
    }
}
