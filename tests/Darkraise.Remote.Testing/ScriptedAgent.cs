using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Testing;

// An SSH agent in memory that holds one key or more, and certificates over them (RFC 9987). It lists them, signs with them, says
// yes to every extension and no to anything else, and keeps what it was asked. It serves any number of connections at once and
// is there for as long as the test is, so nobody disposes of it.
[Experimental("DRREMOTE001")]
internal sealed class ScriptedAgent(SshPrivateKey key) : SshAgentConnector
{
    private const byte Failure = 5;
    private const byte Success = 6;
    private const byte RequestIdentities = 11;
    private const byte IdentitiesAnswer = 12;
    private const byte SignRequest = 13;
    private const byte SignResponse = 14;
    private const byte Extension = 27;

    // An RSA key signs with SHA-1 when neither flag is set, which this module does not do.
    private const uint RsaSha256Flag = 2;
    private const uint RsaSha512Flag = 4;

    // Of every identity.
    private const string Comment = "the scripted agent's key";

    private readonly Lock _gate = new();
    private readonly List<byte[]> _requests = [];
    private int _connections;

    // Listed behind the first key.
    public IReadOnlyList<SshPrivateKey> OtherKeys { get; init; } = [];

    // Identities of their own, listed in front of the keys, each signed for with the key it certifies. An agent that does not
    // hold that key refuses.
    public IReadOnlyList<SshCertificate> Certificates { get; init; } = [];

    // No request to sign is answered before this has completed, as if a touch were awaited. It has to end without an error.
    public Task SignsAfter { get; init; } = Task.CompletedTask;

    // Sees each message from its type byte on, once it is among the Requests, and returns what is sent in place of the agent's
    // answer, without the length in front. Null: the agent's own answer. Empty: the agent hangs up, and so it does when this
    // throws. Two connections may call it at the same time.
    public Func<ReadOnlyMemory<byte>, byte[]?>? Answers { get; init; }

    // Every request of every connection, from its type byte on, in the order they came.
    public IReadOnlyList<byte[]> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    // How often it was connected to.
    public int Connections => Volatile.Read(ref _connections);

    private SshPrivateKey[] Keys => [key, .. OtherKeys];

    public override Task<Stream> ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<Stream>(cancellationToken);
        }

        var wire = new MemoryDuplex();
        Interlocked.Increment(ref _connections);
        _ = Task.Run(() => ServeAsync(wire.Second), CancellationToken.None);
        return Task.FromResult<Stream>(wire.First);
    }

    // Ends when the client has left, and hangs up on one that sends no message.
    private async Task ServeAsync(MemoryDuplexStream stream)
    {
        await using (stream.ConfigureAwait(false))
        {
            byte[] prefix = new byte[sizeof(uint)];
            try
            {
                while (true)
                {
                    await stream.ReadExactlyAsync(prefix).ConfigureAwait(false);
                    byte[] request = new byte[BinaryPrimitives.ReadUInt32BigEndian(prefix)];
                    await stream.ReadExactlyAsync(request).ConfigureAwait(false);
                    lock (_gate)
                    {
                        _requests.Add(request);
                    }

                    byte[] answer = Answers?.Invoke(request) ?? Answer(request);
                    if (request is [SignRequest, ..])
                    {
                        await SignsAfter.ConfigureAwait(false);
                    }

                    if (answer.Length == 0)
                    {
                        return;
                    }

                    BinaryPrimitives.WriteInt32BigEndian(prefix, answer.Length);
                    await stream.WriteAsync((byte[])[.. prefix, .. answer]).ConfigureAwait(false);
                }
            }
            catch (Exception e) when (e is IOException or RemoteException or ObjectDisposedException)
            {
                // The end of the stream is one of these too.
            }
        }
    }

    private byte[] Answer(byte[] request)
    {
        var reader = new WireReader(request, "The request to the agent");
        using var answer = new WireBuffer();
        switch (reader.ReadByte())
        {
            case RequestIdentities:
                List(answer);
                break;
            case SignRequest when Sign(ref reader) is { } signature:
                answer.WriteByte(SignResponse);
                answer.WriteString(signature);
                break;
            case Extension:
                answer.WriteByte(Success);
                break;
            default:
                answer.WriteByte(Failure);
                break;
        }

        return answer.Span.ToArray();
    }

    // Each identity is its blob and a comment.
    private void List(WireBuffer answer)
    {
        ReadOnlyMemory<byte>[] blobs =
        [
            .. Certificates.Select(static certificate => certificate.Blob),
            .. Keys.Select(static held => held.PublicKey.Blob),
        ];
        answer.WriteByte(IdentitiesAnswer);
        answer.WriteUInt32((uint)blobs.Length);
        foreach (ReadOnlyMemory<byte> blob in blobs)
        {
            answer.WriteString(blob.Span);
            answer.WriteText(Comment);
        }
    }

    // Null when the request names an identity that is not here or a signature that its key does not make.
    private byte[]? Sign(ref WireReader reader)
    {
        SshPrivateKey? signer = SignerOf(reader.ReadString());
        ReadOnlySpan<byte> data = reader.ReadString();
        uint flags = reader.ReadUInt32();
        if (signer is null)
        {
            return null;
        }

        IReadOnlyList<SshSignatureAlgorithm> algorithms = signer.PublicKey.SignatureAlgorithms;
        SshSignatureAlgorithm? algorithm =
            algorithms.Count == 1 ? algorithms[0]
            : (flags & RsaSha512Flag) != 0 ? SshSignatureAlgorithm.RsaSha512
            : (flags & RsaSha256Flag) != 0 ? SshSignatureAlgorithm.RsaSha256
            : null;
        return algorithm is { } chosen ? signer.Sign(chosen, data) : null;
    }

    private SshPrivateKey? SignerOf(ReadOnlySpan<byte> identity)
    {
        foreach (SshCertificate certificate in Certificates)
        {
            if (certificate.Blob.Span.SequenceEqual(identity))
            {
                return Array.Find(Keys, held => held.PublicKey.Equals(certificate.Key));
            }
        }

        foreach (SshPrivateKey held in Keys)
        {
            if (held.PublicKey.Blob.Span.SequenceEqual(identity))
            {
                return held;
            }
        }

        return null;
    }
}
