using System.Buffers.Binary;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>remote-ssh-agent-messages</c> target: two selector bytes, then what an SSH agent sends (RFC 9987), each message
/// with its length in front. With an even first byte the client asks for the agent's keys, then for a signature of every kind
/// that the first of them can make. With an odd one it asks for signatures alone, with an RSA key of the target. When its
/// second bit is set, the first message is the answer to the binding of the connection, as in a login. The second byte is the
/// most bytes that one read of the stream returns, 0 for no limit.
/// </summary>
/// <remarks>
/// A refusal and a signature of another algorithm are whole answers, so the target asks on after them as a login does. Any
/// other failure ends the run, because the client has closed the stream. An agent that breaks off in the binding is connected to
/// once more, and says the same bytes again.
/// </remarks>
public static class RemoteAgentTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the client connects.</summary>
    public const int MaxInputBytes = 1_048_576;

    // The largest request is the buffer for a message at RemoteLimits' own cap, with its length in front when it goes to the
    // agent. The most heap goes to a list of as many keys as that allows with every blob broken: two exceptions for each, a few
    // megabytes in all.
    private const long MaxRequest = 262_148;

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
        var connector = new Connector(agent, readSize == 0 ? int.MaxValue : readSize);
        await using SshAgentClient client =
            (selector & 2) == 0
                ? await SshAgentClient.ConnectAsync(connector, RemoteLimits.Default, cancellation)
                : await BindAsync(connector, agent, cancellation);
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

    // The host's key, the session and the signature are anything: the agent alone would check them.
    private static async Task<SshAgentClient> BindAsync(
        Connector connector,
        ReadOnlyMemory<byte> agent,
        CancellationToken cancellation
    )
    {
        byte[] hostKey = [1];
        byte[] sessionId = [2];
        byte[] signature = [3];
        (Stream stream, bool isBound) = await SshAgentBinding.OpenAsync(
            connector,
            hostKey,
            sessionId,
            signature,
            forwarding: false,
            RemoteLimits.Default,
            cancellation
        );
        return isBound == SaysYes(agent.Span)
            ? SshAgentClient.Over(stream, RemoteLimits.Default)
            : throw new InvalidOperationException("The connection is not what the agent has said of it.");
    }

    // A whole message that is a success, or that wraps one, as Windows' agent does.
    private static bool SaysYes(ReadOnlySpan<byte> agent)
    {
        if (!BinaryPrimitives.TryReadUInt32BigEndian(agent, out uint length))
        {
            return false;
        }

        ReadOnlySpan<byte> sent = agent[sizeof(uint)..];
        if (length > sent.Length || length > RemoteLimits.Default.MaxAgentMessageLength)
        {
            return false;
        }

        ReadOnlySpan<byte> answer = sent[..(int)length];
        return answer is [6, ..] or [0, 0, 0, 1, 6];
    }

    // What the client promises of a signature it returns: the name in front is that of the algorithm asked for, or the one that
    // an agent has for the same key behind a browser's interface.
    private static void Check(ReadOnlySpan<byte> signature, SshSignatureAlgorithm algorithm)
    {
        if (
            !IsNamed(signature, SshSignatureAlgorithms.NameOf(algorithm))
            && (
                algorithm != SshSignatureAlgorithm.SecurityKeyEcdsaNistP256
                || !IsNamed(signature, "webauthn-sk-ecdsa-sha2-nistp256@openssh.com")
            )
        )
        {
            throw new InvalidOperationException("The client returned a signature of another algorithm.");
        }
    }

    private static bool IsNamed(ReadOnlySpan<byte> signature, string name) =>
        signature.Length >= sizeof(int) + name.Length
        && BinaryPrimitives.ReadInt32BigEndian(signature) == name.Length
        && signature.Slice(sizeof(int), name.Length).SequenceEqual(Encoding.ASCII.GetBytes(name));

    // An RSA key makes three kinds of signature. The number is no modulus of a real key, which nothing here notices.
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

    // Every connection has the agent's bytes from the first on.
    private sealed class Connector(ReadOnlyMemory<byte> agent, int readSize) : SshAgentConnector
    {
        public override Task<Stream> ConnectAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream>(new ChunkedServerStream(new FuzzServerStream(agent), readSize));
    }
}
