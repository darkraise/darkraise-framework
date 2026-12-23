using System.Buffers.Binary;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>remote-ssh-agent-messages</c> target: two selector bytes, then what an SSH agent sends (RFC 9987), each message
/// with its length in front. With an even first byte the client asks for the agent's keys, then for a signature of every kind
/// that the first of them can make. With an odd one it asks for signatures alone, with an RSA key of the target. The
/// second byte is the most bytes that one read of the stream returns, 0 for no limit.
/// </summary>
/// <remarks>
/// A refusal and a signature of another algorithm are whole answers, so the target asks on after them as a login does. Any
/// other failure ends the run, because the client has closed the stream.
/// </remarks>
public static class RemoteAgentTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the client connects.</summary>
    public const int MaxInputBytes = 1_048_576;

    // The largest request is the buffer for an answer at RemoteLimits' own cap. The most heap goes to a list of as many keys
    // as that allows with every blob broken: two exceptions for each, a few megabytes in all.
    private const long MaxRequest = 262_144;

    // A login tries few keys, and a list may hold thousands.
    private const int MaxKeys = 16;

    public static FuzzTarget Target { get; } =
        new(
            "remote-ssh-agent-messages",
            [RemoteRun.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/RemoteAgentTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PostgresMessagesTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/SqlServerTokensTarget.cs",
                "src/Darkraise/Remote/Ssh/Agent",
                "src/Darkraise/Remote/Ssh/Keys",
                .. RemoteRun.SharedSources,
            ],
            RemoteRun.Budgets(MaxRequest),
            null,
            false,
            Run,
            RemoteRun.IsExpected
        );

    // The stream completes every read at once, so the awaits below finish on the oracle's thread.
    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length < 2 || input.Length - 2 > MaxInputBytes)
        {
            return;
        }

        RemoteRun.Counted(() => AskAsync(input.Span[0], input.Span[1], input[2..], context).GetAwaiter().GetResult());
    }

    private static async Task AskAsync(byte selector, byte readSize, ReadOnlyMemory<byte> agent, FuzzContext context)
    {
        CancellationToken cancellation = context.CancellationToken;
        var stream = new ChunkedServerStream(new FuzzServerStream(agent), readSize == 0 ? int.MaxValue : readSize);
        await using SshAgentClient client = await SshAgentClient.ConnectAsync(
            new Connector(stream),
            RemoteLimits.Default,
            cancellation
        );
        IReadOnlyList<SshAgentIdentity> identities =
            selector % 2 == 0 ? await client.GetIdentitiesAsync(cancellation) : [.. Enumerable.Repeat(RsaIdentity(), MaxKeys)];
        context.MarkIdentifyDone();
        if (identities.Count > RemoteLimits.Default.MaxAgentIdentities)
        {
            throw new InvalidOperationException("The client lists more keys than its limit allows.");
        }

        byte[] data = "data to sign"u8.ToArray();
        foreach (SshAgentIdentity identity in identities.Take(MaxKeys))
        {
            foreach (SshSignatureAlgorithm algorithm in identity.Key.SignatureAlgorithms)
            {
                try
                {
                    Check(await client.SignAsync(identity, algorithm, data, cancellation), algorithm);
                }
                catch (SshAgentException e) when (e.Reason != SshAgentError.Unavailable)
                {
                    // The next request shows whether the client closed the stream.
                }
            }
        }
    }

    // What the client promises of a signature it returns: the name in front is that of the algorithm asked for.
    private static void Check(ReadOnlySpan<byte> signature, SshSignatureAlgorithm algorithm)
    {
        ReadOnlySpan<byte> name = Encoding.ASCII.GetBytes(SshSignatureAlgorithms.NameOf(algorithm));
        if (
            signature.Length < sizeof(int) + name.Length
            || BinaryPrimitives.ReadInt32BigEndian(signature) != name.Length
            || !signature.Slice(sizeof(int), name.Length).SequenceEqual(name)
        )
        {
            throw new InvalidOperationException("The client returned a signature of another algorithm.");
        }
    }

    // An RSA key makes two kinds of signature. The number is no modulus of a real key, which nothing here notices.
    private static SshAgentIdentity RsaIdentity()
    {
        byte[] modulus = new byte[128];
        modulus.AsSpan().Fill(0xFF);
        using var blob = new WireBuffer();
        blob.WriteText("ssh-rsa");
        blob.WriteUnsignedMpint([1, 0, 1]);
        blob.WriteUnsignedMpint(modulus);
        return new SshAgentIdentity(SshPublicKey.FromBlob(blob.Span), "");
    }

    private sealed class Connector(Stream stream) : SshAgentConnector
    {
        public override Task<Stream> ConnectAsync(CancellationToken cancellationToken = default) => Task.FromResult(stream);
    }
}
