using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

// The numbers of a public key whose type the module knows, in the form that checks a signature: one class for each way of
// signing. The private halves are classes of their own beside these.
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
            SshSignatureAlgorithm.RsaSha512 or SshSignatureAlgorithm.RsaSha256 => SshPublicKeyRsa.Read(ref fields),
            _ => throw new UnreachableException(),
        };

    // `signature` is the string behind the name in a signature blob, and `algorithm` one that this key can make. A signature
    // that does not hold is false. Bytes that are no signature at all, and numbers of the key that the platform cannot use,
    // may end in an exception of the reader or of .NET, which SshPublicKey.Verify makes false.
    public abstract bool Verify(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature);
}
