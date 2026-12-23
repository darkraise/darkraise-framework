using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// The places of a session and who gets them, waits that are cancelled, and what the callers of requests are told.
public sealed class SftpSessionCallTests
{
    private const string Shadow = "/etc/shadow";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task Whoever_waits_longest_gets_the_next_place()
    {
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 2 });
        SftpSession session = link.Session;
        SftpCall first = link.Read();
        SftpCall second = link.Read();
        Assert.False(session.TryTakePlace());

        Task<SftpReply> called = CallAsync(link, SftpMessageType.Stat);
        Task place = session.TakePlaceAsync(Token).AsTask();
        Task<SftpReply> calledLast = CallAsync(link, SftpMessageType.LStat);
        Assert.Equal(2, link.Messages.Count);

        // A place that comes back goes to the first of them, and nobody can take it meanwhile.
        link.Say(SftpPeerMessages.Data(first.Id, []));
        Assert.Equal(SftpMessageType.Stat, link.Messages[^1].Type);
        Assert.False(place.IsCompleted);
        Assert.False(session.TryTakePlace());

        link.Say(SftpPeerMessages.Data(second.Id, []));
        await place.WaitAsync(Token);
        Assert.Equal(3, link.Messages.Count);
        Assert.False(session.TryTakePlace());

        SftpCall started = session.Start(new SftpMessage(SftpMessageType.Read), SftpMessageType.Data);
        Assert.Equal(4, link.Messages.Count);
        link.Say(SftpPeerMessages.Status(started.Id, SftpError.EndOfFile));
        Assert.Equal(SftpMessageType.LStat, link.Messages[^1].Type);

        link.Say(SftpPeerMessages.Status(3, SftpError.None), SftpPeerMessages.Status(5, SftpError.None));
        (await called.WaitAsync(Token)).Dispose();
        (await calledLast.WaitAsync(Token)).Dispose();
        Assert.True(session.TryTakePlace());
        Assert.True(session.TryTakePlace());
        Assert.False(session.TryTakePlace());
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_cancelled_wait_for_a_place_leaves_no_trace()
    {
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 1 });
        SftpSession session = link.Session;
        SftpCall first = link.Read();
        Task place = session.TakePlaceAsync(cancelling.Token).AsTask();
        Task<SftpReply> called = session.CallAsync(
            new SftpMessage(SftpMessageType.Remove),
            SftpMessageType.Status,
            cancelling.Token
        );
        Task<SftpReply> next = CallAsync(link, SftpMessageType.Stat);

        await cancelling.CancelAsync();
        await ExpectCancelledAsync(place, cancelling.Token);
        await ExpectCancelledAsync(called, cancelling.Token);

        // The REMOVE was not sent, and never is: the next in the line comes at once.
        link.Say(SftpPeerMessages.Data(first.Id, []));
        Assert.Equal([SftpMessageType.Read, SftpMessageType.Stat], link.MessageTypes);
        link.Say(SftpPeerMessages.Status(2, SftpError.None));
        (await next.WaitAsync(Token)).Dispose();
        Assert.True(session.TryTakePlace());
        Assert.False(session.TryTakePlace());
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task What_is_cancelled_from_the_start_is_not_sent_and_takes_nothing()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 1 });

        await ExpectCancelledAsync(link.Session.TakePlaceAsync(cancelled.Token).AsTask(), cancelled.Token);
        await ExpectCancelledAsync(
            link.Session.CallAsync(new SftpMessage(SftpMessageType.Remove), SftpMessageType.Status, cancelled.Token),
            cancelled.Token
        );

        Assert.Empty(link.Messages);
        Assert.True(link.Session.TryTakePlace());
    }

    // The server carries it out all the same, and one that says nothing must not be asked without an end.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_cancelled_request_keeps_its_place_until_its_answer_has_come()
    {
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 1 });
        SftpSession session = link.Session;
        Task<SftpHandle> opening = session.OpenHandleAsync("/a", SftpOpenFlags.Read, permissions: null, cancelling.Token);
        Assert.Single(link.Messages);

        await cancelling.CancelAsync();
        await ExpectCancelledAsync(opening, cancelling.Token);
        Assert.False(session.TryTakePlace());

        // The handle that nobody has any more is closed, with a place of its own.
        link.Say(SftpPeerMessages.Handle(1, "h"u8));
        Assert.Equal(SftpMessageType.Close, link.Messages[^1].Type);
        Assert.Equal(SftpSessionLinkForTests.Text("h"), link.Messages[^1].Body);
        Assert.False(session.TryTakePlace());
        link.Say(SftpPeerMessages.Status(2, SftpError.None));
        Assert.True(session.TryTakePlace());
        Assert.Equal(2, link.Messages.Count);
    }

    // The same for one that has waited for its place before it left.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_handle_that_comes_for_nobody_is_closed_also_when_its_request_has_waited()
    {
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 1 });
        SftpCall first = link.Read();
        Task<SftpHandle> opening = link.Session.OpenHandleAsync("/a", SftpOpenFlags.Read, permissions: null, cancelling.Token);
        Assert.Single(link.Messages);
        link.Say(SftpPeerMessages.Data(first.Id, []));
        Assert.Equal(SftpMessageType.Open, link.Messages[^1].Type);

        await cancelling.CancelAsync();
        await ExpectCancelledAsync(opening, cancelling.Token);
        link.Say(SftpPeerMessages.Handle(link.Messages[^1].Id, "h"u8));
        Assert.Equal(SftpMessageType.Close, link.Messages[^1].Type);
        Assert.Equal(SftpSessionLinkForTests.Text("h"), link.Messages[^1].Body);
        link.Say(SftpPeerMessages.Status(link.Messages[^1].Id, SftpError.None));
        Assert.True(link.Session.TryTakePlace());
    }

    [Fact]
    public void A_posted_request_leaves_at_once_and_counts_as_an_open_one()
    {
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 1 });
        SftpCall first = link.Read();

        link.Session.Post(new SftpMessage(SftpMessageType.Close).Bytes("h"u8));
        Assert.Equal(SftpMessageType.Close, link.Messages[^1].Type);

        link.Say(SftpPeerMessages.Data(first.Id, []));
        Assert.False(link.Session.TryTakePlace());
        link.Say(SftpPeerMessages.Status(2, SftpError.Failure));
        Assert.True(link.Session.TryTakePlace());
        Assert.False(link.Session.Completion.IsCompleted);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_question_gives_what_was_read_from_its_answer()
    {
        var link = SftpSessionLinkForTests.Open();

        Task<int> asked = AskAsync(link, static body => body.Length);
        link.Say(SftpPeerMessages.Message(SftpMessageType.Attributes, 1, new byte[17]));

        Assert.Equal(17, await asked.WaitAsync(Token));
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_refusal_says_what_was_refused_and_why()
    {
        var link = SftpSessionLinkForTests.Open();
        bool isRead = false;

        Task<bool> asked = AskAsync(link, _ => isRead = true);
        link.Say(SftpPeerMessages.Status(1, SftpError.PermissionDenied, "not for you\n"));

        SftpException refusal = await Assert.ThrowsAsync<SftpException>(() => asked.WaitAsync(Token));
        Assert.Equal(SftpError.PermissionDenied, refusal.Reason);
        Assert.Equal(Shadow, refusal.Path);
        Assert.Equal(SftpSessionLinkForTests.Endpoint, refusal.Endpoint);
        Assert.StartsWith(
            "The server refused to look at \"/etc/shadow\": permission denied.",
            refusal.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(@"not for you\n", refusal.Message, StringComparison.Ordinal);
        Assert.False(isRead);
        Assert.False(link.Session.Completion.IsCompleted);
    }

    // Its reader has the last word on whether it is an answer, and nothing after it can be trusted either.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_that_cannot_be_read_ends_the_session(bool isBreach)
    {
        Exception error = isBreach
            ? new RemoteProtocolException("The name is not one.", SftpSessionLinkForTests.Endpoint)
            : new FormatException("What is that?");
        var link = SftpSessionLinkForTests.Open();
        SftpCall other = link.Read();

        Task<bool> asked = AskAsync<bool>(link, _ => throw error);
        link.Say(SftpPeerMessages.Message(SftpMessageType.Attributes, 2, [0, 0, 0, 0]));

        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => asked.WaitAsync(Token));
        Assert.Same(error, isBreach ? breach : breach.InnerException);
        Assert.Same(breach, await SftpSessionLinkForTests.FailureOfAsync(link.Session.Completion));
        Assert.Same(breach, await SftpSessionLinkForTests.FailureOfAsync(other.Answer));
        Assert.Equal(1, link.Disposals);
    }

    // A server may end the session over it. The place and the share that the caller had taken come back.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_request_that_is_too_long_is_the_callers_mistake()
    {
        var link = SftpSessionLinkForTests.Open(new RemoteLimits { MaxSftpRequests = 1 });
        SftpSession session = link.Session;
        var window = new SftpWindow(session);

        Assert.True(session.TryTakePlace());
        Assert.True(window.TryTake((int)window.Size));
        ArgumentException thrown = Assert.Throws<ArgumentException>(() =>
            session.Start(TooLong(), SftpMessageType.Data, maxData: 100, window, share: (int)window.Size)
        );
        Assert.Equal(
            "The request would have 34001 bytes, and the server takes 34000 at the most. The path is too long.",
            thrown.Message
        );
        await Assert.ThrowsAsync<ArgumentException>(() => session.CallAsync(TooLong(), SftpMessageType.Status, Token));
        Assert.Throws<ArgumentException>(() => session.Post(TooLong()));

        Assert.Empty(link.Messages);
        Assert.False(session.Completion.IsCompleted);
        Assert.True(session.TryTakePlace());
        Assert.False(session.TryTakePlace());
        Assert.True(window.TryTake((int)window.Size));

        // Its string has a byte too much.
        static SftpMessage TooLong() => new SftpMessage(SftpMessageType.Stat).Bytes(new byte[34_001 - 13]);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_file_is_opened_with_what_the_protocol_says()
    {
        var link = SftpSessionLinkForTests.Open();

        Task<SftpHandle> reading = link.Session.OpenHandleAsync("/tmp/ä", SftpOpenFlags.Read, permissions: null, Token);
        Task<SftpHandle> writing = link.Session.OpenHandleAsync(
            "/b",
            SftpOpenFlags.Write | SftpOpenFlags.Create | SftpOpenFlags.Truncate,
            UnixFileMode.UserRead | UnixFileMode.UserWrite,
            Token
        );

        // The path, the flags, and no attributes.
        Assert.Equal("00000007" + "2F746D702FC3A4" + "00000001" + "00000000", Convert.ToHexString(link.Messages[0].Body));
        // The path, write with create and truncate, and of the attributes the permissions: 0600 in octal.
        Assert.Equal("00000002" + "2F62" + "0000001A" + "00000004" + "00000180", Convert.ToHexString(link.Messages[1].Body));
        Assert.All(link.Messages, static message => Assert.Equal(SftpMessageType.Open, message.Type));

        link.Say(SftpPeerMessages.Handle(2, [0, 0, 0, 1]), SftpPeerMessages.Handle(1, [0, 0, 0, 0]));
        SftpHandle handle = await writing.WaitAsync(Token);
        Assert.Equal([0, 0, 0, 1], handle.Value.ToArray());
        Assert.Equal("/b", handle.Path);
        Assert.Same(link.Session, handle.Session);
        Assert.Equal([0, 0, 0, 0], (await reading.WaitAsync(Token)).Value.ToArray());
    }

    // OpenSSH and all the others of version 3 say "failure" when the name is taken.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(SftpError.Failure)]
    [InlineData(SftpError.FileAlreadyExists)]
    public async Task A_new_file_whose_name_is_taken_is_told_so(SftpError code)
    {
        var link = SftpSessionLinkForTests.Open();
        Task<SftpHandle> opening = CreateNewAsync(link);

        link.Say(SftpPeerMessages.Status(1, code, "No way"));
        Assert.Equal(SftpMessageType.Open, (await link.ReadAsync()).Type);
        SftpSessionLinkForTests.SentMessage question = await link.ReadAsync();
        Assert.Equal(SftpMessageType.LStat, question.Type);
        Assert.Equal(SftpSessionLinkForTests.Text(Shadow), question.Body);
        link.Say(SftpPeerMessages.Attributes(question.Id, new SftpAttributes()));

        SftpException refusal = await Assert.ThrowsAsync<SftpException>(() => opening.WaitAsync(Token));
        Assert.Equal(SftpError.FileAlreadyExists, refusal.Reason);
        Assert.Equal("\"/etc/shadow\" already exists on the server.", refusal.Message);
        Assert.Equal(Shadow, refusal.Path);
        Assert.Equal("No way", refusal.ServerMessage);
        Assert.Equal(SftpSessionLinkForTests.Endpoint, refusal.Endpoint);
    }

    // It may have failed for want of room, or in a directory that is not there.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(SftpError.NoSuchFile)]
    [InlineData(SftpError.PermissionDenied)]
    public async Task A_new_file_whose_name_is_free_failed_for_another_reason(SftpError answer)
    {
        var link = SftpSessionLinkForTests.Open();
        Task<SftpHandle> opening = CreateNewAsync(link);

        link.Say(SftpPeerMessages.Status(1, SftpError.Failure, "No space left on device"));
        await link.ReadAsync();
        link.Say(SftpPeerMessages.Status((await link.ReadAsync()).Id, answer));

        SftpException refusal = await Assert.ThrowsAsync<SftpException>(() => opening.WaitAsync(Token));
        Assert.Equal(SftpError.Failure, refusal.Reason);
        Assert.Equal("No space left on device", refusal.ServerMessage);
    }

    // Where the server says why, and where the name may be taken, there is nothing to find out.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(true, SftpError.PermissionDenied)]
    [InlineData(true, SftpError.NoSuchFile)]
    [InlineData(false, SftpError.Failure)]
    [InlineData(false, SftpError.FileAlreadyExists)]
    public async Task Any_other_refusal_to_open_is_told_at_once(bool mustBeNew, SftpError code)
    {
        var link = SftpSessionLinkForTests.Open();
        Task<SftpHandle> opening = link.Session.OpenHandleAsync(
            Shadow,
            SftpOpenFlags.Write | SftpOpenFlags.Create | (mustBeNew ? SftpOpenFlags.Exclusive : SftpOpenFlags.Truncate),
            permissions: null,
            Token
        );

        link.Say(SftpPeerMessages.Status(1, code));

        SftpException refusal = await Assert.ThrowsAsync<SftpException>(() => opening.WaitAsync(Token));
        Assert.Equal(code, refusal.Reason);
        Assert.StartsWith("The server refused to open \"/etc/shadow\": ", refusal.Message, StringComparison.Ordinal);
        Assert.Single(link.Messages);
    }

    private static Task<SftpReply> CallAsync(SftpSessionLinkForTests link, SftpMessageType request) =>
        link.Session.CallAsync(new SftpMessage(request), SftpMessageType.Status, Token);

    private static Task<T> AskAsync<T>(SftpSessionLinkForTests link, Func<ReadOnlySpan<byte>, T> read) =>
        link.Session.AskAsync(
            new SftpMessage(SftpMessageType.Stat).Path(Shadow),
            SftpMessageType.Attributes,
            read,
            "look at",
            Shadow,
            Token
        );

    private static Task<SftpHandle> CreateNewAsync(SftpSessionLinkForTests link) =>
        link.Session.OpenHandleAsync(
            Shadow,
            SftpOpenFlags.Write | SftpOpenFlags.Create | SftpOpenFlags.Exclusive,
            permissions: null,
            Token
        );

    private static async Task ExpectCancelledAsync(Task task, CancellationToken cancelled)
    {
        OperationCanceledException thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(Token));
        Assert.Equal(cancelled, thrown.CancellationToken);
    }
}
