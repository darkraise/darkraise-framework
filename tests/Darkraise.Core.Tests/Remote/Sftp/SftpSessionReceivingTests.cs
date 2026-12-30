using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// What a session makes of the server's bytes: answers in any order and in any pieces, malformed ones, and those that nobody waits
// for any more.
public sealed class SftpSessionReceivingTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(13)]
    [InlineData(1_000)]
    public async Task Answers_come_in_any_order_and_in_any_pieces(int piece)
    {
        var link = SftpSessionLinkForTests.Open();
        SftpCall read = link.Read(maxData: 5);
        SftpCall open = link.Start(SftpMessageType.Open, SftpMessageType.Handle);
        SftpCall remove = link.Start(SftpMessageType.Remove, SftpMessageType.Status);
        SftpCall list = link.Start(SftpMessageType.ReadDir, SftpMessageType.Name);
        SftpCall behindTheEnd = link.Read(maxData: 5);
        byte[] endOfFile = SftpPeerMessages.Status(list.Id, SftpError.EndOfFile);
        byte[] success = SftpPeerMessages.Status(remove.Id, SftpError.None);
        byte[] answers =
        [
            .. endOfFile,
            .. SftpPeerMessages.Handle(open.Id, "h1"u8),
            .. SftpPeerMessages.Data(behindTheEnd.Id, []),
            .. success,
            .. SftpPeerMessages.Data(read.Id, "hello"u8),
        ];

        link.Session.OnData([]);
        link.SayInPieces(answers, piece);

        await SftpSessionLinkForTests.ExpectAsync(read, SftpMessageType.Data, "hello"u8.ToArray());
        await SftpSessionLinkForTests.ExpectAsync(open, SftpMessageType.Handle, SftpSessionLinkForTests.Text("h1"));
        await SftpSessionLinkForTests.ExpectAsync(remove, SftpMessageType.Status, success[9..]);
        await SftpSessionLinkForTests.ExpectAsync(list, SftpMessageType.Status, endOfFile[9..]);
        await SftpSessionLinkForTests.ExpectAsync(behindTheEnd, SftpMessageType.Data, []);
        Assert.False(link.Session.Completion.IsCompleted);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_long_run_of_answers_can_be_cut_anywhere()
    {
        var random = new Random(3);
        var link = SftpSessionLinkForTests.Open();
        var calls = new List<(SftpCall Call, byte[] Data)>();
        for (int i = 0; i < 300; i++)
        {
            byte[] data = new byte[random.Next(200)];
            random.NextBytes(data);
            calls.Add((link.Read(maxData: 200), data));
        }

        (SftpCall Call, byte[] Data)[] shuffled = [.. calls];
        random.Shuffle(shuffled);
        byte[] answers = [.. shuffled.SelectMany(answer => SftpPeerMessages.Data(answer.Call.Id, answer.Data))];
        for (int i = 0; i < answers.Length; )
        {
            int count = Math.Min(random.Next(60), answers.Length - i);
            link.Session.OnData(answers.AsSpan(i, count));
            i += count;
        }

        foreach ((SftpCall call, byte[] data) in calls)
        {
            await SftpSessionLinkForTests.ExpectAsync(call, SftpMessageType.Data, data);
        }
    }

    // A server may say more than this version of the protocol has. OpenSSH's client passes over it as well.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(1)]
    [InlineData(1_000)]
    public async Task What_stands_behind_the_last_field_is_passed_over(int piece)
    {
        var link = SftpSessionLinkForTests.Open();
        SftpCall read = link.Read(maxData: 5);
        SftpCall refused = link.Read(maxData: 5);
        SftpCall next = link.Read(maxData: 5);
        byte[] data = [.. SftpSessionLinkForTests.Text("hello"), 1, 2, 3];
        byte[] refusal = [0, 0, 0, 3, .. SftpSessionLinkForTests.Text("no"), .. SftpSessionLinkForTests.Text("en"), 1, 2, 3];
        byte[] answers =
        [
            .. SftpPeerMessages.Message(SftpMessageType.Data, read.Id, data),
            .. SftpPeerMessages.Message(SftpMessageType.Status, refused.Id, refusal),
            .. SftpPeerMessages.Data(next.Id, "world"u8),
        ];

        link.SayInPieces(answers, piece);

        await SftpSessionLinkForTests.ExpectAsync(read, SftpMessageType.Data, "hello"u8.ToArray());
        await SftpSessionLinkForTests.ExpectAsync(refused, SftpMessageType.Status, refusal);
        await SftpSessionLinkForTests.ExpectAsync(next, SftpMessageType.Data, "world"u8.ToArray());
    }

    // Some servers leave out the language, and some the text as well.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_status_may_end_behind_its_code_or_behind_its_text()
    {
        var link = SftpSessionLinkForTests.Open();
        SftpCall write = link.Start(SftpMessageType.Write, SftpMessageType.Status);
        SftpCall read = link.Read();

        link.Say(
            SftpPeerMessages.Message(SftpMessageType.Status, write.Id, [0, 0, 0, 0]),
            SftpPeerMessages.Message(SftpMessageType.Status, read.Id, [0, 0, 0, 1, 0, 0, 0, 1, (byte)'x'])
        );

        await SftpSessionLinkForTests.ExpectAsync(write, SftpMessageType.Status, [0, 0, 0, 0]);
        await SftpSessionLinkForTests.ExpectAsync(read, SftpMessageType.Status, [0, 0, 0, 1, 0, 0, 0, 1, (byte)'x']);
        Assert.False(link.Session.Completion.IsCompleted);
    }

    // Two READs of 5 bytes are open when the answer to the first one comes, whose id each row gets. `Rented` is how many bytes of
    // buffers the session has asked for by the time it finds out.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(1)]
    [InlineData(1_000)]
    public async Task What_is_no_answer_ends_the_session(int piece)
    {
        (string What, string Said, int Rented, Func<uint, byte[]> Answer)[] rows =
        [
            ("a length of 0", "message of 0 bytes", 0, static _ => [0, 0, 0, 0]),
            ("a length of 4", "message of 4 bytes", 0, static _ => [0, 0, 0, 4, 101, 0, 0, 0]),
            ("a length of 262,145", "MaxSftpMessageLength is 262144", 0, static _ => [0, 4, 0, 1]),
            ("a length of 2^32 - 1", "MaxSftpMessageLength is 262144", 0, static _ => [255, 255, 255, 255]),
            ("an id that was never given", "Data for the id 101", 0, static id => SftpPeerMessages.Data(id + 100, "x"u8)),
            ("a second VERSION", "Version for the id 3", 0, static _ => SftpPeerMessages.Version(3)),
            ("a handle", "answered Read with Handle", 0, static id => SftpPeerMessages.Handle(id, "x"u8)),
            (
                "a type that nobody knows",
                "answered Read with 77",
                0,
                static id => SftpPeerMessages.Message((SftpMessageType)77, id, "x"u8)
            ),
            ("a success and no bytes", "with a success", 19, static id => SftpPeerMessages.Status(id, SftpError.None)),
            ("a byte more than was asked for", "6 bytes", 0, static id => SftpPeerMessages.Data(id, new byte[6])),
            (
                "bytes that the message has no room for",
                "Data for Read ends early",
                0,
                static id => SftpPeerMessages.Message(SftpMessageType.Data, id, [0, 0, 0, 2, 1])
            ),
            (
                "2^32 - 1 bytes",
                "Data for Read ends early",
                0,
                static id => SftpPeerMessages.Message(SftpMessageType.Data, id, [255, 255, 255, 255, 1])
            ),
            (
                "three bytes for the length of the bytes",
                "Data for Read ends early",
                0,
                static id => SftpPeerMessages.Message(SftpMessageType.Data, id, [0, 0, 0])
            ),
            (
                "a status without a code",
                "STATUS is malformed",
                0,
                static id => SftpPeerMessages.Message(SftpMessageType.Status, id, [])
            ),
            (
                "a status with three bytes of a code",
                "STATUS is malformed",
                3,
                static id => SftpPeerMessages.Message(SftpMessageType.Status, id, [0, 0, 0])
            ),
            (
                "a status whose text is cut",
                "STATUS is malformed",
                9,
                static id => SftpPeerMessages.Message(SftpMessageType.Status, id, [0, 0, 0, 4, 0, 0, 0, 9, (byte)'x'])
            ),
            (
                "a status whose text has 2^32 - 1 bytes",
                "STATUS is malformed",
                8,
                static id => SftpPeerMessages.Message(SftpMessageType.Status, id, [0, 0, 0, 4, 255, 255, 255, 255])
            ),
            (
                "the same answer twice",
                "Data for the id 1,",
                1,
                static id => [.. SftpPeerMessages.Data(id, "x"u8), .. SftpPeerMessages.Data(id, "x"u8)]
            ),
        ];
        List<string> wrong = [];
        foreach ((string what, string said, int rented, Func<uint, byte[]> answer) in rows)
        {
            Exception? failure = await Record.ExceptionAsync(() => ExpectBreachAsync(answer, piece, said, rented));
            if (failure is not null)
            {
                wrong.Add($"{what}: {failure.Message}");
            }
        }

        Assert.Empty(wrong);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_message_may_be_as_long_as_the_limit_and_no_longer()
    {
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpMessageLength = 40_000 });
        // The length counts the type, the id and the length of the bytes too.
        byte[] data = new byte[40_000 - 9];
        SftpCall read = link.Read(maxData: 40_000);

        link.Say(SftpPeerMessages.Data(read.Id, data));
        await SftpSessionLinkForTests.ExpectAsync(read, SftpMessageType.Data, data);

        // 40,001
        byte[] tooLong = [0, 0, 0x9C, 0x41];
        link.Say(tooLong);
        RemoteProtocolException breach = Assert.IsType<RemoteProtocolException>(
            await SftpSessionLinkForTests.FailureOfAsync(link.Session.Completion)
        );
        Assert.Equal(nameof(RemoteLimits.MaxSftpMessageLength), breach.Limit);
        Assert.Equal("A limit was passed: MaxSftpMessageLength is 40000.", breach.Message);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_buffer_is_rented_once_when_the_header_has_come()
    {
        byte[] data = new byte[261_120];
        new Random(5).NextBytes(data);
        var link = SftpSessionLinkForTests.Open();
        SftpCall read = link.Read(maxData: data.Length);
        byte[] answer = SftpPeerMessages.Data(read.Id, data);

        Assert.Empty(SftpSessionLinkForTests.RentedBy(() => link.Say(answer[..12])));
        Assert.Equal([261_120], SftpSessionLinkForTests.RentedBy(() => link.Say(answer[12..13])));
        Assert.Empty(SftpSessionLinkForTests.RentedBy(() => link.SayInPieces(answer[13..], 32_768)));

        await SftpSessionLinkForTests.ExpectAsync(read, SftpMessageType.Data, data);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task An_answer_that_nobody_waits_for_gets_no_buffer()
    {
        var link = SftpSessionLinkForTests.Open();
        SftpCall left = link.Read(maxData: 100_000);
        SftpCall next = link.Read(maxData: 5);
        left.Abandon();

        byte[] late = SftpPeerMessages.Data(left.Id, new byte[100_000]);
        Assert.Empty(SftpSessionLinkForTests.RentedBy(() => link.SayInPieces(late, 32_768)));
        link.Say(SftpPeerMessages.Data(next.Id, "hello"u8));

        await SftpSessionLinkForTests.ExpectAsync(next, SftpMessageType.Data, "hello"u8.ToArray());
        Assert.True(left.Answer.IsCanceled);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task An_answer_can_be_abandoned_while_it_comes()
    {
        var link = SftpSessionLinkForTests.Open();
        SftpCall left = link.Read(maxData: 10);
        SftpCall next = link.Read(maxData: 5);
        byte[] late = SftpPeerMessages.Data(left.Id, "0123456789"u8);

        link.Say(late[..18]);
        left.Abandon();
        link.Say(late[18..], SftpPeerMessages.Data(next.Id, "hello"u8));

        await SftpSessionLinkForTests.ExpectAsync(next, SftpMessageType.Data, "hello"u8.ToArray());
        Assert.True(left.Answer.IsCanceled);
        Assert.False(link.Session.Completion.IsCompleted);
    }

    // The server would keep it open for as long as the session lasts. How much of the 15 bytes has come when the caller leaves:
    // nothing, the length, the header, one byte of the handle, all.
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(9)]
    [InlineData(14)]
    [InlineData(15)]
    public void A_handle_that_nobody_waits_for_is_closed(int come)
    {
        var link = SftpSessionLinkForTests.Open();
        SftpCall open = link.Start(SftpMessageType.Open, SftpMessageType.Handle);
        byte[] answer = SftpPeerMessages.Handle(open.Id, "h7"u8);

        link.Say(answer[..come]);
        open.Abandon();
        open.Abandon();
        link.Say(answer[come..]);

        Assert.Equal(2, link.Messages.Count);
        SftpSessionLinkForTests.SentMessage close = link.Messages[1];
        Assert.Equal(SftpMessageType.Close, close.Type);
        Assert.Equal(SftpSessionLinkForTests.Text("h7"), close.Body);
        link.Say(SftpPeerMessages.Status(close.Id, SftpError.None));
        Assert.False(link.Session.Completion.IsCompleted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_refusal_that_nobody_waits_for_is_nothing(bool isThere)
    {
        var link = SftpSessionLinkForTests.Open();
        SftpCall open = link.Start(SftpMessageType.Open, SftpMessageType.Handle);
        byte[] refusal = SftpPeerMessages.Status(open.Id, SftpError.PermissionDenied);

        link.Say(isThere ? refusal : []);
        open.Abandon();
        link.Say(isThere ? [] : refusal);

        Assert.Single(link.Messages);
        Assert.False(link.Session.Completion.IsCompleted);
    }

    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_handle_of_257_bytes_ends_the_session_when_nobody_waits_for_it_either(bool isThere)
    {
        var link = SftpSessionLinkForTests.Open();
        SftpCall open = link.Start(SftpMessageType.Open, SftpMessageType.Handle);
        byte[] answer = SftpPeerMessages.Handle(open.Id, new byte[257]);

        link.Say(isThere ? answer : []);
        open.Abandon();
        link.Say(isThere ? [] : answer);

        Assert.IsType<RemoteProtocolException>(await SftpSessionLinkForTests.FailureOfAsync(link.Session.Completion));
        Assert.Single(link.Messages);
    }

    // Everything else of the connection waits until OnData returns.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task No_caller_goes_on_inside_the_receive_loop()
    {
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 2 });
        int loop = 0;
        bool ranThere = false;
        SftpCall read = link.Read(maxData: 5);
        SftpCall other = link.Read(maxData: 5);
        Task place = link.Session.TakePlaceAsync(Token).AsTask();
        Task[] after = [Watch(read.Answer), Watch(place), Watch(other.Answer), Watch(link.Session.Completion)];

        Volatile.Write(ref loop, Environment.CurrentManagedThreadId);
        link.Say(SftpPeerMessages.Data(read.Id, "hello"u8));
        link.Session.OnEnd(null);
        Volatile.Write(ref loop, 0);

        await Task.WhenAll(after).WaitAsync(Token);
        Assert.False(ranThere);

        // While `loop` names this thread, only what runs inside the two calls above can be on it.
        Task Watch(Task task) =>
            task.ContinueWith(
                _ =>
                {
                    if (Volatile.Read(ref loop) == Environment.CurrentManagedThreadId)
                    {
                        Volatile.Write(ref ranThere, true);
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
    }

    [Fact]
    public void The_round_trip_is_the_shortest_from_a_start_to_the_header_of_its_answer()
    {
        var link = SftpSessionLinkForTests.Open();
        SftpSession session = link.Session;
        byte[] answer = SftpPeerMessages.Data(link.Read().Id, "hello"u8);

        link.Clock.Advance(TimeSpan.FromMilliseconds(80));
        link.Say(answer[..8]);
        Assert.Equal(TimeSpan.MaxValue, session.RoundTrip);
        link.Say(answer[8..9]);
        Assert.Equal(TimeSpan.FromMilliseconds(80), session.RoundTrip);
        link.Clock.Advance(TimeSpan.FromSeconds(1));
        link.Say(answer[9..]);
        Assert.Equal(TimeSpan.FromMilliseconds(80), session.RoundTrip);

        SftpCall second = link.Read();
        link.Clock.Advance(TimeSpan.FromMilliseconds(20));
        SftpCall third = link.Read();
        link.Clock.Advance(TimeSpan.FromMilliseconds(10));
        link.Say(SftpPeerMessages.Data(second.Id, "x"u8));
        Assert.Equal(TimeSpan.FromMilliseconds(30), session.RoundTrip);
        link.Say(SftpPeerMessages.Data(third.Id, "x"u8));
        Assert.Equal(TimeSpan.FromMilliseconds(10), session.RoundTrip);

        SftpCall slow = link.Read();
        link.Clock.Advance(TimeSpan.FromMilliseconds(50));
        link.Say(SftpPeerMessages.Data(slow.Id, "x"u8));
        Assert.Equal(TimeSpan.FromMilliseconds(10), session.RoundTrip);
    }

    // An exception that left the receive loop would end the connection, and with it everything else that runs over it.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task What_goes_wrong_on_the_receive_loop_ends_the_session_alone()
    {
        var link = SftpSessionLinkForTests.Open();
        SftpCall read = link.Read(maxData: 5);
        byte[] answer = SftpPeerMessages.Data(read.Id, "hello"u8);
        var accident = new InvalidOperationException("There is no buffer.");
        RemoteBuffers.RequestedForTests = _ => throw accident;
        try
        {
            link.Say(answer);
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }

        RemoteProtocolException breach = Assert.IsType<RemoteProtocolException>(
            await SftpSessionLinkForTests.FailureOfAsync(link.Session.Completion)
        );
        Assert.Same(accident, breach.InnerException);
        Assert.Equal(SftpSessionLinkForTests.Endpoint, breach.Endpoint);
        Assert.Same(breach, await SftpSessionLinkForTests.FailureOfAsync(read.Answer));
        Assert.Equal(1, link.Disposals);
    }

    // Whoever waits, whoever comes later and Completion all get the one exception, and the channel is closed.
    private static async Task ExpectBreachAsync(Func<uint, byte[]> answer, int piece, string message, int rented)
    {
        var link = SftpSessionLinkForTests.Open();
        SftpCall asked = link.Read(maxData: 5);
        SftpCall other = link.Read(maxData: 5);

        // Made outside the count, for the peer writes its messages into rented buffers as well.
        byte[] said = answer(asked.Id);

        long[] lengths = SftpSessionLinkForTests.RentedBy(() => link.SayInPieces(said, piece));

        RemoteProtocolException breach = Assert.IsType<RemoteProtocolException>(
            await SftpSessionLinkForTests.FailureOfAsync(link.Session.Completion)
        );
        Assert.Contains(message, breach.Message, StringComparison.Ordinal);
        Assert.Equal(SftpSessionLinkForTests.Endpoint, breach.Endpoint);
        Assert.Same(breach, await SftpSessionLinkForTests.FailureOfAsync(other.Answer));
        Assert.Same(breach, await SftpSessionLinkForTests.FailureOfAsync(link.Read().Answer));
        Assert.Equal(1, link.Disposals);
        Assert.Equal(2, link.Messages.Count);
        Assert.Equal(rented, lengths.Sum());
    }
}
