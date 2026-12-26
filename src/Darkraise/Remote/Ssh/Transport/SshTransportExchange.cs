using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

// This side's part in one key exchange, from the two KEXINITs to the two ciphers (RFC 4253 sections 7 and 8). The first exchange
// of a connection and every later one run through here. It belongs to the receive loop, waits for nothing, and Dispose clears its
// secrets.
[Experimental("DRREMOTE001")]
internal sealed class SshTransportExchange : IDisposable
{
    // The type of an RSA key, whatever it signs with.
    internal const string RsaKeyType = "ssh-rsa";

    private readonly KexInit _client;
    private readonly KexInit _server;
    private readonly KeyExchangeMethod _method;
    private readonly RemoteEndpoint _endpoint;

    // The server has sent a first message for the method it guessed, and guessed wrong: that one message is not looked at.
    private bool _skipsGuess;

    private byte[] _hash = [];

    public SshTransportExchange(KexInit client, KexInit server, bool isStrict, RemoteEndpoint endpoint)
    {
        Agreement = KexNegotiation.Negotiate(client.Lists, server.Lists, endpoint);
        bool isToServer = Agreement.CipherToServer == SshCipherAlgorithm.ChaCha20Poly1305;
        if (!isStrict && (isToServer || Agreement.CipherToClient == SshCipherAlgorithm.ChaCha20Poly1305))
        {
            throw new SshAlgorithmException(
                "ChaCha20-Poly1305 was agreed on with a server that has no strict key exchange, so packets could be cut out"
                    + " unnoticed.",
                SshAlgorithmKind.Cipher,
                isToServer ? client.Lists.CiphersToServer : client.Lists.CiphersToClient,
                isToServer ? server.Lists.CiphersToServer : server.Lists.CiphersToClient,
                KexNegotiation.NeedsLegacy(server.Lists),
                endpoint
            );
        }

        _client = client;
        _server = server;
        _endpoint = endpoint;
        _skipsGuess = server.FirstPacketFollows && Agreement.GuessIsWrong;
        _method = KeyExchangeMethod.Create(Agreement.KeyExchange);
    }

    public KexAgreement Agreement { get; }

    // H, which is empty until the server has proved its key. The one of a connection's first exchange is its session id.
    public ReadOnlyMemory<byte> Hash => _hash;

    // K_S and the signature over H, as the server sent them. Empty until the method is done.
    public ReadOnlyMemory<byte> HostKeyBlob => _method.HostKey;

    public ReadOnlyMemory<byte> HostKeySignature => _method.Signature;

    // Writes this side's first message.
    public void Start(WireBuffer output) => _method.Start(output);

    // Takes a message with one of the method's numbers. True: the method is done, and the host key is to be checked.
    public bool Receive(ReadOnlySpan<byte> payload, WireBuffer output)
    {
        if (_skipsGuess)
        {
            _skipsGuess = false;
            return false;
        }

        return _method.Receive(payload, output, _endpoint);
    }

    // The server's key, after it has proved that it holds the private half: its signature covers everything the two sides said in
    // this exchange. Beside it stands the certificate, when the server showed one over that key. Whether the key is the right one
    // for the host, and what the certificate is worth, is for others to judge.
    public (SshPublicKey Key, SshCertificate? Certificate) Prove(
        ReadOnlySpan<byte> clientLine,
        ReadOnlySpan<byte> serverLine,
        int minimumRsaKeySize,
        RemoteLimits limits
    )
    {
        (SshPublicKey key, SshCertificate? certificate) = ReadHostKey(limits);
        if (key.KeyType == RsaKeyType && key.KeySize < minimumRsaKeySize)
        {
            // Nobody gets here with a key that is too short for the profile for old servers as well: it cannot even be read.
            throw new SshAlgorithmException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server's RSA host key has {key.KeySize} bits; at least {minimumRsaKeySize} are asked for."
                ),
                SshAlgorithmKind.HostKey,
                _client.Lists.HostKeys,
                _server.Lists.HostKeys,
                legacyWouldHelp: key.KeySize < SshAlgorithms.Modern.MinimumRsaKeySize,
                _endpoint
            );
        }

        _hash = ExchangeHash.Compute(
            _method.Hash,
            clientLine,
            serverLine,
            _client.Payload.Span,
            _server.Payload.Span,
            _method.HostKey.Span,
            _method.HashFields,
            _method.Secret
        );
        return IsSigned(key)
            ? (key, certificate)
            : throw KeyExchangeMethod.Failure("The server's signature over the key exchange does not hold.", _endpoint);
    }

    // The cipher of one direction under the new keys.
    public PacketCipher CreateCipher(bool toServer, ReadOnlySpan<byte> sessionId) =>
        KeyDerivation.CreateCipher(Agreement, toServer, _method.Hash, _method.Secret, _hash, sessionId);

    public void Dispose() => _method.Dispose();

    // Whether the server's signature over H is the key's. The one key that cannot be asked is an RSA key that signs with SHA-1,
    // on a system that lets nobody use such signatures.
    private bool IsSigned(SshPublicKey key)
    {
        try
        {
            return key.Verify(Agreement.HostKey, _hash, _method.Signature.Span);
        }
        catch (SshKeyException e)
        {
            throw KeyExchangeMethod.Failure($"The server's signature could not be checked. {e.Message}", _endpoint, e);
        }
    }

    // K_S, which has to be of the type that was agreed on. A certificate reads as a key of a type that cannot do anything, which
    // is enough to see its type, and is then read again as what it is.
    private (SshPublicKey Key, SshCertificate? Certificate) ReadHostKey(RemoteLimits limits)
    {
        string agreedType = SshSignatureAlgorithms.KeyTypeOf(Agreement.HostKey);
        if (Agreement.IsHostCertificate)
        {
            agreedType = SshSignatureAlgorithms.CertificateTypeOf(agreedType);
        }

        ReadOnlySpan<byte> blob = _method.HostKey.Span;
        try
        {
            SshPublicKey shown = SshPublicKey.FromBlob(blob);
            if (shown.KeyType != agreedType)
            {
                throw KeyExchangeMethod.Failure(
                    $"The server shows a host key of type {shown.KeyType}, but {agreedType} was agreed on.",
                    _endpoint
                );
            }

            if (!Agreement.IsHostCertificate)
            {
                return (shown, null);
            }

            SshCertificate certificate = SshCertificate.FromBlob(blob, limits);
            return (certificate.Key, certificate);
        }
        catch (SshKeyException e)
        {
            throw KeyExchangeMethod.Failure(
                $"The server's host {(Agreement.IsHostCertificate ? "certificate" : "key")} was refused. {e.Message}",
                _endpoint,
                e
            );
        }
    }
}
