using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// The X25519 key pair of one exchange, for the two methods that use one.
[Experimental("DRREMOTE001")]
internal sealed class KexX25519 : IDisposable
{
    // Pinned, because a garbage collection that moved it would leave a copy that Dispose cannot clear.
    private readonly byte[] _privateKey = GC.AllocateUninitializedArray<byte>(X25519.KeySize, pinned: true);
    private readonly byte[] _publicKey = new byte[X25519.KeySize];
    private bool _disposed;

    public KexX25519()
    {
        X25519.GeneratePrivateKey(_privateKey);
        X25519.PublicKey(_privateKey, _publicKey);
    }

    public ReadOnlySpan<byte> PublicKey => _publicKey;

    // A server's point of small order gives zero with every private key. RFC 8731 section 3 has such an exchange ended, because
    // anyone who watches would know its secret.
    public void Agree(ReadOnlySpan<byte> serverKey, Span<byte> secret, RemoteEndpoint? endpoint)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!X25519.TryAgree(_privateKey, serverKey, secret))
        {
            throw KeyExchangeMethod.Failure("The server's X25519 key is a point of small order.", endpoint);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        CryptographicOperations.ZeroMemory(_privateKey);
    }
}
