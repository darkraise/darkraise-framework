using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// mlkem768x25519-sha256 (draft-ietf-sshm-mlkem-hybrid-kex): ML-KEM-768 and X25519 side by side, the value of ML-KEM first in
// both messages. K is the SHA-256 of the two secrets in the same order, and a string: the draft drops the mpint, whose length
// depends on the secret.
[Experimental("DRREMOTE001")]
internal sealed class MlKemKeyExchange : KexRoundTrip
{
    private readonly MlKem768KeyPair _kemKey = MlKem768KeyPair.Generate();
    private readonly KexX25519 _curveKey = new();
    private readonly byte[] _clientValue;

    public MlKemKeyExchange()
        : base(HashAlgorithmName.SHA256, MlKem768.CiphertextSize + X25519.KeySize) =>
        _clientValue = [.. _kemKey.EncapsulationKey, .. _curveKey.PublicKey];

    protected override ReadOnlySpan<byte> ClientValue => _clientValue;

    public override void Dispose()
    {
        _kemKey.Dispose();
        _curveKey.Dispose();
        base.Dispose();
    }

    protected override void Agree(ReadOnlySpan<byte> serverValue, WireBuffer secret, RemoteEndpoint? endpoint)
    {
        Span<byte> shared = stackalloc byte[MlKem768.SharedSecretSize + X25519.KeySize];
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        try
        {
            if (!_kemKey.TryDecapsulate(serverValue[..MlKem768.CiphertextSize], shared[..MlKem768.SharedSecretSize]))
            {
                throw Failure("The server's ML-KEM ciphertext was refused.", endpoint);
            }

            _curveKey.Agree(serverValue[MlKem768.CiphertextSize..], shared[MlKem768.SharedSecretSize..], endpoint);
            SHA256.HashData(shared, digest);
            secret.WriteString(digest);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(shared);
            CryptographicOperations.ZeroMemory(digest);
        }
    }
}
