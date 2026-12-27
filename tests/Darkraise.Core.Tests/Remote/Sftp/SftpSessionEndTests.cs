using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Sftp;

// The ends of a session. Whoever ends it, and whatever is under way by then, each call hears of it, and all hear the same.
public sealed class SftpSessionEndTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task Disposing_ends_every_call_and_closes_the_channel_once()
    {
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 1 });
        SftpSession session = link.Session;
        SftpCall started = link.Read();
        Task place = session.TakePlaceAsync(Token).AsTask();
        Task<SftpReply> waiting = RemoveAsync(session);

        await link.CloseAsync();
        await link.CloseAsync();

        // Whoever waited for a place has one, and Start tells him what it is worth.
        await place.WaitAsync(Token);
        session.Post(new SftpMessage(SftpMessageType.Close));
        Task[] calls = [started.Answer, waiting, link.Read().Answer, link.Read().Answer, RemoveAsync(session)];
        foreach (Task call in calls)
        {
            ObjectDisposedException thrown = await Assert.ThrowsAsync<ObjectDisposedException>(() => call.WaitAsync(Token));
            Assert.Equal(nameof(SftpClient), thrown.ObjectName);
        }

        await session.Completion.WaitAsync(Token);
        Assert.Equal(1, link.Disposals);
        Assert.Single(link.Messages);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task What_still_waits_to_be_written_never_leaves()
    {
        var link = SftpSessionLinkForTests.Open();
        link.HoldsWrites = true;
        SftpCall[] calls = [.. Enumerable.Range(0, 3).Select(_ => Send(link))];
        Assert.Equal(2, link.Writes.Count);
        await link.CloseAsync();
        link.EndWrite();
        link.EndWrite();
        Assert.Equal(2, link.Writes.Count);
        foreach (SftpCall call in calls)
        {
            Assert.IsType<ObjectDisposedException>(await SftpSessionLinkForTests.FailureOfAsync(call.Answer));
        }

        // Too long to share a write with another one.
        static SftpCall Send(SftpSessionLinkForTests link)
        {
            Assert.True(link.Session.TryTakePlace());
            return link.Session.Start(new SftpMessage(SftpMessageType.Write).Bytes(new byte[5_000]), SftpMessageType.Status);
        }
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task The_servers_end_is_a_failure_that_may_pass()
    {
        RemoteConnectionException failure = Assert.IsType<RemoteConnectionException>(
            await FailureOfAllAsync(static session => session.OnEnd(null))
        );

        Assert.True(failure.IsTransient);
        Assert.Equal("The server ended the SFTP session.", failure.Message);
        Assert.Equal(SftpSessionLinkForTests.Endpoint, failure.Endpoint);
    }

    // The connection knows what has happened to it, and says so too when it was disposed on this side: there it is no use to
    // try again.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_end_of_the_connection_is_passed_on_as_it_is(bool isTransient)
    {
        var cause = new RemoteConnectionException(
            "The SSH connection was closed.",
            isTransient,
            SftpSessionLinkForTests.Endpoint
        );

        Assert.Same(cause, await FailureOfAllAsync(session => session.OnEnd(cause)));
    }

    // A listing that brings a name which is none, say.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_caller_can_end_the_session_over_an_answer_that_he_cannot_accept()
    {
        var breach = new RemoteProtocolException("The name is not one.", SftpSessionLinkForTests.Endpoint);

        Assert.Same(breach, await FailureOfAllAsync(session => session.Fail(breach)));
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task Only_the_first_end_counts()
    {
        RemoteConnectionException cause = Lost();

        var disposed = SftpSessionLinkForTests.Open();
        await disposed.CloseAsync();
        disposed.Session.OnEnd(cause);
        disposed.Session.Fail(new RemoteProtocolException("The name is not one.", SftpSessionLinkForTests.Endpoint));
        await disposed.Session.Completion.WaitAsync(Token);
        Assert.IsType<ObjectDisposedException>(await SftpSessionLinkForTests.FailureOfAsync(disposed.Read().Answer));
        Assert.Equal(1, disposed.Disposals);

        var lost = SftpSessionLinkForTests.Open();
        lost.Session.OnEnd(cause);
        lost.Session.OnEnd(null);
        await lost.CloseAsync();
        Assert.Same(cause, await SftpSessionLinkForTests.FailureOfAsync(lost.Session.Completion));
        Assert.Same(cause, await SftpSessionLinkForTests.FailureOfAsync(lost.Read().Answer));
        Assert.Equal(1, lost.Disposals);
    }

    // A program may ask a session that has ended again and again. All its calls get the one exception, whose trace would grow
    // with each of them if each threw it anew. The bound leaves room for frames that change when the JIT optimizes a method.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_trace_of_the_end_does_not_grow_with_the_calls(bool isDisposed)
    {
        var link = SftpSessionLinkForTests.Open();
        if (isDisposed)
        {
            await link.CloseAsync();
        }
        else
        {
            link.Session.OnEnd(Lost());
        }

        int afterTen = await TraceAfterAsync(10);
        int afterThousand = await TraceAfterAsync(1_000);

        Assert.InRange(afterThousand, 1, 2 * afterTen);

        async Task<int> TraceAfterAsync(int calls)
        {
            Exception? end = null;
            for (int i = 0; i < calls; i++)
            {
                end = await SftpSessionLinkForTests.FailureOfAsync(RemoveAsync(link.Session));
                Assert.NotNull(end);
                Assert.Same(end, await SftpSessionLinkForTests.FailureOfAsync(link.Read().Answer));
            }

            return end?.StackTrace?.Length ?? 0;
        }
    }

    // The receive loop may be in the session at that moment, or bring what the server had sent before: it may make one more call
    // after the channel was closed. The session does nothing with it. How much of the DATA has come: a part of its length, of its
    // id, of the length of its bytes, of the bytes.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(11)]
    [InlineData(15)]
    public async Task A_session_can_be_disposed_in_the_middle_of_an_answer(int come)
    {
        var logger = new RecordingLogger();
        var link = SftpSessionLinkForTests.Open(logger: logger);
        SftpCall read = link.Read(maxData: 10);
        byte[] answer = SftpPeerMessages.Data(read.Id, "0123456789"u8);
        link.Say(answer[..come]);

        await link.CloseAsync();
        string[] lines = [.. logger.Lines];
        long[] rented = SftpSessionLinkForTests.RentedBy(() =>
        {
            link.Say(answer[come..], answer, [255, 255, 255, 255]);
            link.Session.OnEnd(null);
            link.Session.OnEnd(Lost());
        });

        Assert.Empty(rented);
        Assert.Equal(lines, logger.Lines);
        Assert.Single(link.Messages);
        Assert.IsType<ObjectDisposedException>(await SftpSessionLinkForTests.FailureOfAsync(read.Answer));
        await link.Session.Completion.WaitAsync(Token);
        Assert.Equal(1, link.Disposals);
    }

    // The logger is code of the application, and it is called on the receive loop, in the middle of an answer.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_session_can_be_disposed_from_inside_the_receive_loop()
    {
        Action? onLine = null;
        var link = SftpSessionLinkForTests.Open(logger: new SftpSessionLoggerForTests(_ => onLine?.Invoke()));
        SftpCall read = link.Read(maxData: 10);
        Task closing = Task.CompletedTask;
        onLine = () => closing = link.Session.DisposeAsync().AsTask();

        link.Say(SftpPeerMessages.Data(read.Id, "0123456789"u8));

        await closing.WaitAsync(Token);
        Assert.IsType<ObjectDisposedException>(await SftpSessionLinkForTests.FailureOfAsync(read.Answer));
        await link.Session.Completion.WaitAsync(Token);
        Assert.Equal(1, link.Disposals);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_link_that_cannot_be_closed_is_as_good_as_closed()
    {
        var link = SftpSessionLinkForTests.Open();
        link.Closing = static () => throw new IOException("The channel is gone.");

        await link.CloseAsync();

        await link.Session.Completion.WaitAsync(Token);
        Assert.Equal(1, link.Disposals);
    }

    // A transfer that waits for room must not wait for answers that never come.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task The_shares_of_a_window_come_back_when_the_session_ends()
    {
        var link = SftpSessionLinkForTests.Open();
        var window = new SftpWindow(link.Session);
        int size = (int)window.Size;
        Assert.True(window.TryTake(size));
        link.Start(SftpMessageType.Read, SftpMessageType.Data, maxData: 100, window, share: size);
        Task room = window.TakeAsync(1_000, Token).AsTask();
        Assert.False(room.IsCompleted);

        await link.CloseAsync();
        await room.WaitAsync(Token);

        // The request that it wanted the room for gives it back at once.
        SftpCall late = link.Start(SftpMessageType.Read, SftpMessageType.Data, maxData: 100, window, share: 1_000);
        Assert.IsType<ObjectDisposedException>(await SftpSessionLinkForTests.FailureOfAsync(late.Answer));
        Assert.True(window.TryTake((int)window.Size));
    }

    // An answer that arrives at that moment belongs either to its call or to the end, and never to both: room that came back twice
    // would let a transfer have more under way than its window.
    [Fact(Timeout = 60_000)]
    public async Task What_an_answer_and_the_end_both_reach_for_comes_back_once()
    {
        const int Rounds = 300;
        const int Reads = 20;
        const int Share = 1_000;
        for (int round = 0; round < Rounds; round++)
        {
            var link = SftpSessionLinkForTests.Open();
            var window = new SftpWindow(link.Session);
            Assert.True(window.TryTake(Reads * Share));
            SftpCall[] reads =
            [
                .. Enumerable
                    .Range(0, Reads)
                    .Select(_ => link.Start(SftpMessageType.Read, SftpMessageType.Data, 100, window, Share)),
            ];
            byte[][] answers = [.. reads.Select(static read => SftpPeerMessages.Data(read.Id, [1, 2, 3]))];
            var isReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task closing = Task.Run(
                () =>
                {
                    isReady.SetResult();
                    Thread.SpinWait(round % 100 * 50);
                    return link.CloseAsync();
                },
                Token
            );
            await isReady.Task;
            link.Say(answers);
            await closing;
            foreach (SftpCall read in reads)
            {
                if (read.Answer.IsCompletedSuccessfully)
                {
                    (await read.Answer).Dispose();
                }
            }

            int all = (int)window.Size;
            Assert.True(window.TryTake(all), "Some room has not come back.");
            Assert.False(window.TryTake(1), "Some room has come back twice.");
        }
    }

    // Four callers on threads of their own. The server answers so many requests and then ends the session.
    [Fact(Timeout = 60_000)]
    public async Task No_call_is_forgotten_when_the_session_ends_among_many()
    {
        const int Callers = 4;
        const int Requests = 500;
        const int Answers = 700;
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 4 });
        int answered = 0;
        link.Answers = message =>
        {
            if (answered == Answers)
            {
                link.Session.OnEnd(null);
                return null;
            }

            answered++;
            return SftpPeerMessages.Status(message.Id, SftpError.None);
        };

        Exception?[][] outcomes = await Task.WhenAll(Enumerable.Range(0, Callers).Select(_ => Task.Run(AskAsync, Token)))
            .WaitAsync(Token);

        Exception? end = await SftpSessionLinkForTests.FailureOfAsync(link.Session.Completion);
        Assert.IsType<RemoteConnectionException>(end);
        Exception?[] all = [.. outcomes.SelectMany(static some => some)];
        Assert.Equal(Answers, all.Count(static failure => failure is null));
        Assert.Equal(Callers * Requests - Answers, all.Count(failure => ReferenceEquals(failure, end)));

        async Task<Exception?[]> AskAsync()
        {
            Task<SftpReply>[] calls = [.. Enumerable.Range(0, Requests).Select(_ => RemoveAsync(link.Session))];
            var failures = new Exception?[Requests];
            for (int i = 0; i < Requests; i++)
            {
                Task<SftpReply> call = calls[i];
                failures[i] = await Record.ExceptionAsync(() => call.WaitAsync(Token));
            }

            return failures;
        }
    }

    // A piece that is read ahead has nobody who waits for it when the transfer has failed already, and few look at Completion.
    [Theory(Timeout = 60_000)]
    [InlineData("the connection is lost")]
    [InlineData("a write fails")]
    [InlineData("the opening fails")]
    public Task A_failure_that_nobody_waits_for_ends_no_process(string how) =>
        LateFailure.IsObservedAsync(async late =>
        {
            var cause = new RemoteConnectionException("Lost.", isTransient: true, SftpSessionLinkForTests.Endpoint, late);
            var link = new SftpSessionLinkForTests();
            if (how == "the opening fails")
            {
                Task<SftpSession> opening = link.OpenAsync(Token, sink => sink.OnEnd(cause));
                Assert.Same(cause, await Record.ExceptionAsync(() => opening.WaitAsync(Token)));
                return;
            }

            link = SftpSessionLinkForTests.Open();
            link.HoldsWrites = true;
            link.Read();
            link.Read().Abandon();
            if (how == "a write fails")
            {
                link.EndWrite(late);
                await link.Clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(1));
            }
            else
            {
                link.Session.OnEnd(cause);
            }

            // Not awaited, for that would look at its exception.
            while (!link.Session.Completion.IsCompleted)
            {
                Token.ThrowIfCancellationRequested();
                await Task.Yield();
            }
        });

    // What a session that ends in this way tells its callers: the one whose request is open, the one that waits for a place, one
    // that comes later, and whoever looks at Completion.
    private static async Task<RemoteException> FailureOfAllAsync(Action<SftpSession> end)
    {
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 1 });
        SftpSession session = link.Session;
        SftpCall started = link.Read();
        Task place = session.TakePlaceAsync(Token).AsTask();
        Task<SftpReply> waiting = RemoveAsync(session);

        end(session);

        RemoteException failure = await Assert.ThrowsAnyAsync<RemoteException>(() => session.Completion.WaitAsync(Token));
        Assert.Same(failure, await SftpSessionLinkForTests.FailureOfAsync(started.Answer));
        Assert.Same(failure, await Record.ExceptionAsync(() => waiting.WaitAsync(Token)));
        Assert.Same(failure, await SftpSessionLinkForTests.FailureOfAsync(link.Read().Answer));
        await place.WaitAsync(Token);
        Assert.Equal(1, link.Disposals);
        Assert.Single(link.Messages);
        return failure;
    }

    private static Task<SftpReply> RemoveAsync(SftpSession session) =>
        session.CallAsync(new SftpMessage(SftpMessageType.Remove), SftpMessageType.Status, Token);

    private static RemoteConnectionException Lost() =>
        new("The server has answered nothing for a while.", isTransient: true, SftpSessionLinkForTests.Endpoint);
}
