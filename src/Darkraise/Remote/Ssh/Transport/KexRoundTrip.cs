using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// A method with one message each way, which is the shape of RFC 5656 section 4, RFC 8731 section 3 and the ML-KEM hybrid: the
// client sends `string Q_C`, the server answers `string K_S, string Q_S, string signature`, and the hash takes Q_C and Q_S as
// they were sent. Q_S has one length with each method; another one is refused before any of it is used.
[Experimental("DRREMOTE001")]
internal abstract class KexRoundTrip(HashAlgorithmName hash, int serverValueLength) : KeyExchangeMethod
{
    // The reply is taken once, and not before the client's message was written.
    private bool _awaitsReply;

    public sealed override HashAlgorithmName Hash => hash;

    // Q_C.
    protected abstract ReadOnlySpan<byte> ClientValue { get; }

    public sealed override void Start(WireBuffer output)
    {
        output.WriteByte(SshMessage.KexFirst);
        output.WriteString(ClientValue);
        Fields.WriteString(ClientValue);
        _awaitsReply = true;
    }

    public sealed override bool Receive(ReadOnlySpan<byte> payload, WireBuffer output, RemoteEndpoint? endpoint)
    {
        var reader = new WireReader(payload, "The key exchange reply", endpoint);
        byte number = reader.ReadByte();
        if (number != SshMessage.KexReply || !_awaitsReply)
        {
            throw Failure(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server sent the key exchange message {number} out of its order."
                ),
                endpoint
            );
        }

        _awaitsReply = false;
        ReadOnlySpan<byte> hostKey = reader.ReadString();
        ReadOnlySpan<byte> serverValue = reader.ReadString();
        ReadOnlySpan<byte> signature = reader.ReadString();
        reader.ExpectEnd();
        if (serverValue.Length != serverValueLength)
        {
            throw Failure(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server's key exchange value has {serverValue.Length} bytes; this method takes {serverValueLength}."
                ),
                endpoint
            );
        }

        using var secret = new WireBuffer();
        Agree(serverValue, secret, endpoint);
        Fields.WriteString(serverValue);
        Complete(hostKey, signature, secret.Span);
        return true;
    }

    // Reaches K with a Q_S of the right length and writes it, encoded. A value that no honest server sends is a Failure.
    protected abstract void Agree(ReadOnlySpan<byte> serverValue, WireBuffer secret, RemoteEndpoint? endpoint);
}
