using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// The key pair of one exchange in a finite-field group, for the two methods that have one.
[Experimental("DRREMOTE001")]
internal sealed class DiffieHellmanExchangeKey : IDisposable
{
    private readonly DiffieHellmanGroup _group;

    // Pinned, because a garbage collection that moved it would leave a copy that Dispose cannot clear.
    private readonly byte[] _privateKey;
    private readonly byte[] _publicKey;
    private bool _disposed;

    public DiffieHellmanExchangeKey(DiffieHellmanGroup group)
    {
        _group = group;
        _privateKey = GC.AllocateUninitializedArray<byte>(group.PrivateKeySize, pinned: true);
        _publicKey = new byte[group.ModulusSize];
        group.GeneratePrivateKey(_privateKey);
        group.PublicKey(_privateKey, _publicKey);
    }

    // e, as long as the modulus.
    public ReadOnlySpan<byte> PublicKey => _publicKey;

    // Writes K, an mpint, for the server's f. RFC 8268 section 4 has the exchange ended when f is 0, 1, p - 1 or beyond, and
    // RFC 4419 section 3 when K is one of the first three: whoever chose such a number would know the secret.
    public void Agree(ReadOnlySpan<byte> serverValue, WireBuffer secret, RemoteEndpoint? endpoint)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Span<byte> shared = stackalloc byte[_group.ModulusSize];
        try
        {
            if (!_group.TryAgree(_privateKey, serverValue, shared))
            {
                throw KeyExchangeMethod.Failure(
                    "The server's Diffie-Hellman value is no number of the group, or one whose secret anybody can know.",
                    endpoint
                );
            }

            secret.WriteUnsignedMpint(shared);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(shared);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        CryptographicOperations.ZeroMemory(_privateKey);
    }
}
