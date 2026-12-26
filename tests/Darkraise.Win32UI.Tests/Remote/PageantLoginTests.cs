using System.Diagnostics.CodeAnalysis;
using System.IO.MemoryMappedFiles;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// Logins at the scripted server with a key that Pageant holds. The scripted agent answers in the place of its window.
public sealed class PageantLoginTests
{
    // Milliseconds; far more than a login takes, so that one that hangs fails its test.
    private const int Limit = 30_000;

    [Fact(Timeout = Limit)]
    public async Task A_key_of_Pageants_window_logs_in()
    {
        var agent = new ScriptedAgent(PeerKeys.Ed25519User);
        await using var peer = new SshServerPeer();
        var pageant = new PageantConnector(static () => [], static () => 42, (_, mapping) => Answer(agent, mapping));
        var options = new SshConnectionOptions("host.example", "user")
        {
            Route = peer.Route,
            HostKeyVerifier = new AcceptAll(),
            Authentication = [new SshAgentAuthentication(pageant)],
        };

        await using SshConnection connection = await SshConnection.ConnectAsync(options, TestContext.Current.CancellationToken);

        SshAuthenticationAttempt attempt = Assert.Single(connection.Info.AuthenticationAttempts);
        Assert.Equal(SshAuthenticationOutcome.Accepted, attempt.Outcome);
        Assert.Equal(PeerKeys.Ed25519User.PublicKey.Fingerprint, attempt.KeyFingerprint);
        Assert.Contains(agent.Requests, static request => request[0] == 13);
    }

    // What Pageant does with a request in the shared memory of that name, with the answer of the scripted agent.
    private static bool Answer(ScriptedAgent agent, string mappingName)
    {
        using MemoryMappedFile mapping = MemoryMappedFile.OpenExisting(mappingName, MemoryMappedFileRights.ReadWrite);
        using MemoryMappedViewStream view = mapping.CreateViewStream(0, 0, MemoryMappedFileAccess.ReadWrite);
        using Stream wire = agent.ConnectAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult();
        byte[] request = ReadMessage(view);
        wire.WriteAsync(request, TestContext.Current.CancellationToken).AsTask().GetAwaiter().GetResult();
        byte[] answer = ReadMessage(wire);
        view.Position = 0;
        view.Write(answer);
        return true;
    }

    private static byte[] ReadMessage(Stream stream)
    {
        byte[] prefix = new byte[4];
        stream.ReadExactlyAsync(prefix, TestContext.Current.CancellationToken).AsTask().GetAwaiter().GetResult();
        byte[] body = new byte[System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(prefix)];
        stream.ReadExactlyAsync(body, TestContext.Current.CancellationToken).AsTask().GetAwaiter().GetResult();
        return [.. prefix, .. body];
    }

    [Experimental("DRREMOTE001")]
    private sealed class AcceptAll : IHostKeyVerifier
    {
        public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(HostKeyDecision.Accept);
    }
}
