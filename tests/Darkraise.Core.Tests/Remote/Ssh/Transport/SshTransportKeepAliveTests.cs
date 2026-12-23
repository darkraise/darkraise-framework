using Darkraise.Remote;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// A silent server is asked whether it is still there, and given up when it does not say so for long enough.
public sealed class SshTransportKeepAliveTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    private readonly ManualClock _clock = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The first interval without a sign of life asks. Each further one brings no answer, and with the third of those the
    // connection is over.
    [Fact(Timeout = 30_000)]
    public async Task A_server_that_stays_silent_is_given_up_after_so_many_questions()
    {
        await using TransportRun run = Run(WithoutAnswers);
        TransportHandler handler = await LogInAsync(run);
        Task<byte[]> question = run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);

        _clock.Advance(Interval - Tick);
        await run.Peer.SendAsync(new byte[] { 200 });
        await run.Peer.ReceivedAsync(SshMessage.Unimplemented, Token);
        Assert.False(question.IsCompleted);

        // That was a sign of life, so the interval begins again.
        for (int unanswered = 0; unanswered < 3; unanswered++)
        {
            _clock.Advance(Interval);
            Assert.Equal(TransportMessage.GlobalRequest("keepalive@openssh.com", wantsReply: true), await question);
            Assert.False(run.Transport.Closed.IsCompleted);
            question = run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
        }

        _clock.Advance(Interval);

        RemoteTimeoutException silent = await Assert.ThrowsAsync<RemoteTimeoutException>(() => run.Transport.Closed);
        Assert.Equal(RemotePhase.KeepAlive, silent.Phase);
        Assert.Contains("KeepAlive", silent.Message, StringComparison.Ordinal);
        Assert.Equal(TransportRun.Endpoint, silent.Endpoint);
        Assert.True(silent.IsTransient);
        Assert.Same(silent, await handler.Closed);
        await Assert.ThrowsAsync<EndOfStreamException>(() => question);
    }

    // Whatever the server sends is a sign of life, at the last moment too. A clock that calls back late must not count the
    // interval before it.
    [Theory(Timeout = 30_000)]
    [InlineData(0)]
    [InlineData(10)]
    public async Task Anything_that_comes_starts_the_count_again(int secondsLater)
    {
        await using TransportRun run = Run(WithoutAnswers);
        await LogInAsync(run);
        await AskAsync(run, times: 3);

        // One more interval would end the connection.
        _clock.Advance(TimeSpan.FromSeconds(secondsLater));
        await SendMarkerAsync(run);
        _clock.Advance(Interval);
        await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
        await AskAsync(run, times: 2);
        Assert.False(run.Transport.Closed.IsCompleted);

        _clock.Advance(Interval);
        await Assert.ThrowsAsync<RemoteTimeoutException>(() => run.Transport.Closed);
    }

    // An interval counts from the last bytes, not from the last question.
    [Fact(Timeout = 30_000)]
    public async Task A_server_that_sends_is_not_asked()
    {
        await using TransportRun run = Run();
        await LogInAsync(run);

        for (int i = 0; i < 5; i++)
        {
            _clock.Advance(Interval - Tick);
            await SendMarkerAsync(run);
        }

        Task<byte[]> question = run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
        Assert.False(question.IsCompleted);
        _clock.Advance(Interval);
        await question;
        await run.EndAsync();
    }

    [Fact(Timeout = 30_000)]
    public async Task A_server_that_answers_is_asked_for_as_long_as_the_connection_lasts()
    {
        await using TransportRun run = Run();
        TransportHandler handler = await LogInAsync(run);

        for (int i = 0; i < 10; i++)
        {
            await AskAsync(run, times: 1);

            // The answer has come once this request's has, and the layer above sees that one only.
            handler.Send(TransportMessage.GlobalRequest("round-trip@peer.test", wantsReply: true));
            await handler.ReceiveAsync(SshMessage.RequestSuccess);
            await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
        }

        await run.EndAsync();
    }

    // A server must end a connection that sends a global request before the login has succeeded (RFC 4252 section 6), and
    // Dropbear does. So a person may think about the password for as long as it takes.
    [Fact(Timeout = 30_000)]
    public async Task Nothing_is_asked_before_the_user_is_logged_in()
    {
        await using TransportRun run = Run();
        TransportHandler handler = await run.AttachAsync();
        handler.Send(TransportMessage.ServiceRequest);
        await handler.ReceiveAsync(SshMessage.ServiceAccept);

        for (int i = 0; i < 10; i++)
        {
            _clock.Advance(Interval);
        }

        handler.Send(TransportMessage.Password);
        await handler.ReceiveAsync(SshMessage.UserAuthSuccess);
        await TransportRun.UntilAsync(() => _clock.Armed == 1);
        Task<byte[]> question = run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
        Assert.False(question.IsCompleted);
        _clock.Advance(Interval);
        await question;
        await run.EndAsync();
    }

    // The exchange has a limit of its own. The server's KEXINIT is withheld for ten intervals here.
    [Fact(Timeout = 30_000)]
    public async Task Nobody_is_asked_while_keys_are_exchanged()
    {
        byte[]? withheld = null;
        bool hasLoggedIn = false;
        await using TransportRun run = Run(payload =>
        {
            if (payload.Span[0] != SshMessage.KexInit || !Volatile.Read(ref hasLoggedIn))
            {
                return [payload];
            }

            Volatile.Write(ref withheld, payload.ToArray());
            return [];
        });
        await LogInAsync(run);
        Volatile.Write(ref hasLoggedIn, true);
        run.Transport.RequestRekey();
        await TransportRun.UntilAsync(() => Volatile.Read(ref withheld) is not null);
        Task<byte[]> question = run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);

        for (int i = 0; i < 10; i++)
        {
            _clock.Advance(Interval);
        }

        Assert.False(run.Transport.Closed.IsCompleted);
        await run.Peer.SendAsync(withheld!);
        await run.Peer.ReceivedAsync(SshMessage.NewKeys, Token);
        await run.Peer.ReceivedAsync(SshMessage.NewKeys, Token);
        await SendMarkerAsync(run);
        Assert.False(question.IsCompleted);
        _clock.Advance(Interval);
        await question;
        await run.EndAsync();
    }

    // The question cannot leave, for the server does not read, and the intervals count all the same.
    [Fact(Timeout = 30_000)]
    public async Task A_server_that_does_not_read_is_given_up_as_well()
    {
        await using TransportRun run = Run();
        await LogInAsync(run);
        await run.StopWritingAsync();

        for (int i = 0; i < 4; i++)
        {
            Assert.False(run.Transport.Closed.IsCompleted);
            _clock.Advance(Interval);
        }

        // The write that is stuck has another second.
        await _clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(1));
        RemoteTimeoutException silent = await Assert.ThrowsAsync<RemoteTimeoutException>(() => run.Transport.Closed);
        Assert.Equal(RemotePhase.KeepAlive, silent.Phase);
    }

    // Questions do not pile up: a server that reads again finds one.
    [Fact(Timeout = 30_000)]
    public async Task A_question_that_has_not_left_is_not_asked_twice()
    {
        await using TransportRun run = Run();
        await LogInAsync(run);
        await run.StopWritingAsync();
        for (int i = 0; i < 3; i++)
        {
            _clock.Advance(Interval);
        }

        run.Wire.GoOnWriting();
        await run.RoundTripAsync();

        List<string> requests = [];
        for (int i = 0; i < 3; i++)
        {
            var request = new WireReader(await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token), "The request");
            _ = request.ReadByte();
            requests.Add(request.ReadText());
        }

        Assert.Equal(["stuck@peer.test", "keepalive@openssh.com", "round-trip@peer.test"], requests);
        await run.EndAsync();
    }

    [Fact(Timeout = 30_000)]
    public async Task Zero_turns_it_off()
    {
        await using var run = new TransportRun(_clock) { KeepAliveInterval = TimeSpan.Zero };
        await run.LogInAsync();
        await run.RoundTripAsync();

        Assert.Equal(0, _clock.Armed);
        await run.EndAsync();
    }

    private TransportRun Run(Func<ReadOnlyMemory<byte>, IReadOnlyList<ReadOnlyMemory<byte>>>? outgoing = null) =>
        new(_clock, new SshServerPeerOptions { Time = _clock, Outgoing = outgoing })
        {
            KeepAliveInterval = Interval,
            RekeyTimeout = Timeout.InfiniteTimeSpan,
        };

    // Returns once the first interval runs.
    private async Task<TransportHandler> LogInAsync(TransportRun run)
    {
        TransportHandler handler = await run.LogInAsync();
        await TransportRun.UntilAsync(() => _clock.Armed == 1);
        return handler;
    }

    // So many intervals, each of which sends a question.
    private async Task AskAsync(TransportRun run, int times)
    {
        for (int i = 0; i < times; i++)
        {
            _clock.Advance(Interval);
            await run.Peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
        }
    }

    // Something that the server says by itself, and that has been read when this returns.
    private static async Task SendMarkerAsync(TransportRun run)
    {
        await run.Peer.SendAsync(TransportMessage.GlobalRequest("marker@peer.test", wantsReply: false));
        await run.Handler.ReceiveAsync(SshMessage.GlobalRequest);
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> WithoutAnswers(ReadOnlyMemory<byte> payload) =>
        payload.Span[0] is SshMessage.RequestSuccess or SshMessage.RequestFailure ? [] : [payload];
}
