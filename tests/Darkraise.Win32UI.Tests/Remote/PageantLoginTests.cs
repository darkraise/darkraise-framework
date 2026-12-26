using System.Diagnostics.CodeAnalysis;
using System.IO.MemoryMappedFiles;
using Darkraise.Remote;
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
        var pageant = new PageantConnector(static () => [], static () => 42, (_, mapping) => Answer(agent, mapping))
        {
            Turn = new PageantTurn(),
        };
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

    // The question of a login that was given up stays on the screen. The next login is not to wait for it, for the server gives
    // it no more time than the agent would have.
    [Fact(Timeout = Limit)]
    public async Task A_login_behind_an_open_question_goes_on_with_its_next_method_at_once()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var agent = new ScriptedAgent(PeerKeys.Ed25519User);
        await using var firstPeer = new SshServerPeer();
        await using var secondPeer = new SshServerPeer();
        using var question = new HeldExchange(token);
        var pageant = new PageantConnector(
            static () => [],
            static () => 42,
            (_, mapping) =>
            {
                int result = Answer(agent, mapping);
                if (agent.Requests[^1][0] == 13)
                {
                    question.Hold();
                }

                return result;
            }
        )
        {
            Turn = new PageantTurn(),
        };
        using var password = RemoteSecret.FromText("password");
        SshConnectionOptions To(SshServerPeer peer) =>
            new("host.example", "user")
            {
                Route = peer.Route,
                HostKeyVerifier = new AcceptAll(),
                Authentication = [new SshAgentAuthentication(pageant), new SshPasswordAuthentication(password)],
            };
        using var leaving = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task<SshConnection> givenUp = SshConnection.ConnectAsync(To(firstPeer), leaving.Token);
        await question.Begun;
        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => givenUp);

        await using SshConnection connection = await SshConnection
            .ConnectAsync(To(secondPeer), token)
            .WaitAsync(TimeSpan.FromSeconds(10), token);

        Assert.False(question.IsReleased);
        Assert.Equal(
            [SshAuthenticationOutcome.NotTried, SshAuthenticationOutcome.Accepted],
            connection.Info.AuthenticationAttempts.Select(static attempt => attempt.Outcome)
        );
        Assert.Contains(
            "Pageant still waits for its user.",
            connection.Info.AuthenticationAttempts[0].WhyNotTried,
            StringComparison.Ordinal
        );
    }

    // What Pageant does with a request in the shared memory of that name, with the answer of the scripted agent.
    private static int Answer(ScriptedAgent agent, string mappingName)
    {
        using MemoryMappedFile mapping = MemoryMappedFile.OpenExisting(mappingName, MemoryMappedFileRights.ReadWrite);
        using MemoryMappedViewStream view = mapping.CreateViewStream(0, 0, MemoryMappedFileAccess.ReadWrite);
        using Stream wire = agent.ConnectAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult();
        byte[] request = ReadMessage(view);
        wire.WriteAsync(request, TestContext.Current.CancellationToken).AsTask().GetAwaiter().GetResult();
        byte[] answer = ReadMessage(wire);
        view.Position = 0;
        view.Write(answer);
        return 0;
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
