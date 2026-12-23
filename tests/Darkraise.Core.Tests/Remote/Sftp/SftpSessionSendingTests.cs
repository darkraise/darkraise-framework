using System.Buffers.Binary;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// How the messages of a session leave: their ids and their order, which of them share a write, whose their bytes are until that
// has ended, and what a failed write does.
public sealed class SftpSessionSendingTests
{
    // What a message has besides the bytes of its string: two lengths, the type and the id.
    private const int Overhead = 13;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task Ids_start_again_behind_the_last_one_and_pass_over_those_that_are_open()
    {
        var link = SftpSessionLinkForTests.Open();
        SftpCall open = link.Read();
        SftpCall answered = link.Read();
        link.Say(SftpPeerMessages.Data(answered.Id, "x"u8));

        link.Session.NextIdForTests = uint.MaxValue - 1;
        SftpCall[] calls = [link.Read(), link.Read(), link.Read(), link.Read()];

        uint[] ids = [.. link.Messages.Select(message => message.Id)];
        Assert.Equal([1, 2, 0xFFFF_FFFE, 0xFFFF_FFFF, 0, 2], ids);
        uint[] known = [.. calls.Select(call => call.Id)];
        Assert.Equal(ids[2..], known);
        link.Say(SftpPeerMessages.Data(0, "zero"u8), SftpPeerMessages.Data(1, "one"u8), SftpPeerMessages.Data(2, "two"u8));
        await SftpSessionLinkForTests.ExpectAsync(calls[2], SftpMessageType.Data, "zero"u8.ToArray());
        await SftpSessionLinkForTests.ExpectAsync(open, SftpMessageType.Data, "one"u8.ToArray());
        await SftpSessionLinkForTests.ExpectAsync(calls[3], SftpMessageType.Data, "two"u8.ToArray());
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task Requests_leave_in_the_order_of_the_calls()
    {
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 2 });

        SftpCall first = link.Read();
        link.Session.Post(new SftpMessage(SftpMessageType.Close));
        Task<SftpReply> second = CallAsync(link, SftpMessageType.Stat);
        Task<SftpReply> third = CallAsync(link, SftpMessageType.LStat);
        // It takes no turn, so it leaves in front of those that wait.
        link.Session.Post(new SftpMessage(SftpMessageType.Close));
        Assert.Equal([SftpMessageType.Read, SftpMessageType.Close, SftpMessageType.Close], link.MessageTypes);

        link.Say(
            SftpPeerMessages.Status(1, SftpError.EndOfFile),
            SftpPeerMessages.Status(2, SftpError.None),
            SftpPeerMessages.Status(3, SftpError.None)
        );

