using Darkraise.Remote;
using Darkraise.Remote.Ssh.Agent;
using static Darkraise.Tests.Remote.Ssh.Agent.RecordedAgent;

namespace Darkraise.Tests.Remote.Ssh.Agent;

// The extension session-bind@openssh.com: OpenSSH's PROTOCOL.agent section 1 has its fields, and RFC 9987 its answers. Behind the
// binding by itself stands the connection that is opened with it, which every login and every forwarded agent gets.
public sealed class SshAgentBindingTests
{
    // What goes wrong here is most often a wait that never ends.
    private const int Limit = 30_000;

    private static readonly byte[] HostKey = [1, 2, 3];
    private static readonly byte[] SessionId = [4, 5];
    private static readonly byte[] HostSignature = [6, 7, 8, 9];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The bytes were made by hand from the document: the length, 27, the name, the three strings, and the boolean.
    [Theory(Timeout = Limit)]
    [InlineData(true, "01")]
    [InlineData(false, "00")]
    public async Task The_request_has_the_fields_of_the_document(bool forwarding, string last)
    {
        var agent = new AgentStream(static _ => [6]);

        Assert.True(await BindAsync(agent, forwarding: forwarding));

        Assert.Equal(
            "000000331B0000001873657373696F6E2D62696E64406F70656E7373682E636F6D000000030102030000000204050000000406070809" + last,
            Convert.ToHexString(agent.Written)
        );
    }

    // 5 is the word of an agent that does not know extensions, and 28 of one that knows this one and could not do it. The
    // five bytes are how Windows' agent says yes from 8.9 on: a whole message inside the message. The rest is nothing that an
    // agent says here.
    [Theory(Timeout = Limit)]
    [InlineData("06", true)]
    [InlineData("0600000000", true)]
    [InlineData("0000000106", true)]
    [InlineData("05", false)]
    [InlineData("1C", false)]
    [InlineData("0C00000000", false)]
    [InlineData("0000000105", false)]
    [InlineData("0000000206", false)]
    [InlineData("000000010600", false)]
    [InlineData("00000001", false)]
    [InlineData("00", false)]
    public async Task Only_the_word_for_success_is_a_binding(string answer, bool isBound)
    {
        var agent = new AgentStream(_ => Convert.FromHexString(answer));

        Assert.Equal(isBound, await BindAsync(agent));
        Assert.False(agent.Closed.IsCompleted);
    }

