using Darkraise.Remote;
using Darkraise.Remote.Ssh.Agent;
using static Darkraise.Tests.Remote.Ssh.Agent.RecordedAgent;

namespace Darkraise.Tests.Remote.Ssh.Agent;

// The extension session-bind@openssh.com: OpenSSH's PROTOCOL.agent section 1 has its fields, and RFC 9987 its answers.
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

    // 5 is the word of an agent that does not know extensions, and 28 of one that knows this one and could not do it. The rest is
    // nothing that an agent says here.
    [Theory(Timeout = Limit)]
    [InlineData("06", true)]
    [InlineData("0600000000", true)]
    [InlineData("05", false)]
    [InlineData("1C", false)]
    [InlineData("0C00000000", false)]
    [InlineData("", false)]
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
