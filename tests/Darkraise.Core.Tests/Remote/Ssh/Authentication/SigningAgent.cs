using System.Buffers.Binary;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Tests.Remote.Ssh.Agent;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// An agent that holds keys and signs with them (RFC 9987). Each connect finds a new stream to it, as each connection to a real
// one is.
internal sealed class SigningAgent(params SshPrivateKey[] keys)
{
    private readonly List<AgentStream> _streams = [];

    // The answer to a request for a signature in place of the agent's own, or null for that one. It gets the key's name
    // (LoginKeys).
    public Func<string, byte[]?>? InsteadOfSigning { get; init; }

    public SshAgentConnector Connector =>
        new StubConnector(_ =>
        {
            var stream = new AgentStream(Answer);
            _streams.Add(stream);
            return Task.FromResult<Stream>(stream);
        });

    // Completes when every connection to the agent was given up.
    public Task Closed => Task.WhenAll(_streams.Select(stream => stream.Closed));

    public int Connections => _streams.Count;

    // The list of its keys, for request 11, or a signature, for request 13.
    public byte[] Answer(byte[] request)
    {
        if (request[0] == 11)
        {
            return ListOf(keys.Select(key => key.PublicKey.Blob.ToArray()));
        }

        Assert.Equal(13, (int)request[0]);
        ReadOnlySpan<byte> rest = request.AsSpan(1);
        byte[] blob = Next(ref rest);
        byte[] data = Next(ref rest);
        uint flags = BinaryPrimitives.ReadUInt32BigEndian(rest);
        SshPrivateKey key = keys.Single(held => held.PublicKey.Blob.Span.SequenceEqual(blob));
        SshSignatureAlgorithm algorithm = flags switch
        {
            // An RSA key has three algorithms, and without a flag an agent takes the oldest.
            0 when key.PublicKey.SignatureAlgorithms.Contains(SshSignatureAlgorithm.RsaSha1) => SshSignatureAlgorithm.RsaSha1,
            0 => key.PublicKey.SignatureAlgorithms.Single(),
            2 => SshSignatureAlgorithm.RsaSha256,
            _ => SshSignatureAlgorithm.RsaSha512,
        };
        return InsteadOfSigning?.Invoke(LoginKeys.NameOf(blob)) ?? [14, .. Field(key.Sign(algorithm, data))];
    }

    public static byte[] ListOf(IEnumerable<byte[]> blobs)
    {
        byte[][] all = [.. blobs];
        return [12, .. Number((uint)all.Length), .. all.SelectMany(blob => (byte[])[.. Field(blob), .. Field("a comment")])];
    }

    private static byte[] Next(ref ReadOnlySpan<byte> rest)
    {
        int length = BinaryPrimitives.ReadInt32BigEndian(rest);
        byte[] field = rest.Slice(4, length).ToArray();
        rest = rest[(4 + length)..];
        return field;
    }
}
