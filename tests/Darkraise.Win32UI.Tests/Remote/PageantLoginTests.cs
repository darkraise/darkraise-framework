using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// Logins at the scripted server with a key that Pageant holds, and Pageant forwarded to it. The scripted agent answers in the
// place of Pageant.
public sealed class PageantLoginTests
{
    // Milliseconds; far more than a login takes, so that one that hangs fails its test.
    private const int Limit = 30_000;

    [Fact(Timeout = Limit)]
    public async Task A_key_of_Pageants_pipe_logs_in()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var agent = new ScriptedAgent(PeerKeys.Ed25519User);
        string name = FakePageant.NewPipeName();
        await using NamedPipeServerStream pipe = FakePageant.Serve(name);
        Task serving = ScriptedPageant.ServeAsync(pipe, agent);
        var pageant = new PageantConnector(
            () => [name],
            static () => throw new InvalidOperationException("The window was looked for."),
            static (_, _) => throw new InvalidOperationException("The window was asked.")
        );
        await using var peer = new SshServerPeer();

        await using (
            SshConnection connection = await SshConnection.ConnectAsync(
                PeerLogin.To(peer.Route, new SshAgentAuthentication(pageant)),
                token
            )
        )
        {
            AssertLoggedInWithTheKey(connection);
        }

