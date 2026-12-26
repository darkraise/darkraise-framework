using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

// The client's half of one key exchange. The method owns the message numbers 30 to 49, which mean another message with another
// method, what stands in the exchange hash between K_S and K, and how K is encoded.
// An instance makes one exchange, with keys of its own that nothing else uses. It serves one call at a time, and Dispose, which
// clears the secrets, counts as one.
[Experimental("DRREMOTE001")]
internal abstract class KeyExchangeMethod : IDisposable
{
    // SSH_DISCONNECT_KEY_EXCHANGE_FAILED (RFC 4253 section 11.1).
    private const int KeyExchangeFailed = 3;

    // K as it enters the hash. Pinned, because a garbage collection that moved it would leave a copy that Dispose cannot clear.
    private byte[]? _secret;

    // Hashes H, and derives the keys from K and H.
    public abstract HashAlgorithmName Hash { get; }

    // K_S and the signature blob over H, as the server sent them. This and what follows is set once Receive returned true.
    public ReadOnlyMemory<byte> HostKey { get; private set; }

    public ReadOnlyMemory<byte> Signature { get; private set; }

    // What the hash takes between K_S and K, encoded: `string Q_C, string Q_S` with the curves and ML-KEM, `mpint e, mpint f` in
    // a finite field, and in front of these two the sizes and the group where the server named the group.
    public ReadOnlySpan<byte> HashFields => Fields.Span;

    // K, encoded as the hash and the derivation take it.
    public ReadOnlySpan<byte> Secret =>
        _secret ?? throw new InvalidOperationException("A key exchange has its secret from its end until it is disposed.");

    protected WireBuffer Fields { get; } = new();

    public static KeyExchangeMethod Create(SshKeyExchangeAlgorithm algorithm) =>
        algorithm switch
        {
            SshKeyExchangeAlgorithm.MLKem768X25519Sha256 => new MlKemKeyExchange(),
            SshKeyExchangeAlgorithm.Curve25519Sha256 or SshKeyExchangeAlgorithm.Curve25519Sha256LibSsh => new CurveKeyExchange(),
            SshKeyExchangeAlgorithm.EcdhNistP256 => new EcdhKeyExchange(SshCurve.NistP256),
            SshKeyExchangeAlgorithm.EcdhNistP384 => new EcdhKeyExchange(SshCurve.NistP384),
            SshKeyExchangeAlgorithm.EcdhNistP521 => new EcdhKeyExchange(SshCurve.NistP521),
            SshKeyExchangeAlgorithm.DiffieHellmanGroup16Sha512 => new DiffieHellmanExchange(
                DiffieHellmanGroup.Group16,
                HashAlgorithmName.SHA512
            ),
            SshKeyExchangeAlgorithm.DiffieHellmanGroup18Sha512 => new DiffieHellmanExchange(
                DiffieHellmanGroup.Group18,
                HashAlgorithmName.SHA512
            ),
            SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256 => new DiffieHellmanExchange(
                DiffieHellmanGroup.Group14,
                HashAlgorithmName.SHA256
            ),
            SshKeyExchangeAlgorithm.DiffieHellmanGroupExchangeSha256 => new GroupExchange(HashAlgorithmName.SHA256),
            SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1 => new DiffieHellmanExchange(
                DiffieHellmanGroup.Group14,
                HashAlgorithmName.SHA1
            ),
            _ => throw new ArgumentOutOfRangeException(
                nameof(algorithm),
                algorithm,
                "It is no key exchange method of this module."
            ),
        };

    // The failure of an exchange, for which the DISCONNECT gives the reason that the protocol has for it.
    public static RemoteProtocolException Failure(string message, RemoteEndpoint? endpoint, Exception? innerException = null) =>
        new(message, endpoint, innerException) { CodeToSend = KeyExchangeFailed };

    // Writes the client's first message. It is called once.
    public abstract void Start(WireBuffer output);

    // Takes one message with a number from 30 to 49. What it leaves in the output is sent next. True means that the exchange is
    // done.
    public abstract bool Receive(ReadOnlySpan<byte> payload, WireBuffer output, RemoteEndpoint? endpoint);

    public virtual void Dispose()
    {
        CryptographicOperations.ZeroMemory(_secret);
        _secret = null;
        Fields.Dispose();
    }

    // Refuses a message whose turn it is not: one that comes too early or a second time, or that the method does not have. Zero,
    // which no message has for its number, says that nothing is awaited.
    protected static void RequireTurn(ReadOnlySpan<byte> payload, byte awaited, RemoteEndpoint? endpoint)
    {
        byte number = payload.IsEmpty ? (byte)0 : payload[0];
        if (number == 0 || number != awaited)
        {
            throw Failure(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server sent the key exchange message {number} out of its order."
                ),
                endpoint
            );
        }
    }

    // Keeps what the last message brought, which stands in a buffer of the caller.
    protected void Complete(ReadOnlySpan<byte> hostKey, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> secret)
    {
        HostKey = hostKey.ToArray();
        Signature = signature.ToArray();
        _secret = GC.AllocateUninitializedArray<byte>(secret.Length, pinned: true);
        secret.CopyTo(_secret);
    }
}
