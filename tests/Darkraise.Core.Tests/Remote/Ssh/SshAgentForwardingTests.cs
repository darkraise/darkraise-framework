using System.Buffers.Binary;
using System.Text;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Agent;
using static Darkraise.Tests.Remote.Ssh.Agent.RecordedAgent;

namespace Darkraise.Tests.Remote.Ssh;

// An agent that is forwarded to a server (RFC 9987 section 7), against a scripted server that opens the channels to it. What
// matters most is what the server does not get.
public sealed class SshAgentForwardingTests
{
    private const int Limit = 60_000;

    // The names of OpenSSH, and those of the RFC.
    private const string OpenSshRequest = "auth-agent-req@openssh.com";
    private const string OpenSshChannel = "auth-agent@openssh.com";
    private const string StandardChannel = "agent-connect";

    // Reasons of RFC 4254 section 5.1.
    private const uint Prohibited = 1;
    private const uint ConnectFailed = 2;

    // SSH_AGENTC_REQUEST_IDENTITIES and SSH_AGENT_FAILURE.
    private static readonly byte[] ListKeys = [11];
    private static readonly byte[] No = [5];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory(Timeout = Limit)]
    [InlineData(false, OpenSshRequest)]
    [InlineData(true, "agent-req")]
    public async Task A_shell_asks_for_the_agent_before_anything_else(bool isAnnounced, string expected)
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { AnnouncesAgentForward = isAnnounced });
        await using SshConnection connection = await SshFace.ConnectAsync(peer);

        await using SshShell shell = await connection.OpenShellAsync(
            new SshShellOptions
            {
                Environment = new Dictionary<string, string> { ["LANG"] = "C.UTF-8" },
                ForwardAgent = new ScriptedAgent(PeerKeys.Ed25519User),
            },
            Token
        );

        (string type, bool wantsReply, byte[] body) = await peer.NextRequestAsync();
        Assert.Equal(expected, type);
        Assert.True(wantsReply);
        Assert.Empty(body);
        Assert.Equal("pty-req", (await peer.NextRequestAsync()).Type);
        Assert.Equal("env", (await peer.NextRequestAsync()).Type);
        Assert.Equal("shell", (await peer.NextRequestAsync()).Type);
    }

    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_command_asks_for_the_agent_before_anything_else(bool hasTerminal)
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        var options = new SshCommandOptions
        {
            Terminal = hasTerminal ? new SshTerminalOptions() : null,
            ForwardAgent = new ScriptedAgent(PeerKeys.Ed25519User),
        };

        await using SshCommand command = await connection.StartCommandAsync("git fetch", options, Token);

        Assert.Equal(OpenSshRequest, (await peer.NextRequestAsync()).Type);
        if (hasTerminal)
        {
            Assert.Equal("pty-req", (await peer.NextRequestAsync()).Type);
        }

        Assert.Equal("exec", (await peer.NextRequestAsync()).Type);
    }

    [Fact(Timeout = Limit)]
    public async Task No_agent_is_forwarded_unless_a_session_says_so()
    {
        Assert.Null(new SshShellOptions().ForwardAgent);
        Assert.Null(new SshCommandOptions().ForwardAgent);
        await using var peer = new SshServerPeer(new SshServerPeerOptions { AnnouncesAgentForward = true });
        await using SshConnection connection = await SshFace.ConnectAsync(peer);

        await using SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);

        Assert.Equal("pty-req", (await peer.NextRequestAsync()).Type);
        Assert.Equal("shell", (await peer.NextRequestAsync()).Type);
        Assert.False(await OpenChannel(peer).Over);
        Assert.Equal(Prohibited, await NextRefusalAsync(peer));
    }

    // OpenSSH's server grants the request of the first session alone, and lets the programs of the later ones use the same
    // socket.
    [Fact(Timeout = Limit)]
    public async Task A_session_whose_request_is_refused_goes_on_and_its_agent_is_served()
    {
        var log = new SessionLog();
        var agent = new ScriptedAgent(PeerKeys.Ed25519User);
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Refuses = type => type == OpenSshRequest });
        await using SshConnection connection = await ConnectAsync(peer, options => options.Logger = log);

        SshCommandResult result = await connection.RunCommandAsync("true", new SshCommandOptions { ForwardAgent = agent }, Token);
        Assert.Equal(new TerminalExit(0), result.Exit);
        Assert.Contains(log.Lines, line => line.Level == LogLevel.Debug && Says(line, "refused to forward the agent"));

        await using SshShell shell = await OpenShellAsync(connection, agent);
        AgentChannel channel = OpenChannel(peer);
        Assert.Equal(KeysOf(PeerKeys.Ed25519User), await channel.AskAsync(ListKeys));
        Assert.True(await channel.EndAsync());
        Assert.DoesNotContain(log.Lines, static line => line.Level > LogLevel.Information);
    }

    [Theory(Timeout = Limit)]
    [InlineData(OpenSshChannel)]
    [InlineData(StandardChannel)]
    public async Task A_program_on_the_server_lists_the_keys_and_signs_with_one(string type)
    {
        SshPrivateKey key = PeerKeys.Ed25519User;
        var agent = new ScriptedAgent(key);
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await OpenShellAsync(connection, agent);
        AgentChannel channel = OpenChannel(peer, type);

        Assert.Equal(KeysOf(key), await channel.AskAsync(ListKeys));
        byte[] answer = await channel.AskAsync(SignRequest(key.PublicKey.Blob.ToArray(), DataToSign, flags: 0));

        // SSH_AGENT_SIGN_RESPONSE and the signature as a string.
        Assert.Equal(14, answer[0]);
        Assert.True(key.PublicKey.Verify(SshSignatureAlgorithm.Ed25519, DataToSign, answer.AsSpan(5)), "it does not hold");
        Assert.True(await channel.EndAsync());
        Assert.Equal(1, agent.Connections);
    }

    // What an agent does with the binding: it holds the signature against the key and the session's identifier. Those are of the
    // first key exchange for as long as the connection lasts.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Each_connection_to_the_agent_is_bound_to_the_session_first(bool hasNewKeys)
    {
        var agent = new ScriptedAgent(PeerKeys.Ed25519User);
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await OpenShellAsync(connection, agent);
        if (hasNewKeys)
        {
            await peer.RekeyAsync().WaitAsync(Token);
        }

        AgentChannel first = OpenChannel(peer);
        await first.AskAsync(ListKeys);
        AgentChannel second = OpenChannel(peer);
        await second.AskAsync(ListKeys);

        Assert.Equal(2, agent.Connections);
        IReadOnlyList<byte[]> requests = agent.Requests;
        Assert.Equal(4, requests.Count);
        AssertBinding(requests[0]);
        Assert.Equal(ListKeys, requests[1]);
        Assert.Equal(requests[0], requests[2]);
        Assert.Equal(ListKeys, requests[3]);
        Assert.True(await first.EndAsync());
        Assert.True(await second.EndAsync());

        static void AssertBinding(byte[] request)
        {
            var reader = new WireReader(request, "the binding");
            Assert.Equal(27, reader.ReadByte());
            Assert.Equal("session-bind@openssh.com", reader.ReadText());
            byte[] hostKey = reader.ReadString().ToArray();
            byte[] sessionId = reader.ReadString().ToArray();
            byte[] signature = reader.ReadString().ToArray();
            Assert.Equal(1, reader.ReadByte());
            Assert.True(reader.End);
            SshPublicKey key = PeerKeys.Ed25519Host.PublicKey;
            Assert.Equal(key.Blob.ToArray(), hostKey);
            Assert.NotEmpty(sessionId);
            Assert.True(key.Verify(SshSignatureAlgorithm.Ed25519, sessionId, signature), "the signature does not hold");
        }
    }

    // The server cannot even write, because its channel is not open before that. An agent that says no to the binding serves all
    // the same.
    [Theory(Timeout = Limit)]
    [InlineData(6)]
    [InlineData(5)]
    public async Task Nothing_of_the_server_reaches_the_agent_before_the_binding_has_its_answer(byte answer)
    {
        var stream = new AgentStream();
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await OpenShellAsync(connection, new StubConnector(stream));
        AgentChannel channel = OpenChannel(peer);

        byte[] binding = await stream.ReceiveAsync(Token);
        Assert.Equal(27, binding[0]);
        await peer.CatchUpAsync();
        Assert.False(channel.IsOpen);
        Assert.Equal(Message(binding), stream.Written);

        stream.Send(Message([answer]));
        Task<byte[]> asked = channel.AskAsync(ListKeys);
        Assert.Equal(ListKeys, await stream.ReceiveAsync(Token));
        stream.Send(Message([12, 0, 0, 0, 0]));
        Assert.Equal((byte[])[12, 0, 0, 0, 0], await asked);
        Assert.True(await channel.EndAsync());
    }

    // The numbers of RFC 9987 section 6 and those of its predecessor, and one that nobody uses. 11 and 13 have a row in
    // another test.
    [Theory(Timeout = Limit)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    [InlineData(20)]
    [InlineData(21)]
    [InlineData(22)]
    [InlineData(23)]
    [InlineData(25)]
    [InlineData(26)]
    [InlineData(27)]
    [InlineData(240)]
    public async Task A_request_that_changes_the_agent_does_not_reach_it(byte type) =>
        await RefuseAsync([type, .. Field("a key"), 1, 2, 3]);

    [Theory(Timeout = Limit)]
    [InlineData("add-ppk@putty.projects.tartarus.org")]
    [InlineData("reencrypt@putty.projects.tartarus.org")]
    [InlineData("reencrypt-all@putty.projects.tartarus.org")]
    [InlineData("list-extended@putty.projects.tartarus.org")]
    [InlineData("SESSION-BIND@openssh.com")]
    [InlineData("session-bind@openssh.com2")]
    [InlineData("session-bind")]
    [InlineData("query2")]
    [InlineData("")]
    public async Task Another_extension_does_not_reach_the_agent(string name) =>
        await RefuseAsync([27, .. Field(name), .. Field("whatever it carries")]);

    [Theory(Timeout = Limit)]
    [InlineData("session-bind@openssh.com")]
    [InlineData("query")]
    public async Task The_binding_of_the_next_host_and_the_question_for_extensions_reach_the_agent(string name)
    {
        var agent = new ScriptedAgent(PeerKeys.Ed25519User);
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await OpenShellAsync(connection, agent);
        AgentChannel channel = OpenChannel(peer);
        byte[] request = [27, .. Field(name), .. Field("whatever it carries")];

        Assert.Equal((byte[])[6], await channel.AskAsync(request));

        Assert.Equal(request, agent.Requests[1]);
        Assert.True(await channel.EndAsync());
    }

    [Fact(Timeout = Limit)]
    public async Task The_agent_gets_a_request_when_the_one_before_it_has_its_answer()
    {
        var stream = new AgentStream();
        stream.Send(Message([6]));
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await OpenShellAsync(connection, new StubConnector(stream));
        AgentChannel channel = OpenChannel(peer);
        await stream.ReceiveAsync(Token);
        byte[] sign = SignRequest([1], [2], 0);

        await channel.SendAsync([.. Message(ListKeys), .. Message([19]), .. Message(sign)]);
        Assert.Equal(ListKeys, await stream.ReceiveAsync(Token));
        int written = stream.Written.Length;
        await peer.CatchUpAsync();
        Assert.Equal(written, stream.Written.Length);

        // The one in between is refused here, and in its turn.
        stream.Send(Message([12, 0, 0, 0, 0]));
        Assert.Equal((byte[])[12, 0, 0, 0, 0], await channel.ReceiveAsync());
        Assert.Equal(No, await channel.ReceiveAsync());
        Assert.Equal(sign, await stream.ReceiveAsync(Token));
        stream.Send(Message([14, .. Field("signed")]));
        Assert.Equal((byte[])[14, .. Field("signed")], await channel.ReceiveAsync());
        Assert.True(await channel.EndAsync());
    }

    [Fact(Timeout = Limit)]
    public async Task The_longest_message_passes_in_both_directions()
    {
        var limits = new RemoteLimits { MaxAgentMessageLength = 70_000 };
        byte[] request = [13, .. Enumerable.Range(0, 69_999).Select(static i => (byte)i)];
        byte[] answer = [14, .. Enumerable.Range(7, 69_999).Select(static i => (byte)i)];
        var stream = new AgentStream(message => message[0] == 13 ? answer : [6]) { ReadSize = 4_093 };
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await ConnectAsync(peer, options => options.Limits = limits);
        await using SshShell shell = await OpenShellAsync(connection, new StubConnector(stream));
        AgentChannel channel = OpenChannel(peer);

        Assert.Equal(answer, await channel.AskAsync(request));

        await stream.ReceiveAsync(Token);
        Assert.Equal(request, await stream.ReceiveAsync(Token));
        Assert.True(await channel.EndAsync());
    }

    // A length of nothing, one over the limit, and two messages that the end of the channel cuts short.
    [Theory(Timeout = Limit)]
    [InlineData("00000000", false)]
    [InlineData("00000401", false)]
    [InlineData("FFFFFFFF", false)]
    [InlineData("0000", true)]
    [InlineData("000000050B", true)]
    public async Task A_message_that_is_none_closes_its_channel_alone(string sent, bool endsBehindIt)
    {
        var limits = new RemoteLimits { MaxAgentMessageLength = 1_024 };
        var log = new SessionLog();
        var agent = new ScriptedAgent(PeerKeys.Ed25519User);
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await ConnectAsync(
            peer,
            options =>
            {
                options.Limits = limits;
                options.Logger = log;
            }
        );
        await using SshShell shell = await OpenShellAsync(connection, agent);
        AgentChannel other = OpenChannel(peer);
        await other.AskAsync(ListKeys);
        AgentChannel channel = OpenChannel(peer);

        await channel.SendAsync(Convert.FromHexString(sent), endsBehindIt);

        await channel.ExpectClosedAsync();
        Assert.True(await channel.EndAsync());
        Assert.Contains(log.Lines, line => line.Level == LogLevel.Debug && Says(line, "to the agent broke off"));
        Assert.Equal(KeysOf(PeerKeys.Ed25519User), await other.AskAsync(ListKeys));
        Assert.True(await other.EndAsync());

        // The two bindings, and what the other channel asked.
        Assert.Equal(4, agent.Requests.Count);
    }

    // It hangs up, breaks off, or answers with more than the limit allows or with nothing.
    [Theory(Timeout = Limit)]
    [InlineData("")]
    [InlineData("0000")]
    [InlineData("000000050C")]
    [InlineData("00000401")]
    [InlineData("00000000")]
    public async Task An_agent_that_breaks_off_closes_its_channel_alone(string sent)
    {
        var limits = new RemoteLimits { MaxAgentMessageLength = 1_024 };
        var stream = new AgentStream();
        stream.Send(Message([6]));
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await ConnectAsync(peer, options => options.Limits = limits);
        await using SshShell shell = await OpenShellAsync(connection, new StubConnector(stream));
        AgentChannel channel = OpenChannel(peer);
        await stream.ReceiveAsync(Token);

        await channel.SendAsync(Message(ListKeys));
        await stream.ReceiveAsync(Token);
        stream.Send(Convert.FromHexString(sent));
        stream.End();

        await channel.ExpectClosedAsync();
        Assert.True(await channel.EndAsync());
        await stream.Closed.WaitAsync(Token);
        await AssertEchoesAsync(shell);
    }

    [Fact(Timeout = Limit)]
    public async Task The_agent_takes_its_time_for_an_answer()
    {
        // It asks its user, who is at lunch.
        var clock = new ManualClock();
        var stream = new AgentStream();
        stream.Send(Message([6]));
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await ConnectAsync(
            peer,
            options =>
            {
                options.Time = clock;
                options.KeepAliveInterval = TimeSpan.Zero;
                options.RekeyAfter = TimeSpan.FromDays(1);
            }
        );
        await using SshShell shell = await OpenShellAsync(connection, new StubConnector(stream));
        AgentChannel channel = OpenChannel(peer);
        await stream.ReceiveAsync(Token);

        Task<byte[]> asked = channel.AskAsync(ListKeys);
        await stream.ReceiveAsync(Token);
        clock.Advance(TimeSpan.FromHours(1));
        await peer.CatchUpAsync();
        Assert.False(asked.IsCompleted);

        stream.Send(Message([12, 0, 0, 0, 0]));
        Assert.Equal((byte[])[12, 0, 0, 0, 0], await asked);
        Assert.True(await channel.EndAsync());
    }

    // The program on the server is stopped, say, while the agent asks its user.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_channel_that_the_server_closes_lets_go_of_the_agent(bool isAsking)
    {
        var stream = new AgentStream();
        stream.Send(Message([6]));
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await OpenShellAsync(connection, new StubConnector(stream));
        AgentChannel channel = OpenChannel(peer);
        await stream.ReceiveAsync(Token);
        if (isAsking)
        {
            await channel.SendAsync(Message(ListKeys));
            await stream.ReceiveAsync(Token);
        }

        Assert.True(await channel.EndAsync());

        await stream.Closed.WaitAsync(Token);
        await AssertEchoesAsync(shell);
    }

    [Fact(Timeout = Limit)]
    public async Task A_server_that_ends_its_requests_has_its_channel_closed()
    {
        var log = new SessionLog();
        var stream = new AgentStream(static _ => [6]);
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await ConnectAsync(peer, options => options.Logger = log);
        await using SshShell shell = await OpenShellAsync(connection, new StubConnector(stream));
        AgentChannel channel = OpenChannel(peer);

        await channel.SendAsync(Message([27, .. Field("query")]), endsBehindIt: true);

        Assert.Equal((byte[])[6], await channel.ReceiveAsync());
        await channel.ExpectClosedAsync();
        await stream.Closed.WaitAsync(Token);
        Assert.True(await channel.EndAsync());
        Assert.DoesNotContain(log.Lines, line => Says(line, "broke off"));
    }

    // A server can ask without end, so its first try alone is worth a warning.
    [Fact(Timeout = Limit)]
    public async Task A_server_that_wants_the_agent_unasked_is_refused()
    {
        var log = new SessionLog();
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await ConnectAsync(peer, options => options.Logger = log);

        foreach (string type in new[] { OpenSshChannel, StandardChannel, OpenSshChannel })
        {
            Assert.False(await OpenChannel(peer, type).Over);
            Assert.Equal(Prohibited, await NextRefusalAsync(peer));
        }

        LogLevel[] expected = [LogLevel.Warning, LogLevel.Warning, LogLevel.Debug];
        Assert.Equal(
            expected,
            log.Lines.Where(static line => Says(line, "which no session forwards")).Select(static line => line.Level)
        );
        await using SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
        await AssertEchoesAsync(shell);
    }

    [Fact(Timeout = Limit)]
    public async Task An_open_with_more_in_it_than_it_has_breaks_the_protocol()
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await OpenShellAsync(connection, new ScriptedAgent(PeerKeys.Ed25519User));

        Task<bool> opening = peer.OpenAsync(OpenSshChannel, new byte[] { 0 }, static _ => Task.CompletedTask, Token);

        RemoteProtocolException error = await Assert.ThrowsAsync<RemoteProtocolException>(() =>
            connection.Closed.WaitAsync(Token)
        );
        Assert.Contains("CHANNEL_OPEN", error.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<IOException>(() => opening);
    }

    [Fact(Timeout = Limit)]
    public async Task The_channels_to_the_agent_close_with_the_last_session_that_forwards_it()
    {
        var stream = new AgentStream();
        stream.Send(Message([6]));
        var agent = new StubConnector(stream);
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        SshShell first = await OpenShellAsync(connection, agent);
        SshCommand second = await connection.StartCommandAsync("cat", new SshCommandOptions { ForwardAgent = agent }, Token);
        await using SshShell plain = await connection.OpenShellAsync(cancellationToken: Token);
        AgentChannel channel = OpenChannel(peer);
        await stream.ReceiveAsync(Token);

        await first.DisposeAsync();
        await peer.CatchUpAsync();
        Task<byte[]> asked = channel.AskAsync(ListKeys);
        await stream.ReceiveAsync(Token);
        stream.Send(Message([12, 0, 0, 0, 0]));
        await asked;

        await second.DisposeAsync();
        await channel.ExpectClosedAsync();
        await stream.Closed.WaitAsync(Token);
        Assert.True(await channel.EndAsync());
        Assert.False(await OpenChannel(peer).Over);
        Assert.Equal(Prohibited, await NextRefusalAsync(peer));

        // The connection has lost nothing else.
        await AssertEchoesAsync(plain);
    }

    // Nobody here has closed it: the program on the server has ended.
    [Fact(Timeout = Limit)]
    public async Task A_session_that_ends_by_itself_forwards_no_agent_any_more()
    {
        var agent = new ScriptedAgent(PeerKeys.Ed25519User);
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshCommand command = await connection.StartCommandAsync(
            "cat",
            new SshCommandOptions { ForwardAgent = agent },
            Token
        );
        AgentChannel channel = OpenChannel(peer);
        await channel.AskAsync(ListKeys);

        // The echo ends behind its input.
        await command.StandardInput.DisposeAsync();

        await channel.ExpectClosedAsync();
        Assert.True(await channel.EndAsync());
        Assert.False(await OpenChannel(peer).Over);
        Assert.Equal(1, agent.Connections);
    }

    // The server starts the program before it has answered, and the program may want the agent at once.
    [Fact(Timeout = Limit)]
    public async Task The_agent_is_there_while_its_session_is_opened_and_goes_when_that_fails()
    {
        var held = new HeldAnswers { HoldRequests = true };
        var agent = new ScriptedAgent(PeerKeys.Ed25519User);
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Outgoing = held.Pass });
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task<SshShell> opening = connection.OpenShellAsync(new SshShellOptions { ForwardAgent = agent }, stop.Token);
        Assert.Equal(OpenSshRequest, (await peer.NextRequestAsync()).Type);

        AgentChannel channel = OpenChannel(peer);
        Assert.Equal(KeysOf(PeerKeys.Ed25519User), await channel.AskAsync(ListKeys));
        Assert.False(opening.IsCompleted);

        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        await channel.ExpectClosedAsync();
        Assert.True(await channel.EndAsync());
        Assert.False(await OpenChannel(peer).Over);
    }

    // The server does not say which session wants the agent.
    [Fact(Timeout = Limit)]
    public async Task Sessions_that_are_open_together_forward_one_agent()
    {
        var agent = new ScriptedAgent(PeerKeys.Ed25519User);
        var other = new ScriptedAgent(PeerKeys.RsaUser);
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        SshShell shell = await OpenShellAsync(connection, agent);
        Assert.Equal("session", (await peer.NextOpenAsync()).Type);

        await Assert.ThrowsAsync<InvalidOperationException>(() => OpenShellAsync(connection, other));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            connection.StartCommandAsync("cat", new SshCommandOptions { ForwardAgent = other }, Token)
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            connection.RunCommandAsync("cat", new SshCommandOptions { ForwardAgent = other }, Token)
        );
        await peer.CatchUpAsync();
        Assert.Equal(1, peer.OpenSessions);

        // The next channel that is opened is this one, so nothing was sent for the others.
        await using (await connection.OpenTcpAsync(new RemoteEndpoint("db.internal", 5432), Token))
        {
            Assert.Equal("direct-tcpip", (await peer.NextOpenAsync()).Type);
        }

        // It is another agent's turn as soon as the shell is disposed of.
        await shell.DisposeAsync();
        await using SshShell next = await OpenShellAsync(connection, other);
        AgentChannel channel = OpenChannel(peer);
        Assert.Equal(KeysOf(PeerKeys.RsaUser), await channel.AskAsync(ListKeys));
        Assert.True(await channel.EndAsync());
        Assert.Equal(0, agent.Connections);
    }

    [Theory(Timeout = Limit)]
    [InlineData("throws")]
    [InlineData("fails")]
    [InlineData("cancels")]
    [InlineData("gives nothing")]
    [InlineData("hangs up")]
    public async Task An_agent_that_cannot_be_reached_is_a_channel_that_cannot_connect(string way)
    {
        var log = new SessionLog();
        const string Mark = "the application's own words";
        var gone = new AgentStream();
        gone.End();
        int connects = 0;
        var agent = new StubConnector(_ =>
            way switch
            {
                "throws" => throw new InvalidOperationException(Mark),
                "fails" => Task.FromException<Stream>(new IOException(Mark)),
                "cancels" => Task.FromCanceled<Stream>(new CancellationToken(canceled: true)),
                "gives nothing" => Task.FromResult<Stream>(null!),

                // It is there for the binding, and gone when it is connected to once more.
                _ => connects++ == 0 ? Task.FromResult<Stream>(gone) : throw new IOException(Mark),
            }
        );
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await ConnectAsync(peer, options => options.Logger = log);
        await using SshShell shell = await OpenShellAsync(connection, agent);

        Assert.False(await OpenChannel(peer).Over);

        Assert.Equal(ConnectFailed, await NextRefusalAsync(peer));
        Assert.Contains(log.Lines, line => line.Level == LogLevel.Debug && Says(line, "agent cannot be reached"));
        Assert.DoesNotContain(log.Lines, line => Says(line, Mark));
        if (way == "hangs up")
        {
            await gone.Closed.WaitAsync(Token);
        }

        await AssertEchoesAsync(shell);
    }

    // Windows' agent up to 8.6 closes its pipe on every message that it does not know, the binding among them. It is connected to
    // once more, and serves without.
    [Fact(Timeout = Limit)]
    public async Task An_agent_that_hangs_up_on_the_binding_serves_without_it()
    {
        var log = new SessionLog();
        var agent = new ScriptedAgent(PeerKeys.Ed25519User) { Answers = request => request.Span[0] == 27 ? [] : null };
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await ConnectAsync(peer, options => options.Logger = log);
        await using SshShell shell = await OpenShellAsync(connection, agent);
        AgentChannel channel = OpenChannel(peer);

        Assert.Equal(KeysOf(PeerKeys.Ed25519User), await channel.AskAsync(ListKeys));

        Assert.True(await channel.EndAsync());
        Assert.Equal(2, agent.Connections);
        Assert.Equal((byte[])[27, 11], agent.Requests.Select(static request => request[0]));
        Assert.Contains(log.Lines, line => line.Level == LogLevel.Debug && Says(line, "does not bind a connection to a session"));
    }

    // Thirty seconds on the connection's clock are for the connect and the binding together. Neither the connector nor the stream
    // looks at a token here.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_agent_that_never_answers_is_given_up(bool isConnected)
    {
        var clock = new ManualClock();
        var stream = new AgentStream { IgnoresToken = true };
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connecting = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (isConnected)
        {
            connecting.SetResult(stream);
        }

        var agent = new StubConnector(_ =>
        {
            asked.SetResult();
            return connecting.Task;
        });

        await using var peer = new SshServerPeer();
        await using SshConnection connection = await ConnectAsync(
            peer,
            options =>
            {
                options.Time = clock;
                options.KeepAliveInterval = TimeSpan.Zero;
            }
        );
        await using SshShell shell = await OpenShellAsync(connection, agent);
        Task<bool> over = OpenChannel(peer).Over;
        await asked.Task.WaitAsync(Token);
        if (isConnected)
        {
            await stream.ReceiveAsync(Token);
        }

        clock.Advance(TimeSpan.FromSeconds(29));
        await peer.CatchUpAsync();
        Assert.False(over.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.False(await over);
        Assert.Equal(ConnectFailed, await NextRefusalAsync(peer));

        // One that comes later still is closed.
        connecting.TrySetResult(stream);
        await stream.Closed.WaitAsync(Token);
        await AssertEchoesAsync(shell);
    }

    [Fact(Timeout = Limit)]
    public async Task An_agent_that_is_still_being_reached_is_not_used_when_the_session_has_ended()
    {
        var stream = new AgentStream();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connecting = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var agent = new StubConnector(_ =>
        {
            asked.SetResult();
            return connecting.Task;
        });
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        SshShell shell = await OpenShellAsync(connection, agent);
        AgentChannel channel = OpenChannel(peer);
        await asked.Task.WaitAsync(Token);

        await shell.DisposeAsync();

        Assert.False(await channel.Over);
        Assert.Equal(Prohibited, await NextRefusalAsync(peer));
        connecting.SetResult(stream);
        await stream.Closed.WaitAsync(Token);
        Assert.Empty(stream.Written);
    }

    // The receiving loop hands out everything on the connection, so an application's connector must not hold it.
    [Fact(Timeout = Limit)]
    public async Task A_connector_that_blocks_its_thread_blocks_nothing_else()
    {
        using var release = new ManualResetEventSlim();
        var agent = new StubConnector(token =>
        {
            release.Wait(token);
            throw new IOException("too late");
        });
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await OpenShellAsync(connection, agent);
        AgentChannel channel = OpenChannel(peer);

        await AssertEchoesAsync(shell);
        Assert.False(channel.Over.IsCompleted);

        release.Set();
        Assert.False(await channel.Over);
    }

    // It looks at no token either. The server is answered in time all the same, and what the connector brings then is closed.
    [Fact(Timeout = Limit)]
    public async Task A_connector_that_keeps_its_thread_is_given_up()
    {
        var clock = new ManualClock();
        var stream = new AgentStream();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var agent = new StubConnector(_ =>
        {
            asked.SetResult();
            release.Wait(TimeSpan.FromMilliseconds(Limit), CancellationToken.None);
            return Task.FromResult<Stream>(stream);
        });
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await ConnectAsync(
            peer,
            options =>
            {
                options.Time = clock;
                options.KeepAliveInterval = TimeSpan.Zero;
            }
        );
        await using SshShell shell = await OpenShellAsync(connection, agent);
        try
        {
            AgentChannel channel = OpenChannel(peer);
            await asked.Task.WaitAsync(Token);
            clock.Advance(TimeSpan.FromSeconds(30));

            Assert.False(await channel.Over);
            Assert.Equal(ConnectFailed, await NextRefusalAsync(peer));
            await AssertEchoesAsync(shell);
        }
        finally
        {
            release.Set();
        }

        await stream.Closed.WaitAsync(Token);
        Assert.Empty(stream.Written);
    }

    [Fact(Timeout = Limit)]
    public async Task The_end_of_the_connection_lets_go_of_the_agent()
    {
        var stream = new AgentStream();
        stream.Send(Message([6]));
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await OpenShellAsync(connection, new StubConnector(stream));
        AgentChannel channel = OpenChannel(peer);
        await stream.ReceiveAsync(Token);
        await channel.SendAsync(Message(ListKeys));
        await stream.ReceiveAsync(Token);

        peer.Cut();

        await stream.Closed.WaitAsync(Token);
        await Assert.ThrowsAsync<IOException>(() => channel.EndAsync());
    }

    // The type of a request is all that is said of it: what is in it is to be signed, or a key.
    [Fact(Timeout = Limit)]
    public async Task The_log_says_which_requests_came_and_not_what_was_in_them()
    {
        const string Mark = "0123456789 nobody's business";
        var log = new SessionLog();
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await ConnectAsync(peer, options => options.Logger = log);
        await using SshShell shell = await OpenShellAsync(connection, new ScriptedAgent(PeerKeys.Ed25519User));
        AgentChannel channel = OpenChannel(peer);

        await channel.AskAsync(SignRequest(Encoding.ASCII.GetBytes(Mark), Encoding.ASCII.GetBytes(Mark), 0));
        await channel.AskAsync([17, .. Field(Mark)]);
        await channel.AskAsync([27, .. Field(Mark)]);
        Assert.True(await channel.EndAsync());

        string[] lines = [.. log.Lines.Where(line => Says(line, "to the agent, of type")).Select(static line => line.Message)];
        Assert.Equal(3, lines.Length);
        Assert.Contains("of type 13, was passed on", lines[0], StringComparison.Ordinal);
        Assert.Contains("of type 17, was refused", lines[1], StringComparison.Ordinal);
        Assert.Contains("of type 27, was refused", lines[2], StringComparison.Ordinal);
        Assert.DoesNotContain(log.Lines, line => Says(line, Mark));
        Assert.DoesNotContain(log.Lines, static line => line.Level > LogLevel.Information);
    }

    // The sample of the README's section "Forwarding the agent": the body between the two markers, line for line.
    [Fact(Timeout = Limit)]
    public async Task The_sample_of_the_readme_forwards_the_agent_to_one_command()
    {
        CancellationToken cancellationToken = Token;
        var agent = new ScriptedAgent(PeerKeys.Ed25519User);
        byte[]? keys = null;
        SshServerPeer? server = null;
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = async session =>
                {
                    AgentChannel channel = OpenChannel(server!);
                    keys = await channel.AskAsync(ListKeys);
                    Assert.True(await channel.EndAsync());
                    await session.Output.WriteAsync(Encoding.ASCII.GetBytes($"ran {session.Argument}"));
                    await session.ExitAsync(0);
                },
            }
        );
        server = peer;
        await using SshConnection connection = await SshFace.ConnectAsync(peer);

        // README:ssh-forward-agent
        // Whoever controls the server can sign with the keys of the agent for as long as the command runs, so forward it to hosts
        // you trust that far. `agent` is SshAgentConnector.Default in most applications.
        var options = new SshCommandOptions { ForwardAgent = agent };
        SshCommandResult result = await connection.RunCommandAsync("git -C /srv/app pull", options, cancellationToken);
        string output = Encoding.UTF8.GetString(result.StandardOutput.Span);
        // README:end

        Assert.Equal("ran git -C /srv/app pull", output);
        Assert.Equal(KeysOf(PeerKeys.Ed25519User), keys);
    }

    // The request is refused, the agent has seen its binding alone, and the channel serves the next request.
    private static async Task RefuseAsync(byte[] request)
    {
        var agent = new ScriptedAgent(PeerKeys.Ed25519User);
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await OpenShellAsync(connection, agent);
        AgentChannel channel = OpenChannel(peer);

        Assert.Equal(No, await channel.AskAsync(request));

        Assert.Single(agent.Requests);
        Assert.Equal(KeysOf(PeerKeys.Ed25519User), await channel.AskAsync(ListKeys));
        Assert.True(await channel.EndAsync());
    }

    private static Task<SshConnection> ConnectAsync(SshServerPeer peer, Action<SshConnectionOptions> configure)
    {
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        configure(options);
        return SshConnection.ConnectAsync(options, Token);
    }

    private static Task<SshShell> OpenShellAsync(SshConnection connection, SshAgentConnector agent) =>
        connection.OpenShellAsync(new SshShellOptions { ForwardAgent = agent }, Token);

    private static AgentChannel OpenChannel(SshServerPeer peer, string type = OpenSshChannel) => new(peer, type);

    // The reason that the client gave for the next channel it refused.
    private static async Task<uint> NextRefusalAsync(SshServerPeer peer)
    {
        byte[] payload = await peer.ReceivedAsync(SshMessage.ChannelOpenFailure, Token);
        return BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(5));
    }

    // SSH_AGENT_IDENTITIES_ANSWER of a ScriptedAgent.
    private static byte[] KeysOf(SshPrivateKey key) =>
        [12, .. Number(1), .. Field(key.PublicKey.Blob.Span), .. Field("the scripted agent's key")];

    private static bool Says((LogLevel Level, string Message) line, string words) =>
        line.Message.Contains(words, StringComparison.Ordinal);

    // The connection lives, and so does the shell on it.
    private static async Task AssertEchoesAsync(SshShell shell)
    {
        await shell.WriteAsync("still here"u8.ToArray(), Token);
        byte[] echo = new byte[10];
        int count = 0;
        while (count < echo.Length)
        {
            int read = await shell.ReadAsync(echo.AsMemory(count), Token);
            Assert.True(read > 0, "the shell has ended");
            count += read;
        }

        Assert.Equal("still here", Encoding.ASCII.GetString(echo));
    }

    // A channel to the agent that the server opens. The test is the program on it, until it ends it.
    private sealed class AgentChannel
    {
        private readonly TaskCompletionSource<PeerSession> _session = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _end = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public AgentChannel(SshServerPeer peer, string type) =>
            Over = peer.OpenAsync(type, ReadOnlyMemory<byte>.Empty, RunAsync, Token);

        // False: the client has refused it. True: both sides have closed it.
        public Task<bool> Over { get; }

        public bool IsOpen => _session.Task.IsCompleted;

        public async Task<byte[]> AskAsync(byte[] request)
        {
            await SendAsync(Message(request));
            return await ReceiveAsync();
        }

        public async Task SendAsync(byte[] bytes, bool endsBehindIt = false)
        {
            PeerSession session = await SessionAsync();
            await session.Output.WriteAsync(bytes, Token);
            if (endsBehindIt)
            {
                await session.Output.DisposeAsync();
            }
        }

        // The next answer without its length.
        public async Task<byte[]> ReceiveAsync()
        {
            PeerSession session = await SessionAsync();
            byte[] prefix = new byte[4];
            await session.Input.ReadExactlyAsync(prefix, Token);
            byte[] answer = new byte[BinaryPrimitives.ReadInt32BigEndian(prefix)];
            await session.Input.ReadExactlyAsync(answer, Token);
            return answer;
        }

        // The client sends nothing more.
        public async Task ExpectClosedAsync()
        {
            PeerSession session = await SessionAsync();
            Assert.Equal(0, await session.Input.ReadAsync(new byte[1], Token));
        }

        // The program returns, which closes the channel on this side.
        public Task<bool> EndAsync()
        {
            _end.TrySetResult();
            return Over;
        }

        private async Task RunAsync(PeerSession session)
        {
            _session.SetResult(session);
            await _end.Task;
        }

        private async Task<PeerSession> SessionAsync()
        {
            await Task.WhenAny(_session.Task, Over);
            Assert.True(_session.Task.IsCompleted, "the client has refused the channel");
            return await _session.Task;
        }
    }
}
