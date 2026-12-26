using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.IO.MemoryMappedFiles;
using System.IO.Pipes;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// Pageant with the keys of a scripted agent, reached by its window alone. The memory of an exchange is real, the window is not.
[Experimental("DRREMOTE001")]
internal sealed class ScriptedPageant
{
    public const byte List = 11;
    public const byte Sign = 13;
    public const byte Bind = 27;

    private readonly ConcurrentQueue<(nint Window, byte Kind)> _asked = new();

    public ScriptedPageant(ScriptedAgent agent) =>
        Connector = new PageantConnector(
            static () => [],
            () => Window,
            (window, mapping) =>
            {
                byte kind = KindOf(mapping);
                _asked.Enqueue((window, kind));
                int result = Refuses?.Invoke(kind) ?? 0;
                return result != 0 ? result : Answer(agent, mapping);
            }
        )
        {
            Turn = new PageantTurn(),
        };

    public PageantConnector Connector { get; }

    // Zero: Pageant does not run. Another number is another Pageant.
    public nint Window { get; set; } = 42;

    // Gets the type of a request before the agent does. What is not 0 is the result of PageantWindow.Send, and no answer is there.
    public Func<byte, int>? Refuses { get; init; }

    // Which window got a request of which type, in their order.
    public IReadOnlyList<(nint Window, byte Kind)> Asked => [.. _asked];

    public int Count(byte kind) => _asked.Count(asked => asked.Kind == kind);

    // The type of the request in the shared memory of that name.
    public static byte KindOf(string mappingName)
    {
        using MemoryMappedFile mapping = MemoryMappedFile.OpenExisting(mappingName, MemoryMappedFileRights.Read);
        using MemoryMappedViewAccessor view = mapping.CreateViewAccessor(0, 5, MemoryMappedFileAccess.Read);
        return view.ReadByte(4);
    }

    // What Pageant does with a request in the shared memory of that name, with the answer of the scripted agent.
    public static int Answer(ScriptedAgent agent, string mappingName)
    {
        using MemoryMappedFile mapping = MemoryMappedFile.OpenExisting(mappingName, MemoryMappedFileRights.ReadWrite);
        using MemoryMappedViewStream view = mapping.CreateViewStream(0, 0, MemoryMappedFileAccess.ReadWrite);
        using Stream wire = agent.ConnectAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult();
        byte[] request = ReadMessageAsync(view).GetAwaiter().GetResult();
        wire.WriteAsync(request, TestContext.Current.CancellationToken).AsTask().GetAwaiter().GetResult();
        byte[] answer = ReadMessageAsync(wire).GetAwaiter().GetResult();
        view.Position = 0;
        view.Write(answer);
        return 0;
    }

    // Serves one client of a pipe with the answers of the scripted agent, until it hangs up.
    public static async Task ServeAsync(NamedPipeServerStream pipe, ScriptedAgent agent)
    {
        await pipe.WaitForConnectionAsync(TestContext.Current.CancellationToken);
        await using Stream wire = await agent.ConnectAsync(TestContext.Current.CancellationToken);
        while (true)
        {
            byte[] request;
            try
            {
                request = await ReadMessageAsync(pipe);
            }
            catch (IOException)
            {
                // The client has left, which is the end of its stream or a broken pipe.
                return;
            }

            await wire.WriteAsync(request, TestContext.Current.CancellationToken);
            await pipe.WriteAsync(await ReadMessageAsync(wire), TestContext.Current.CancellationToken);
        }
    }

    // A message of the agent protocol, its length in front.
    public static async Task<byte[]> ReadMessageAsync(Stream stream)
    {
        byte[] prefix = new byte[4];
        await stream.ReadExactlyAsync(prefix, TestContext.Current.CancellationToken);
        byte[] body = new byte[BinaryPrimitives.ReadInt32BigEndian(prefix)];
        await stream.ReadExactlyAsync(body, TestContext.Current.CancellationToken);
        return [.. prefix, .. body];
    }
}

// Logins at the scripted servers, whose user is "user" with the password "password".
[Experimental("DRREMOTE001")]
internal static class PeerLogin
{
    public static SshConnectionOptions To(ConnectionRoute route, params SshAuthenticationMethod[] methods) =>
        new("host.example", "user", new AcceptAll()) { Route = route, Authentication = [.. methods] };

    // A program on the server that asks the forwarded agent for its keys and then for a signature with `key`. It returns the two
    // answers, each from its type byte on.
    public static async Task<(byte[] Keys, byte[] Signature)> AskForwardedAgentAsync(
        SshServerPeer peer,
        SshPublicKey key,
        byte[] data
    )
    {
        byte[] keys = [];
        byte[] signature = [];
        bool isOpened = await peer.OpenAsync(
            "auth-agent@openssh.com",
            ReadOnlyMemory<byte>.Empty,
            async session =>
            {
                keys = await AskAsync(session, [ScriptedPageant.List]);
                signature = await AskAsync(
                    session,
                    [
                        ScriptedPageant.Sign,
                        .. FakePageant.WithLength(key.Blob.Span),
                        .. FakePageant.WithLength(data),
                        .. (byte[])[0, 0, 0, 0],
                    ]
                );
            },
            TestContext.Current.CancellationToken
        );
        Assert.True(isOpened, "The client has refused the channel to its agent.");
        return (keys, signature);
    }

    private static async Task<byte[]> AskAsync(PeerSession session, byte[] request)
    {
        await session.Output.WriteAsync(FakePageant.WithLength(request), TestContext.Current.CancellationToken);
        return (await ScriptedPageant.ReadMessageAsync(session.Input))[4..];
    }

    private sealed class AcceptAll : IHostKeyVerifier
    {
        public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(HostKeyDecision.Accept);

        public ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(
            RemoteEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<IReadOnlyList<string>>([]);
    }
}
