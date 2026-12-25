using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Testing;

// An SSH agent in memory that holds one key (RFC 9987). It lists the key, signs with it, says yes to every extension and no to
// anything else, and keeps what it was asked. It serves any number of connections at once and is there for as long as the test
// is, so nobody disposes of it.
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

    private readonly Lock _gate = new();
    private readonly List<byte[]> _requests = [];
    private int _connections;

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

                    using WireBuffer answer = Answer(request);
                    BinaryPrimitives.WriteInt32BigEndian(prefix, answer.Length);
                    await stream.WriteAsync((byte[])[.. prefix, .. answer.Span]).ConfigureAwait(false);
                }
            }
            catch (Exception e) when (e is IOException or RemoteException or ObjectDisposedException)
            {
                // The end of the stream is one of these too.
            }
        }
    }

    private WireBuffer Answer(byte[] request)
    {
        var reader = new WireReader(request, "The request to the agent");
        var answer = new WireBuffer();
        switch (reader.ReadByte())
        {
            case RequestIdentities:
                answer.WriteByte(IdentitiesAnswer);
                answer.WriteUInt32(1);
                answer.WriteString(key.PublicKey.Blob.Span);
                answer.WriteText("the scripted agent's key");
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

        return answer;
    }

    // Null when the request names another key or a signature that this one does not make.
    private byte[]? Sign(ref WireReader reader)
    {
        bool isKey = reader.ReadString().SequenceEqual(key.PublicKey.Blob.Span);
        ReadOnlySpan<byte> data = reader.ReadString();
        uint flags = reader.ReadUInt32();
        IReadOnlyList<SshSignatureAlgorithm> algorithms = key.PublicKey.SignatureAlgorithms;
        SshSignatureAlgorithm? algorithm =
            algorithms.Count == 1 ? algorithms[0]
            : (flags & RsaSha512Flag) != 0 ? SshSignatureAlgorithm.RsaSha512
            : (flags & RsaSha256Flag) != 0 ? SshSignatureAlgorithm.RsaSha256
            : null;
        return isKey && algorithm is { } chosen ? key.Sign(chosen, data) : null;
    }
}