        // It is bound first, and then all goes over the one connection.
        await serving.WaitAsync(token);
        Assert.Equal(
            [ScriptedPageant.Bind, ScriptedPageant.List, ScriptedPageant.Sign],
            agent.Requests.Select(static request => request[0])
        );
    }

    [Fact(Timeout = Limit)]
    public async Task A_key_of_Pageants_window_logs_in()
    {
        var pageant = new ScriptedPageant(new ScriptedAgent(PeerKeys.Ed25519User));
        await using var peer = new SshServerPeer();

        await using SshConnection connection = await SshConnection.ConnectAsync(
            PeerLogin.To(peer.Route, new SshAgentAuthentication(pageant.Connector)),
            TestContext.Current.CancellationToken
        );

        AssertLoggedInWithTheKey(connection);
        Assert.Equal(
            [ScriptedPageant.Bind, ScriptedPageant.List, ScriptedPageant.Sign],
            pageant.Asked.Select(static asked => asked.Kind)
        );
    }

    // A Pageant that does not know the binding may give 0 for it, and one may end in the middle of it. Neither is asked to bind
    // a second time.
    [Theory(Timeout = Limit)]
    [InlineData(-1)]
    [InlineData(1400)]
    public async Task A_window_without_an_answer_to_the_binding_still_logs_in(int result)
    {
        var agent = new ScriptedAgent(PeerKeys.Ed25519User);
        var pageant = new ScriptedPageant(agent) { Refuses = kind => kind == ScriptedPageant.Bind ? result : 0 };
        await using var peer = new SshServerPeer();

        await using SshConnection connection = await SshConnection.ConnectAsync(
            PeerLogin.To(peer.Route, new SshAgentAuthentication(pageant.Connector)),
            TestContext.Current.CancellationToken
        );

        AssertLoggedInWithTheKey(connection);
        Assert.Equal(1, pageant.Count(ScriptedPageant.Bind));
        Assert.Equal([ScriptedPageant.List, ScriptedPageant.Sign], agent.Requests.Select(static request => request[0]));
    }

    [Fact(Timeout = Limit)]
    public async Task A_Pageant_that_ends_between_the_list_and_the_signature_costs_its_method_alone()
    {
        ScriptedPageant? pageant = null;
        pageant = new ScriptedPageant(new ScriptedAgent(PeerKeys.Ed25519User))
        {
            Refuses = kind =>
            {
                if (kind == ScriptedPageant.List)
                {
                    pageant!.Window = 0;
                }

                return 0;
            },
        };
        using var password = RemoteSecret.FromText("password");
        await using var peer = new SshServerPeer();

        await using SshConnection connection = await SshConnection.ConnectAsync(
            PeerLogin.To(peer.Route, new SshAgentAuthentication(pageant.Connector), new SshPasswordAuthentication(password)),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, pageant.Count(ScriptedPageant.Sign));
        SshAuthenticationAttempt[] attempts = [.. connection.Info.AuthenticationAttempts];
        Assert.Equal(2, attempts.Length);
        Assert.NotEqual(SshAuthenticationOutcome.Accepted, attempts[0].Outcome);
        Assert.Contains("No Pageant answers for this user.", attempts[0].WhyNotTried, StringComparison.Ordinal);
        Assert.Equal(("password", SshAuthenticationOutcome.Accepted), (attempts[1].Method, attempts[1].Outcome));
    }

    [Fact(Timeout = Limit)]
    public async Task A_Pageant_that_was_started_again_after_the_list_signs()
    {
        ScriptedPageant? pageant = null;
        pageant = new ScriptedPageant(new ScriptedAgent(PeerKeys.Ed25519User))
        {
            Refuses = kind =>
            {
                if (kind == ScriptedPageant.List)
                {
                    pageant!.Window = 43;
                }

                return 0;
            },
        };
        await using var peer = new SshServerPeer();

        await using SshConnection connection = await SshConnection.ConnectAsync(
            PeerLogin.To(peer.Route, new SshAgentAuthentication(pageant.Connector)),
            TestContext.Current.CancellationToken
        );

        AssertLoggedInWithTheKey(connection);
        Assert.Equal([42, 42, 43], pageant.Asked.Select(static asked => (int)asked.Window));
    }

    // The question of a login that was given up stays on the screen. The next login is not to wait for it, for the server gives
    // it no more time than the agent would have.
    [Fact(Timeout = Limit)]
    public async Task A_login_behind_an_open_question_goes_on_with_its_next_method_at_once()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using var firstPeer = new SshServerPeer();
        await using var secondPeer = new SshServerPeer();
        using var question = new HeldExchange(token);
        PageantConnector pageant = new ScriptedPageant(new ScriptedAgent(PeerKeys.Ed25519User))
        {
            Refuses = kind =>
            {
                if (kind == ScriptedPageant.Sign)
                {
                    question.Hold();
                }

                return 0;
            },
        }.Connector;
        using var password = RemoteSecret.FromText("password");
        SshConnectionOptions To(SshServerPeer peer) =>
            PeerLogin.To(peer.Route, new SshAgentAuthentication(pageant), new SshPasswordAuthentication(password));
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

    [Fact(Timeout = Limit)]
    public async Task A_program_on_the_server_lists_the_keys_of_Pageant_and_signs_with_one()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        SshPublicKey key = PeerKeys.Ed25519User.PublicKey;
        var pageant = new ScriptedPageant(new ScriptedAgent(PeerKeys.Ed25519User));
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshConnection.ConnectAsync(
            PeerLogin.To(peer.Route, new SshAgentAuthentication(pageant.Connector)),
            token
        );
        await using SshShell shell = await connection.OpenShellAsync(
            new SshShellOptions { ForwardAgent = pageant.Connector },
            token
        );
        byte[] data = [1, 2, 3, 4];

        (byte[] keys, byte[] signature) = await PeerLogin.AskForwardedAgentAsync(peer, key, data);

        // SSH_AGENT_IDENTITIES_ANSWER with one key, and SSH_AGENT_SIGN_RESPONSE with the signature as a string.
        Assert.Equal([12, 0, 0, 0, 1, .. FakePageant.WithLength(key.Blob.Span)], keys[..(5 + 4 + key.Blob.Length)]);
        Assert.Equal(14, signature[0]);
        Assert.True(key.Verify(SshSignatureAlgorithm.Ed25519, data, signature.AsSpan(5)), "The signature does not hold.");
    }

    [Fact(Timeout = Limit)]
    public async Task One_connector_serves_the_jump_host_and_the_host_at_every_reconnect()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var pageant = new ScriptedPageant(new ScriptedAgent(PeerKeys.Ed25519User));
        await using var way = new JumpWay();
        SshConnectionOptions jump = PeerLogin.To(way, new SshAgentAuthentication(pageant.Connector));
        jump.Host = "jump.example";
        SshConnectionOptions options = PeerLogin.To(new SshJumpRoute(jump), new SshAgentAuthentication(pageant.Connector));
        var policy = new SshReconnectPolicy { FirstDelay = TimeSpan.FromMilliseconds(1) };
        await using SshReconnectingConnection connection = await SshReconnectingConnection.ConnectAsync(options, policy, token);
        SshConnection first = connection.Current!;
        AssertLoggedInWithTheKey(first);
        Assert.Equal(2, pageant.Count(ScriptedPageant.Sign));

        way.CutLast();
        await SerialTestPort.EventuallyAsync(() => connection.Current is { } current && current != first);

        AssertLoggedInWithTheKey(connection.Current!);
        Assert.Equal(2, way.Connects);
        Assert.Equal(4, pageant.Count(ScriptedPageant.Sign));
    }

    private static void AssertLoggedInWithTheKey(SshConnection connection)
    {
        SshAuthenticationAttempt attempt = Assert.Single(connection.Info.AuthenticationAttempts);
        Assert.Equal(SshAuthenticationOutcome.Accepted, attempt.Outcome);
        Assert.Equal(PeerKeys.Ed25519User.PublicKey.Fingerprint, attempt.KeyFingerprint);
    }

    // The way to a jump host that takes any number of connects, each to a new one with a new host behind it. A scripted server
    // takes one connection. All of them want the key.
    [Experimental("DRREMOTE001")]
    private sealed class JumpWay : ConnectionRoute, IAsyncDisposable
    {
        private readonly ConcurrentStack<(SshServerPeer Jump, SshServerPeer Host)> _servers = new();

        public int Connects => _servers.Count;

        public override Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default)
        {
            var host = new SshServerPeer(new SshServerPeerOptions { Methods = ["publickey"] });
            var jump = new SshServerPeer(
                new SshServerPeerOptions
                {
                    HostKeys = [PeerKeys.OtherEd25519Host],
                    Methods = ["publickey"],
                    Program = session => host.ServeAsync(new PeerTunnel(session), CancellationToken.None),
                }
            );
            _servers.Push((jump, host));
            return jump.Route.OpenAsync(request, cancellationToken);
        }

        // The network behind the jump host breaks.
        public void CutLast()
        {
            Assert.True(_servers.TryPeek(out (SshServerPeer Jump, SshServerPeer Host) last));
            last.Host.Cut();
        }

        public async ValueTask DisposeAsync()
        {
            foreach ((SshServerPeer jump, SshServerPeer host) in _servers)
            {
                await host.DisposeAsync();
                await jump.DisposeAsync();
            }
        }
    }
}