        Assert.Equal(
            [SftpMessageType.Read, SftpMessageType.Close, SftpMessageType.Close, SftpMessageType.Stat, SftpMessageType.LStat],
            link.MessageTypes
        );
        link.Say(SftpPeerMessages.Status(4, SftpError.NoSuchFile), SftpPeerMessages.Status(5, SftpError.NoSuchFile));
        (await first.Answer.WaitAsync(Token)).Dispose();
        (await second.WaitAsync(Token)).Dispose();
        (await third.WaitAsync(Token)).Dispose();
    }

    // Four callers on threads of their own, and never more than eight open requests, so most of them wait for a place.
    [Fact(Timeout = 60_000)]
    public async Task Each_caller_finds_his_own_order_and_his_own_answers_among_many()
    {
        const int Callers = 4;
        const int Requests = 250;
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 8 });
        link.Answers = static message => SftpPeerMessages.Message(SftpMessageType.Attributes, message.Id, message.Body);

        await Task.WhenAll(Enumerable.Range(0, Callers).Select(caller => Task.Run(() => AskAsync((uint)caller), Token)))
            .WaitAsync(Token);

        Assert.Equal(Callers * Requests, link.Messages.Count);
        for (uint caller = 0; caller < Callers; caller++)
        {
            uint[] numbers =
            [
                .. link
                    .Messages.Where(message => BinaryPrimitives.ReadUInt32BigEndian(message.Body) == caller)
                    .Select(message => BinaryPrimitives.ReadUInt32BigEndian(message.Body.AsSpan(4))),
            ];
            Assert.Equal(Enumerable.Range(0, Requests).Select(number => (uint)number), numbers);
        }

        async Task AskAsync(uint caller)
        {
            Task<SftpReply>[] answers =
            [
                .. Enumerable
                    .Range(0, Requests)
                    .Select(number =>
                        link.Session.CallAsync(
                            new SftpMessage(SftpMessageType.Stat).UInt32(caller).UInt32((uint)number),
                            SftpMessageType.Attributes,
                            Token
                        )
                    ),
            ];
            for (int number = 0; number < Requests; number++)
            {
                using SftpReply reply = await answers[number].WaitAsync(Token);
                Assert.Equal(caller, BinaryPrimitives.ReadUInt32BigEndian(reply.Body.Span));
                Assert.Equal((uint)number, BinaryPrimitives.ReadUInt32BigEndian(reply.Body.Span[4..]));
            }
        }
    }

    [Fact]
    public void Two_writes_are_on_their_way_and_no_more()
    {
        var link = SftpSessionLinkForTests.Open();
        link.HoldsWrites = true;
        for (int i = 0; i < 5; i++)
        {
            Send(link, 10_000);
        }

        Assert.Equal(2, link.Writes.Count);
        for (int written = 3; written <= 5; written++)
        {
            link.EndWrite();
            Assert.Equal(written, link.Writes.Count);
            Assert.Equal(2, link.HeldWrites);
        }

        link.EndWrite();
        link.EndWrite();
        Assert.Equal(5, link.Writes.Count);
    }

    // What waits while two writes are on their way, as the lengths of whole messages, and the writes that it leaves in.
    [Fact]
    public void Small_messages_that_wait_together_share_a_write()
    {
        (int[] Messages, int[] Writes)[] rows =
        [
            ([100], [100]),
            ([100, 200, 300], [600]),
            ([4_096, 4_096], [8_192]),
            // One byte more, and a message has a write of its own.
            ([4_096, 4_097, 4_096], [4_096, 4_097, 4_096]),
            ([100, 5_000, 100, 100], [100, 5_000, 200]),
            // A shared write is a packet of the channel at the most.
            ([.. Enumerable.Repeat(4_096, 9)], [32_768, 4_096]),
            ([.. Enumerable.Repeat(4_000, 8), 768], [32_768]),
            ([.. Enumerable.Repeat(4_000, 8), 769, 100], [32_000, 869]),
            ([34_000, 33_000, 13], [34_000, 33_000, 13]),
        ];
        List<string> wrong = [];
        foreach ((int[] messages, int[] writes) in rows)
        {
            var link = SftpSessionLinkForTests.Open();
            link.HoldsWrites = true;
            Send(link, 5_000);
            Send(link, 5_000);
            foreach (int length in messages)
            {
                Send(link, length);
            }

            Assert.Equal(2, link.Writes.Count);
            while (link.HeldWrites > 0)
            {
                link.EndWrite();
            }

            int[] written = [.. link.Writes.Skip(2).Select(write => write.Length)];
            int[] sent = [.. link.Messages.Skip(2).Select(message => message.Bytes.Length)];
            uint[] ids = [.. link.Messages.Select(message => message.Id)];
            if (
                !written.SequenceEqual(writes)
                || !sent.SequenceEqual(messages)
                || !ids.SequenceEqual(Enumerable.Range(1, messages.Length + 2).Select(id => (uint)id))
            )
            {
                wrong.Add($"{string.Join(", ", messages)} left in writes of {string.Join(", ", written)}");
            }
        }

        Assert.Empty(wrong);
    }

    // The bytes are the message's own, and those of each stand in the right place.
    [Fact]
    public void What_a_shared_write_carries_is_what_was_asked_to_be_sent()
    {
        var link = SftpSessionLinkForTests.Open();
        link.HoldsWrites = true;
        for (byte i = 0; i < 12; i++)
        {
            Send(link, 100 + i, fill: i);
        }

        while (link.HeldWrites > 0)
        {
            link.EndWrite();
        }

        Assert.Equal(3, link.Writes.Count);
        for (int i = 0; i < 12; i++)
        {
            SftpSessionLinkForTests.SentMessage message = link.Messages[i];
            byte[] payload = [.. Enumerable.Repeat((byte)i, 100 + i - Overhead)];
            Assert.Equal(
                SftpPeerMessages.Message(SftpMessageType.Write, (uint)i + 1, [0, 0, 0, (byte)payload.Length, .. payload]),
                message.Bytes
            );
        }
    }

    // The server may answer before the write has ended here, and the session may be over by then. Until a write ends its bytes
    // are the link's to read, and EndWrite looks whether they are still what they were: a buffer that goes back is cleared.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_bytes_of_a_write_are_left_alone_until_it_has_ended(bool isDisposed)
    {
        var link = SftpSessionLinkForTests.Open();
        link.HoldsWrites = true;
        SftpCall[] calls = [.. Enumerable.Range(1, 6).Select(i => Send(link, 1_000, fill: (byte)i))];
        link.EndWrite();
        // The second message alone, and the four behind it together.
        Assert.Equal(2, link.HeldWrites);

        foreach (SftpCall call in calls)
        {
            link.Say(SftpPeerMessages.Status(call.Id, SftpError.None));
            (await call.Answer.WaitAsync(Token)).Dispose();
        }

        if (isDisposed)
        {
            await link.CloseAsync();
        }

        link.EndWrite();
        link.EndWrite();
        Assert.Equal(3, link.Writes.Count);
    }

    // It answers inside the write that brings the request, and so frees the one place there is, with a request that waits for it.
    [Fact(Timeout = 60_000)]
    public async Task A_link_that_answers_at_once_never_gets_a_write_inside_a_write()
    {
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 1 });
        SftpCall first = link.Read();
        Task<SftpReply>[] waiting = [.. Enumerable.Range(0, 1_000).Select(_ => CallAsync(link, SftpMessageType.Remove))];
        Assert.Single(link.Messages);

        // The link fails a WriteAsync that comes inside another.
        link.Answers = static message => SftpPeerMessages.Status(message.Id, SftpError.None);
        link.Say(SftpPeerMessages.Data(first.Id, "x"u8));

        foreach (SftpReply reply in await Task.WhenAll(waiting).WaitAsync(Token))
        {
            reply.Dispose();
        }

        Assert.Equal(1_001, link.Writes.Count);
        Assert.False(link.Session.Completion.IsCompleted);
    }

    // A link that waits for another thread, which wants something of the session itself.
    [Fact(Timeout = 60_000)]
    public async Task The_link_is_called_without_the_lock()
    {
        var link = SftpSessionLinkForTests.Open();
        bool isFreeWhileWriting = false;
        bool isFreeWhileClosing = false;
        link.Writing = () => isFreeWhileWriting = link.LetsOthersIn();
        link.Closing = () => isFreeWhileClosing = link.LetsOthersIn();

        link.Read();
        await link.CloseAsync();

        Assert.True(isFreeWhileWriting);
        Assert.True(isFreeWhileClosing);
    }

    // The channel tells the writes that wait there first, and how it ended a moment later. When it says nothing, the write's own
    // failure is all there is.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_write_ends_the_session_when_the_link_says_nothing_more(bool isHeld)
    {
        var error = new IOException("The pipe is broken.");
        SftpSessionLinkForTests link = OpenBroken(error, isHeld, out SftpCall call);

        Assert.False(call.Answer.IsCompleted);
        await link.Clock.AdvanceWhenArmedAsync(TimeSpan.FromMilliseconds(999));
        Assert.False(link.Session.Completion.IsCompleted);
        link.Clock.Advance(TimeSpan.FromMilliseconds(1));

        RemoteConnectionException failure = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            link.Session.Completion.WaitAsync(Token)
        );
        Assert.True(failure.IsTransient);
        Assert.Equal("Nothing more can be sent to the SFTP server.", failure.Message);
        Assert.Equal(SftpSessionLinkForTests.Endpoint, failure.Endpoint);
        Assert.Same(error, failure.InnerException);
        Assert.Same(failure, await SftpSessionLinkForTests.FailureOfAsync(call.Answer));
        Assert.Equal(1, link.Disposals);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_failed_write_that_says_what_happened_to_the_connection_is_passed_on()
    {
        RemoteConnectionException error = Lost();
        SftpSessionLinkForTests link = OpenBroken(error, isHeld: true, out _);

        await link.Clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(1));

        Assert.Same(error, await Assert.ThrowsAsync<RemoteConnectionException>(() => link.Session.Completion.WaitAsync(Token)));
    }

    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_server_that_has_closed_the_channel_is_told_as_the_cause_of_a_failed_write(bool isHeld)
    {
        SftpSessionLinkForTests link = OpenBroken(new IOException("The channel is closed."), isHeld, out SftpCall call);

        link.Exit(new TerminalExit(0));

        RemoteConnectionException failure = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            link.Session.Completion.WaitAsync(Token)
        );
        Assert.True(failure.IsTransient);
        Assert.Equal("The server ended the SFTP session.", failure.Message);
        Assert.Same(failure, await SftpSessionLinkForTests.FailureOfAsync(call.Answer));
    }

    // It comes through OnEnd or through Completion, whichever is first.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_lost_connection_is_told_as_the_cause_of_a_failed_write(bool isToldFirst)
    {
        SftpSessionLinkForTests link = OpenBroken(new IOException("The channel is closed."), isHeld: true, out SftpCall call);
        RemoteConnectionException cause = Lost();

        if (isToldFirst)
        {
            link.Session.OnEnd(cause);
        }

        link.Lose(cause);

        Assert.Same(cause, await Assert.ThrowsAsync<RemoteConnectionException>(() => link.Session.Completion.WaitAsync(Token)));
        Assert.Same(cause, await SftpSessionLinkForTests.FailureOfAsync(call.Answer));
        Assert.Equal(1, link.Disposals);
    }

    // The message that failed may lack its end, and the server would take the next one for that.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task Nothing_leaves_behind_a_write_that_has_failed()
    {
        var link = SftpSessionLinkForTests.Open();
        link.HoldsWrites = true;
        Send(link, 5_000);
        Send(link, 5_000);
        Send(link, 5_000);

        link.EndWrite(new IOException("The pipe is broken."));
        link.EndWrite();
        SftpCall late = link.Read();
        Assert.Equal(2, link.Writes.Count);
        Assert.False(late.Answer.IsCompleted);

        link.Exit(new TerminalExit(0));
        RemoteConnectionException failure = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            link.Session.Completion.WaitAsync(Token)
        );
        Assert.Same(failure, await SftpSessionLinkForTests.FailureOfAsync(late.Answer));
        Assert.Equal(2, link.Writes.Count);
    }

    // Starts a WRITE whose message has so many bytes. The session looks at none of its fields.
    private static SftpCall Send(SftpSessionLinkForTests link, int length, byte fill = 0)
    {
        byte[] payload = [.. Enumerable.Repeat(fill, length - Overhead)];
        Assert.True(link.Session.TryTakePlace());
        return link.Session.Start(new SftpMessage(SftpMessageType.Write).Bytes(payload), SftpMessageType.Status);
    }

    private static Task<SftpReply> CallAsync(SftpSessionLinkForTests link, SftpMessageType request) =>
        link.Session.CallAsync(new SftpMessage(request), SftpMessageType.Status, Token);

    // A session whose first write has failed, either inside WriteAsync or while it waited there.
    private static SftpSessionLinkForTests OpenBroken(Exception error, bool isHeld, out SftpCall call)
    {
        var link = SftpSessionLinkForTests.Open();
        link.HoldsWrites = isHeld;
        link.Writing = isHeld ? null : () => throw error;
        call = link.Read();
        if (isHeld)
        {
            link.EndWrite(error);
        }

        return link;
    }

    private static RemoteConnectionException Lost() =>
        new("The server has answered nothing for a while.", isTransient: true, SftpSessionLinkForTests.Endpoint);
}
