using System.Runtime.InteropServices;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;
using static Darkraise.Tests.Remote.Ssh.Agent.RecordedAgent;

namespace Darkraise.Tests.Remote.Ssh.Agent;

// The agent protocol pairs a request with its answer by order alone, so no call may ever find the answer to another one.
public sealed class SshAgentTurnTests
{
    // What goes wrong here is most often a wait that never ends.
    private const int Limit = 30_000;

    private static readonly byte[] SignAnswer = [14, .. Field(Signature(Ed25519, 0))];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = Limit)]
    public async Task A_request_leaves_when_the_one_before_it_has_its_answer()
    {
        var stream = new AgentStream();
        await using SshAgentClient client = await ConnectAsync(stream);

        Task<IReadOnlyList<SshAgentIdentity>> list = client.GetIdentitiesAsync(Token);
        Task<byte[]> signature = SignAsync(client, Token);
        Assert.Equal(Message([11]), stream.Written);

        byte[] answer = Message(KeyList);
        stream.Send(answer[..^1]);
        Assert.Equal(Message([11]), stream.Written);
        Assert.False(list.IsCompleted);

        stream.Send(answer[^1..]);
        Assert.Equal(4, (await list).Count);
        await stream.ReceiveAsync(Token);
        Assert.Equal(SignRequest(KeyBlob(Ed25519), DataToSign, 0), await stream.ReceiveAsync(Token));
        Assert.False(signature.IsCompleted);

        stream.Send(Message(SignAnswer));
        Assert.Equal(Signature(Ed25519, 0), await signature);
    }

    // Sixteen threads ask at once, and each asks for something whose answer it can tell from the others'.
    [Fact(Timeout = Limit)]
    public async Task Calls_from_many_threads_each_get_their_own_answer()
    {
        // The signature carries the data it was asked for.
        var stream = new AgentStream(request => [14, .. Field([.. Field("ssh-ed25519"), .. Field(DataOf(request))])])
        {
            ReadSize = 7,
        };
        await using SshAgentClient client = await ConnectAsync(stream);

        byte[][] answers = await Task.WhenAll(
            Enumerable
                .Range(0, 16)
                .Select(i =>
                    Task.Run(
                        async () =>
                        {
                            byte[] last = [];
                            for (int round = 0; round < 25; round++)
                            {
                                byte[] data = Number((uint)((i * 1_000) + round));
                                last = await client.SignAsync(Identity(), SshSignatureAlgorithm.Ed25519, data, Token);
                                byte[] expected = [.. Field("ssh-ed25519"), .. Field(data)];
                                Assert.Equal(expected, last);
                            }

                            return last;
                        },
                        Token
                    )
                )
        );

        Assert.Equal(16, answers.Length);

        static byte[] DataOf(byte[] request) => request[(1 + 4 + KeyBlob(Ed25519).Length + 4)..^4];
    }

    [Fact(Timeout = Limit)]
    public async Task A_call_cancelled_while_it_waits_for_its_turn_changes_nothing()
    {
        var stream = new AgentStream();
        await using SshAgentClient client = await ConnectAsync(stream);
        using var cancel = new CancellationTokenSource();
        Task<IReadOnlyList<SshAgentIdentity>> list = client.GetIdentitiesAsync(Token);
        Task<byte[]> cancelled = SignAsync(client, cancel.Token);
        Task<byte[]> next = SignAsync(client, Token);

        await cancel.CancelAsync();
        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        Assert.Equal(cancel.Token, error.CancellationToken);

        stream.Send(Message(KeyList));
        stream.Send(Message(SignAnswer));
        Assert.Equal(4, (await list).Count);
        Assert.Equal(Signature(Ed25519, 0), await next);
        byte[] requests = [.. Message([11]), .. Message(SignRequest(KeyBlob(Ed25519), DataToSign, 0))];
        Assert.Equal(requests, stream.Written);
        Assert.False(stream.Closed.IsCompleted);
    }

    [Fact(Timeout = Limit)]
    public async Task A_call_with_a_cancelled_token_changes_nothing()
    {
        var stream = new AgentStream(Answer);
        await using SshAgentClient client = await ConnectAsync(stream);
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetIdentitiesAsync(cancel.Token));

        Assert.Empty(stream.Written);
        Assert.Equal(4, (await client.GetIdentitiesAsync(Token)).Count);
    }

    // The answer comes late, when nobody waits for it any more, and it must not be the next call's.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_call_cancelled_under_way_ends_the_connection(bool streamIgnoresToken)
    {
        var stream = new AgentStream { IgnoresToken = streamIgnoresToken };
        await using SshAgentClient client = await ConnectAsync(stream);
        using var cancel = new CancellationTokenSource();
        Task<IReadOnlyList<SshAgentIdentity>> list = client.GetIdentitiesAsync(cancel.Token);
        Task<byte[]> waiting = SignAsync(client, Token);
        stream.Send(Message(KeyList)[..20]);

        await cancel.CancelAsync();
        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => list);

        Assert.Equal(cancel.Token, error.CancellationToken);
        Assert.True(stream.Closed.IsCompleted);
        await AssertUnavailableAsync(() => waiting);
        await AssertUnavailableAsync(() => SignAsync(client, Token));
        await AssertUnavailableAsync(() => client.GetIdentitiesAsync(Token));
        Assert.Equal(Message([11]), stream.Written);
    }

    [Fact(Timeout = Limit)]
    public async Task A_cancelled_call_does_not_wait_for_its_stream_to_close()
    {
        var stream = new AgentStream { IgnoresToken = true, Closing = new TaskCompletionSource().Task };
        SshAgentClient client = await ConnectAsync(stream);
        using var cancel = new CancellationTokenSource();
        Task<IReadOnlyList<SshAgentIdentity>> list = client.GetIdentitiesAsync(cancel.Token);

        await cancel.CancelAsync();

        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => list.WaitAsync(Token));
        Assert.Equal(cancel.Token, error.CancellationToken);
        await AssertUnavailableAsync(() => client.GetIdentitiesAsync(Token));
    }

    // A stream that does not look at its token may still write into the buffer of the cancelled call, so nobody else gets it.
    [Fact(Timeout = Limit)]
    public async Task The_buffer_of_a_read_that_goes_on_is_not_given_to_another()
    {
        var stream = new AgentStream(endsReadsInline: true) { IgnoresToken = true, ClosingEndsReads = false };
        SshAgentClient client = await ConnectAsync(stream);
        using var cancel = new CancellationTokenSource();
        Task<IReadOnlyList<SshAgentIdentity>> list = client.GetIdentitiesAsync(cancel.Token);
        stream.Send(Message(KeyList)[..^1]);
        Assert.True(MemoryMarshal.TryGetArray<byte>(stream.Destination, out ArraySegment<byte> destination));

        // The pool gives a thread the array that it has returned last. So all of this has to stay on one thread.
        cancel.Cancel();
        byte[] next = RemoteBuffers.Rent(KeyList.Length);

        Assert.NotSame(destination.Array, next);
        RemoteBuffers.Return(next);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => list);
    }

    // The read of the cancelled call fails when nobody waits for it any more.
    [Fact(Timeout = Limit)]
    public async Task What_a_cancelled_call_leaves_behind_is_observed() =>
        await LateFailure.IsObservedAsync(async late =>
        {
            var stream = new AgentStream(endsReadsInline: true) { IgnoresToken = true, ClosingEndsReads = false };
            SshAgentClient client = await ConnectAsync(stream);
            using var cancel = new CancellationTokenSource();
            Task<IReadOnlyList<SshAgentIdentity>> list = client.GetIdentitiesAsync(cancel.Token);

            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => list);
            Assert.True(stream.Closed.IsCompleted);

            // It has failed when this returns.
            stream.End(late);
        });

    [Fact(Timeout = Limit)]
    public async Task A_call_that_fails_under_way_ends_the_connection()
    {
        var broken = new IOException("broken");
        (string Name, AgentStream Stream, SshAgentError Reason, Exception? Cause)[] rows =
        [
            ("the write fails", new AgentStream { WriteError = broken }, SshAgentError.Unavailable, broken),
            ("the read fails", Ended([], broken), SshAgentError.Unavailable, broken),
            ("the read fails inside", Ended(Message(KeyList)[..30], broken), SshAgentError.Unavailable, broken),
            ("another answer", new AgentStream(_ => [6]), SshAgentError.Malformed, null),
            ("a cut list", new AgentStream(_ => KeyList[..^1]), SshAgentError.Malformed, null),
            ("a list and more", new AgentStream(_ => [.. KeyList, 0]), SshAgentError.Malformed, null),
            ("no type", new AgentStream(_ => []), SshAgentError.Malformed, null),
        ];
        foreach ((string name, AgentStream stream, SshAgentError reason, Exception? cause) in rows)
        {
            await using SshAgentClient client = await ConnectAsync(stream);

            SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() => client.GetIdentitiesAsync(Token));

            Assert.True(error.Reason == reason, $"{name}: {error}");
            Assert.True(cause is null || ReferenceEquals(cause, error.InnerException), $"{name}: {error}");
            Assert.True(stream.Closed.IsCompleted, name);
            int written = stream.Written.Length;
            await AssertUnavailableAsync(() => SignAsync(client, Token));
            Assert.True(written == stream.Written.Length, name);
        }
    }

    // An agent that hangs up in the middle of anything is one that is not there, never one whose answer was short.
    [Fact(Timeout = Limit)]
    public async Task An_agent_may_hang_up_at_every_byte()
    {
        byte[] answer = Message([12, .. Number(1), .. Field(KeyBlob(Ed25519)), .. Field("one")]);
        for (int sent = 0; sent < answer.Length; sent++)
        {
            AgentStream stream = Ended(answer[..sent]);
            await using SshAgentClient client = await ConnectAsync(stream);

            SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() => client.GetIdentitiesAsync(Token));

            Assert.True(error.Reason == SshAgentError.Unavailable, $"after {sent} bytes: {error}");
            Assert.True(stream.Closed.IsCompleted, $"after {sent} bytes");
        }
    }

    [Fact(Timeout = Limit)]
    public async Task A_stream_that_gives_up_by_itself_passes_its_cancellation_on()
    {
        var gaveUp = new OperationCanceledException("enough");
        AgentStream stream = Ended([], gaveUp);
        await using SshAgentClient client = await ConnectAsync(stream);

        OperationCanceledException error = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            client.GetIdentitiesAsync(Token)
        );

        Assert.Same(gaveUp, error);
        Assert.True(stream.Closed.IsCompleted);
        await AssertUnavailableAsync(() => client.GetIdentitiesAsync(Token));
    }

    // All three are whole answers. An agent that cannot use one key may well sign with the next.
    [Fact(Timeout = Limit)]
    public async Task A_refusal_and_a_signature_that_is_not_the_wanted_one_leave_the_connection_open()
    {
        var answers = new Queue<byte[]>([
            [5],
            [14, .. Field(Signature(Rsa, 0))],
            [14, .. Field([.. Field("ssh-ed25519"), .. Field(new byte[40_000])])],
            SignAnswer,
            KeyList,
        ]);
        var stream = new AgentStream(_ => answers.Dequeue());
        await using SshAgentClient client = await ConnectAsync(stream);

        SshAgentException refused = await Assert.ThrowsAsync<SshAgentException>(() => SignAsync(client, Token));
        SshAgentException other = await Assert.ThrowsAsync<SshAgentException>(() => SignAsync(client, Token));
        SshAgentException tooLong = await Assert.ThrowsAsync<SshAgentException>(() => SignAsync(client, Token));

        Assert.Equal(SshAgentError.Refused, refused.Reason);
        Assert.Equal(SshAgentError.Malformed, other.Reason);
        Assert.Equal(SshAgentError.Malformed, tooLong.Reason);
        Assert.Equal(Signature(Ed25519, 0), await SignAsync(client, Token));
        Assert.Equal(4, (await client.GetIdentitiesAsync(Token)).Count);
        Assert.False(stream.Closed.IsCompleted);
    }

    [Fact(Timeout = Limit)]
    public async Task Disposing_ends_the_call_under_way_and_those_that_wait()
    {
        var stream = new AgentStream();
        SshAgentClient client = await ConnectAsync(stream);
        Task<IReadOnlyList<SshAgentIdentity>> list = client.GetIdentitiesAsync(Token);
        Task<byte[]> waiting = SignAsync(client, Token);

        await client.DisposeAsync();

        Assert.True(stream.Closed.IsCompleted);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => list);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => waiting);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.GetIdentitiesAsync(Token));
        Assert.Equal(Message([11]), stream.Written);
        await client.DisposeAsync();
    }

    [Fact(Timeout = Limit)]
    public async Task Disposing_never_throws()
    {
        var stream = new AgentStream { CloseError = new IOException("the stream does not close") };
        SshAgentClient client = await ConnectAsync(stream);

        await client.DisposeAsync();

        Assert.True(stream.Closed.IsCompleted);
    }

    private static async Task AssertUnavailableAsync(Func<Task> call)
    {
        SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(call);
        Assert.Equal(SshAgentError.Unavailable, error.Reason);
        Assert.NotNull(error.InnerException);
    }

    // An agent that sends these bytes, whatever it is asked, and then nothing more.
    private static AgentStream Ended(byte[] sent, Exception? error = null)
    {
        var stream = new AgentStream();
        stream.Send(sent);
        stream.End(error);
        return stream;
    }

    private static SshAgentIdentity Identity() => new(SshPublicKey.FromBlob(KeyBlob(Ed25519)), "");

    private static Task<byte[]> SignAsync(SshAgentClient client, CancellationToken cancellationToken) =>
        client.SignAsync(Identity(), SshSignatureAlgorithm.Ed25519, DataToSign, cancellationToken);

    private static Task<SshAgentClient> ConnectAsync(Stream stream) =>
        SshAgentClient.ConnectAsync(new StubConnector(stream), cancellationToken: Token);
}