    // The next answer belongs to the next request.
    [Theory(Timeout = Limit)]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(1_000)]
    public async Task The_answer_is_read_whole_and_nothing_behind_it(int readSize)
    {
        var agent = new AgentStream { ReadSize = readSize };
        agent.Send([.. Message([5, 1, 2, 3]), 42]);

        Assert.False(await BindAsync(agent));

        byte[] next = new byte[2];
        Assert.Equal(1, await agent.ReadAsync(next, Token));
        Assert.Equal(42, next[0]);
    }

    // A message holds its type at least, so a length of zero is not the length of one.
    [Fact(Timeout = Limit)]
    public async Task An_empty_answer_is_none()
    {
        var agent = new AgentStream(static _ => []);

        SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() => BindAsync(agent));

        Assert.Equal(SshAgentError.Malformed, error.Reason);
    }

    [Fact(Timeout = Limit)]
    public async Task An_answer_over_the_limit_is_not_read()
    {
        var limits = new RemoteLimits { MaxAgentMessageLength = 1_024 };
        var agent = new AgentStream();
        agent.Send(Number(1_025));

        SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() => BindAsync(agent, limits));

        Assert.Contains("MaxAgentMessageLength", error.Message, StringComparison.Ordinal);

        // The last read was the one for the length: no room was made for the rest.
        Assert.Equal(4, agent.Destination.Length);
    }

    [Theory(Timeout = Limit)]
    [InlineData("")]
    [InlineData("0000")]
    [InlineData("00000002")]
    [InlineData("0000000206")]
    public async Task An_agent_that_hangs_up_is_the_end_of_its_stream(string sent)
    {
        var agent = new AgentStream();
        agent.Send(Convert.FromHexString(sent));
        agent.End();

        await Assert.ThrowsAsync<EndOfStreamException>(() => BindAsync(agent));
    }

    [Fact(Timeout = Limit)]
    public async Task What_the_stream_throws_comes_out_as_it_is()
    {
        var error = new IOException("gone");

        Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => BindAsync(new AgentStream { WriteError = error })));

        var broken = new AgentStream();
        broken.End(error);
        Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => BindAsync(broken)));
    }

    [Fact(Timeout = Limit)]
    public async Task The_token_ends_the_wait_for_the_answer()
    {
        using var stop = new CancellationTokenSource();
        var agent = new AgentStream();
        Task<bool> binding = BindAsync(agent, cancellationToken: stop.Token);
        await agent.ReceiveAsync(Token);

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => binding);
    }

    // Without a key exchange there is no host to name, as behind a scripted link.
    [Fact(Timeout = Limit)]
    public async Task Without_a_host_key_nothing_is_bound_and_nothing_said()
    {
        var agent = new AgentStream();

        (Stream opened, bool isBound) = await OpenAsync(new StubConnector(agent), hostKey: []);

        Assert.Same(agent, opened);
        Assert.False(isBound);
        Assert.Empty(agent.Written);
        Assert.False(agent.Closed.IsCompleted);
    }

    // Whatever the agent says, it has answered, and it serves over the same connection.
    [Theory(Timeout = Limit)]
    [InlineData("06", true)]
    [InlineData("0000000106", true)]
    [InlineData("05", false)]
    [InlineData("1C", false)]
    [InlineData("0C00000000", false)]
    public async Task An_agent_that_answers_is_used_over_one_connection(string answer, bool isBound)
    {
        var agent = new AgentStream(_ => Convert.FromHexString(answer));
        int connections = 0;
        var connector = new StubConnector(_ =>
        {
            connections++;
            return Task.FromResult<Stream>(agent);
        });

        (Stream opened, bool wasBound) = await OpenAsync(connector);

        Assert.Same(agent, opened);
        Assert.Equal(isBound, wasBound);
        Assert.Equal(1, connections);
        Assert.False(agent.Closed.IsCompleted);

        // The last byte says that this connection logs in and is not a forwarded one.
        Assert.Equal(0, agent.Written[^1]);
    }

    // Windows' agent up to 8.6 closes its pipe on a message that it does not know. The second connection is not tried again.
    [Theory(Timeout = Limit)]
    [InlineData("hangs up")]
    [InlineData("hangs up inside the answer")]
    [InlineData("sends an empty answer")]
    [InlineData("sends a length over the limit")]
    [InlineData("does not take the request")]
    public async Task An_agent_that_has_no_answer_is_connected_to_once_more_and_not_bound(string what)
    {
        AgentStream first = what == "does not take the request" ? new() { WriteError = new IOException("gone") } : new();
        first.Send(
            what switch
            {
                "hangs up inside the answer" => [0, 0, 0, 2, 6],
                "sends an empty answer" => [0, 0, 0, 0],
                "sends a length over the limit" => Number((uint)RemoteLimits.Default.MaxAgentMessageLength + 1),
                _ => [],
            }
        );
        if (what.StartsWith("hangs up", StringComparison.Ordinal))
        {
            first.End();
        }

        var second = new AgentStream();
        var streams = new Queue<Stream>([first, second]);
        var connector = new StubConnector(_ => Task.FromResult(streams.Dequeue()));

        (Stream opened, bool isBound) = await OpenAsync(connector);

        Assert.Same(second, opened);
        Assert.False(isBound);
        Assert.Empty(second.Written);
        Assert.False(second.Closed.IsCompleted);
        await first.Closed.WaitAsync(Token);
    }

    // What a connector throws comes out as from any other connect, at the first one and at the one more.
    [Theory(Timeout = Limit)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task An_agent_that_cannot_be_reached_is_unavailable(int failing)
    {
        var cause = new IOException("no pipe");
        var first = new AgentStream();
        first.End();
        int connections = 0;
        var connector = new StubConnector(_ => ++connections == failing ? throw cause : Task.FromResult<Stream>(first));

        SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() => OpenAsync(connector));

        Assert.Equal(SshAgentError.Unavailable, error.Reason);
        Assert.Same(cause, error.InnerException);
        Assert.Equal(failing, connections);
        Assert.Equal(failing == 2, first.Closed.IsCompleted);
    }

    // A stream of the application's that throws something else is broken, and another one of it would be too.
    [Fact(Timeout = Limit)]
    public async Task A_stream_that_fails_in_its_own_way_is_an_agent_that_is_gone()
    {
        var cause = new InvalidOperationException("mine");
        var agent = new AgentStream { WriteError = cause };

        SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() => OpenAsync(new StubConnector(agent)));

        Assert.Equal(SshAgentError.Unavailable, error.Reason);
        Assert.Same(cause, error.InnerException);
        await agent.Closed.WaitAsync(Token);
    }

    // Neither the connector nor the stream looks at the token here, and the wait ends all the same.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_token_ends_the_opening_wherever_it_stands(bool isConnected)
    {
        using var stop = new CancellationTokenSource();
        var agent = new AgentStream { IgnoresToken = true };
        var connecting = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<(Stream Agent, bool IsBound)> opening = OpenAsync(
            isConnected ? new StubConnector(agent) : new StubConnector(_ => connecting.Task),
            cancellationToken: stop.Token
        );
        if (isConnected)
        {
            await agent.ReceiveAsync(Token);
        }

        await stop.CancelAsync();

        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        Assert.Equal(stop.Token, error.CancellationToken);

        // What the connector brings later is closed too.
        connecting.SetResult(agent);
        await agent.Closed.WaitAsync(Token);
    }

    private static Task<(Stream Agent, bool IsBound)> OpenAsync(
        SshAgentConnector connector,
        byte[]? hostKey = null,
        CancellationToken? cancellationToken = null
    ) =>
        SshAgentBinding.OpenAsync(
            connector,
            hostKey ?? HostKey,
            SessionId,
            HostSignature,
            forwarding: false,
            RemoteLimits.Default,
            cancellationToken ?? Token
        );

    private static Task<bool> BindAsync(
        AgentStream agent,
        RemoteLimits? limits = null,
        bool forwarding = true,
        CancellationToken? cancellationToken = null
    ) =>
        SshAgentBinding.BindAsync(
            agent,
            HostKey,
            SessionId,
            HostSignature,
            forwarding,
            limits ?? RemoteLimits.Default,
            cancellationToken ?? Token
        );
}
