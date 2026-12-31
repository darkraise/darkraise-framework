using Darkraise.Remote;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Tests.Remote.Connections;
using static Darkraise.Tests.Remote.Ssh.Agent.RecordedAgent;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// What a server may ask of the agent that is forwarded to it. The numbers are those of RFC 9987 section 5.1 and of the agent
// protocol of SSH 1.
public sealed class AgentRequestsTests
{
    private const string SessionBind = "session-bind@openssh.com";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_length_is_read_and_nothing_behind_it()
    {
        var limits = new RemoteLimits { MaxAgentMessageLength = 0x010203 };
        foreach (int length in new[] { 1, 5, 256, 0x010202, 0x010203 })
        {
            foreach (int readSize in new[] { 1, 3, int.MaxValue })
            {
                byte[] sent = [.. Number((uint)length), 11, 0xFF];
                var channel = new Arriving(sent, readSize);
                byte[] prefix = [0xAA, 0xAA, 0xAA, 0xAA, 0xAA];

                Assert.Equal(length, await AgentRequests.ReadLengthAsync(channel.Stream, prefix, limits, Token));

                // The caller sends the same four bytes on in front of the message.
                byte[] kept = [.. Number((uint)length), 0xAA];
                Assert.Equal(kept, prefix);
                Assert.Equal(4, channel.Taken);
            }
        }
    }

    [Fact]
    public async Task The_end_of_the_stream_is_no_message_and_an_end_inside_a_length_breaks_the_protocol()
    {
        Assert.Equal(
            0,
            await AgentRequests.ReadLengthAsync(new Arriving([], 4).Stream, new byte[4], RemoteLimits.Default, Token)
        );

        for (int cut = 1; cut < 4; cut++)
        {
            Stream stream = new Arriving(Number(1)[..cut], int.MaxValue).Stream;
            RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() =>
                AgentRequests.ReadLengthAsync(stream, new byte[4], RemoteLimits.Default, Token).AsTask()
            );
            Assert.Null(breach.Limit);
        }
    }

    // Whoever makes room for a message does so with a length that has passed here.
    [Fact]
    public async Task A_length_outside_the_bounds_breaks_the_protocol()
    {
        var limits = new RemoteLimits { MaxAgentMessageLength = 1_000 };
        foreach (uint length in new[] { 0u, 1_001u, 0x7FFF_FFFFu, 0x8000_0000u, 0xFFFF_FFFFu })
        {
            Stream stream = new Arriving(Number(length), int.MaxValue).Stream;
            RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() =>
                AgentRequests.ReadLengthAsync(stream, new byte[4], limits, Token).AsTask()
            );
            Assert.Equal(length == 0 ? null : nameof(RemoteLimits.MaxAgentMessageLength), breach.Limit);
        }

        // The default is OpenSSH's bound.
        Stream longest = new Arriving(Number(262_144), int.MaxValue).Stream;
        Assert.Equal(262_144, await AgentRequests.ReadLengthAsync(longest, new byte[4], RemoteLimits.Default, Token));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_wait_for_a_request_ends_with_its_token_and_with_its_channel()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var silent = new ScriptedStream(
            async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return 0;
            }
        );
        Task<int> waiting = AgentRequests.ReadLengthAsync(silent, new byte[4], RemoteLimits.Default, stop.Token).AsTask();
        Assert.False(waiting.IsCompleted);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);

        var lost = new RemoteConnectionException("the link is lost", isTransient: true);
        var broken = new ScriptedStream((_, _) => ValueTask.FromException<int>(lost));
        Assert.Same(
            lost,
            await Assert.ThrowsAsync<RemoteConnectionException>(() =>
                AgentRequests.ReadLengthAsync(broken, new byte[4], RemoteLimits.Default, Token).AsTask()
            )
        );
    }

    // 11 lists the keys and 13 signs. Among the others are those that add keys (17, 20, 25, 26), remove them (18, 19, 21) and
    // lock the agent (22, 23), and the answers of an agent.
    [Fact]
    public void Of_the_types_only_the_list_and_the_signature_are_passed_on()
    {
        byte[] body = [.. Field(KeyBlob(Ed25519)), .. Field("data"), .. Number(0)];
        var passed = new List<int>();
        for (int type = 0; type <= byte.MaxValue; type++)
        {
            bool alone = AgentRequests.IsPassedOn([(byte)type]);
            Assert.Equal(alone, AgentRequests.IsPassedOn([(byte)type, .. body]));
            if (alone)
            {
                passed.Add(type);
            }
        }

        Assert.Equal([11, 13], passed);
        Assert.False(AgentRequests.IsPassedOn([]));
    }

    [Theory]
    [InlineData(SessionBind, true)]
    [InlineData("query", true)]
    [InlineData("add-ppk@putty.projects.tartarus.org", false)]
    [InlineData("list-extended@putty.projects.tartarus.org", false)]
    [InlineData("reencrypt@putty.projects.tartarus.org", false)]
    [InlineData("restrict-destination-v00@openssh.com", false)]
    [InlineData("SESSION-BIND@OPENSSH.COM", false)]
    [InlineData("session-bind@openssh.com\0", false)]
    [InlineData("session-bind@openssh.com.example", false)]
    [InlineData("session-bind", false)]
    [InlineData("Query", false)]
    [InlineData("query\0", false)]
    [InlineData("querying", false)]
    [InlineData("quer", false)]
    [InlineData("", false)]
    public void An_extension_is_passed_on_by_its_whole_name(string name, bool isPassedOn)
    {
        Assert.Equal(isPassedOn, AgentRequests.IsPassedOn([27, .. Field(name)]));
        Assert.Equal(isPassedOn, AgentRequests.IsPassedOn([27, .. Field(name), .. Field("host key"), 1]));

        // The name decides for this type alone.
        Assert.False(AgentRequests.IsPassedOn([17, .. Field(name)]));
        Assert.False(AgentRequests.IsPassedOn([28, .. Field(name)]));
    }

    // The agent would read the length, and so another name than the one that was looked at.
    [Theory]
    [InlineData("query")]
    [InlineData(SessionBind)]
    public void An_extension_whose_length_is_not_that_of_its_name_is_not_passed_on(string name)
    {
        byte[] request = [27, .. Field(name)];
        for (int cut = 0; cut < request.Length; cut++)
        {
            Assert.False(AgentRequests.IsPassedOn(request.AsSpan(0, cut)), $"cut to {cut} bytes");
        }

        byte[] text = Field(name)[4..];
        foreach (
            uint length in new[]
            {
                0u,
                (uint)text.Length - 1,
                (uint)text.Length + 1,
                0x8000_0000u | (uint)text.Length,
                uint.MaxValue,
            }
        )
        {
            Assert.False(AgentRequests.IsPassedOn([27, .. Number(length), .. text, .. new byte[8]]), $"the length {length}");
        }
    }

    // What the server sends on the channel, of which each read brings so many bytes at most, and then its end.
    private sealed class Arriving
    {
        private readonly byte[] _bytes;
        private readonly int _readSize;

        public Arriving(byte[] bytes, int readSize)
        {
            _bytes = bytes;
            _readSize = readSize;
            Stream = new ScriptedStream(Read);
        }

        public Stream Stream { get; }

        public int Taken { get; private set; }

        private ValueTask<int> Read(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            int count = Math.Min(Math.Min(buffer.Length, _readSize), _bytes.Length - Taken);
            _bytes.AsMemory(Taken, count).CopyTo(buffer);
            Taken += count;
            return ValueTask.FromResult(count);
        }
    }
}
