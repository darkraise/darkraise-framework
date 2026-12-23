using System.Buffers.Binary;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// INIT, VERSION and the question for the server's limits (draft-ietf-secsh-filexfer-02 section 4 and OpenSSH's PROTOCOL
// section 4), and the ways in which an opening fails.
public sealed class SftpSessionOpeningTests
{
    private static readonly byte[] PlainVersion = SftpPeerMessages.Version(3);

    private static readonly byte[] VersionWithLimits = SftpPeerMessages.Version(
        3,
        ("fsync@openssh.com", "1"),
        ("limits@openssh.com", "1")
    );

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task The_client_says_version_3_and_nothing_else()
    {
        var link = new SftpSessionLinkForTests();

        Task<SftpSession> opening = link.OpenAsync(Token);
        Assert.Equal([0, 0, 0, 5, 1, 0, 0, 0, 3], Assert.Single(link.Writes));
        Assert.False(opening.IsCompleted);
        link.Say(PlainVersion);
        SftpSession session = await opening.WaitAsync(Token);

        Assert.Equal(SftpSessionLinkForTests.Plain, session.Hello);
        Assert.Equal(SftpSessionLinkForTests.Endpoint, session.Settings.Endpoint);
        Assert.Single(link.Writes);
        Assert.Equal(TimeSpan.MaxValue, session.RoundTrip);
        Assert.False(session.Completion.IsCompleted);
        Assert.Equal(0, link.Disposals);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task Limits_that_are_announced_are_asked_for()
    {
        var link = new SftpSessionLinkForTests();
        Task<SftpSession> opening = link.OpenAsync(Token);
        SftpSessionLinkForTests.SentMessage question = await ReadQuestionAsync(link);

        Assert.Equal(SftpMessageType.Extended, question.Type);
        Assert.Equal(SftpSessionLinkForTests.Text("limits@openssh.com"), question.Body);
        Assert.False(opening.IsCompleted);

        // What OpenSSH's server says: a message, a READ, a WRITE, and how many handles.
        link.Say(LimitsAnswer(question.Id, 262_144, 261_120, 261_120, 1_019));
        SftpSession session = await opening.WaitAsync(Token);
        Assert.Equal(new SftpHello(SftpExtensions.FSync | SftpExtensions.Limits, 261_120, 261_120, 262_144), session.Hello);
        Assert.Equal(2, link.Messages.Count);
    }

    // The receive loop goes on while the opening waits for a thread, so all of it can have come before the session has its link.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task An_end_right_behind_the_version_fails_the_opening_and_closes_the_channel()
    {
        var link = new SftpSessionLinkForTests();
        var cause = new RemoteConnectionException("The line is dead.", isTransient: true, SftpSessionLinkForTests.Endpoint);
        Task<SftpSession> opening = link.OpenAsync(
            Token,
            sink =>
            {
                sink.OnData(PlainVersion);
                sink.OnEnd(cause);
            }
        );
        Assert.Same(cause, await Record.ExceptionAsync(() => opening.WaitAsync(Token)));
        Assert.Equal(1, link.Disposals);
    }

    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(SftpError.OperationUnsupported)]
    [InlineData(SftpError.Failure)]
    [InlineData(SftpError.PermissionDenied)]
    public async Task A_server_that_does_not_tell_its_limits_has_those_of_the_protocol(SftpError code)
    {
        var link = new SftpSessionLinkForTests();
        Task<SftpSession> opening = link.OpenAsync(Token);
        SftpSessionLinkForTests.SentMessage question = await ReadQuestionAsync(link);

        link.Say(SftpPeerMessages.Status(question.Id, code));
        SftpSession session = await opening.WaitAsync(Token);

        Assert.Equal(new SftpHello(SftpExtensions.FSync | SftpExtensions.Limits, 32_768, 32_768, 34_000), session.Hello);
    }

    // The third number lacks its last byte, and the fourth is missing.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task An_answer_about_the_limits_that_ends_early_fails_the_opening()
    {
        var link = new SftpSessionLinkForTests();
        Task<SftpSession> opening = link.OpenAsync(Token);
        SftpSessionLinkForTests.SentMessage question = await ReadQuestionAsync(link);

        link.Say(SftpPeerMessages.Message(SftpMessageType.ExtendedReply, question.Id, new byte[23]));

        await FailureOfAsync<RemoteProtocolException>(link, opening);
    }

    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(0u)]
    [InlineData(2u)]
    [InlineData(4u)]
    [InlineData(6u)]
    public async Task Another_version_ends_the_opening_and_is_named(uint version)
    {
        var link = new SftpSessionLinkForTests();
        Task<SftpSession> opening = link.OpenAsync(Token);

        link.Say(SftpPeerMessages.Version(version));

        RemoteProtocolException failure = await FailureOfAsync<RemoteProtocolException>(link, opening);
        Assert.Contains($"version {version} ", failure.Message, StringComparison.Ordinal);
    }

    // The script's words come in front of VERSION. All that has come by the time it shows is told, up to 64 bytes.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(1_000, @"\u001B[32mWelcome!\u001B[0m\r\nMail: 3 new.\n\u0000\u0000\u0000\u0005\u0002\u0000\u0000\u0000\u0003")]
    [InlineData(10, @"\u001B[32mWelco")]
    [InlineData(1, @"\u001B[32")]
    public async Task What_a_login_script_prints_is_told_with_its_cause(int piece, string shown)
    {
        byte[] words = [.. "\u001b[32mWelcome!\u001b[0m\r\nMail: 3 new.\n"u8, .. PlainVersion];
        var link = new SftpSessionLinkForTests();
        Task<SftpSession> opening = link.OpenAsync(Token);

        link.SayInPieces(words, piece);

        RemoteProtocolException failure = await FailureOfAsync<RemoteProtocolException>(link, opening);
        Assert.Equal(
            $"The server did not answer with SFTP but with \"{shown}\". The usual cause is a login script of the user that prints"
                + " something. It must print nothing when no terminal is there.",
            failure.Message
        );
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task Of_a_long_text_64_bytes_are_told()
    {
        byte[] words = [.. Enumerable.Repeat((byte)'x', 10_000)];
        var link = new SftpSessionLinkForTests();
        Task<SftpSession> opening = link.OpenAsync(Token);

        link.Say(words);

        RemoteProtocolException failure = await FailureOfAsync<RemoteProtocolException>(link, opening);
        Assert.Contains($" but with \"{new string('x', 64)}\". ", failure.Message, StringComparison.Ordinal);
    }

    // It has the form of a message, but nothing may come before VERSION.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task Another_message_in_place_of_version_fails_the_opening()
    {
        var link = new SftpSessionLinkForTests();
        Task<SftpSession> opening = link.OpenAsync(Token);

        link.Say(SftpPeerMessages.Status(0, SftpError.PermissionDenied, "Go away"));

        RemoteProtocolException failure = await FailureOfAsync<RemoteProtocolException>(link, opening);
        Assert.StartsWith("The server did not answer with SFTP but with \"", failure.Message, StringComparison.Ordinal);
        Assert.Contains("Go away", failure.Message, StringComparison.Ordinal);
    }

    // -1 and an empty text: the server has reported none.
    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(127, "", " It has no program for SFTP (exit code 127).")]
    [InlineData(1, "", " Its program ended with exit code 1.")]
    [InlineData(-1, "KILL", " Its program was ended by the signal KILL.")]
    [InlineData(-1, "", "")]
    public async Task An_end_before_version_tells_how_the_program_ended(int code, string signal, string how)
    {
        var link = new SftpSessionLinkForTests();
        Task<SftpSession> opening = link.OpenAsync(Token);

        link.Session.OnEnd(null);
        link.Exit(new TerminalExit(code < 0 ? null : code, signal.Length == 0 ? null : signal));

        RemoteConnectionException failure = await FailureOfAsync<RemoteConnectionException>(link, opening);
        Assert.False(failure.IsTransient);
        Assert.Equal($"The server ended the SFTP session before it answered.{how}", failure.Message);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task An_end_before_version_waits_one_second_for_the_exit_code()
    {
        var link = new SftpSessionLinkForTests();
        Task<SftpSession> opening = link.OpenAsync(Token);

        link.Session.OnEnd(null);
        await link.Clock.AdvanceWhenArmedAsync(TimeSpan.FromMilliseconds(999));
        Assert.False(opening.IsCompleted);
        link.Clock.Advance(TimeSpan.FromMilliseconds(1));

        RemoteConnectionException failure = await FailureOfAsync<RemoteConnectionException>(link, opening);
        Assert.False(failure.IsTransient);
        Assert.Equal("The server ended the SFTP session before it answered.", failure.Message);
    }

    // The channel lets its writes fail before it tells the end. Whichever the session hears of, the opening fails in one way.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task An_init_that_cannot_be_written_is_an_end_before_version()
    {
        var link = new SftpSessionLinkForTests { Writing = static () => throw new IOException("The channel is closed.") };
        link.Exit(new TerminalExit(127));

        RemoteConnectionException failure = await FailureOfAsync<RemoteConnectionException>(link, link.OpenAsync(Token));

        Assert.False(failure.IsTransient);
        Assert.Contains("(exit code 127)", failure.Message, StringComparison.Ordinal);
    }

    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_lost_connection_is_thrown_as_it_is(bool isGreeted)
    {
        var link = new SftpSessionLinkForTests();
        Task<SftpSession> opening = link.OpenAsync(Token);
        if (isGreeted)
        {
            await ReadQuestionAsync(link);
        }

        RemoteConnectionException cause = Lost();
        link.Session.OnEnd(cause);
        link.Lose(cause);

        Assert.Same(cause, await FailureOfAsync<RemoteConnectionException>(link, opening));
    }

    // It has shown that it has a program for SFTP, so the next attempt may go better.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task An_end_behind_version_is_like_that_of_any_session()
    {
        var link = new SftpSessionLinkForTests();
        Task<SftpSession> opening = link.OpenAsync(Token);
        await ReadQuestionAsync(link);

        link.Session.OnEnd(null);
        link.Exit(new TerminalExit(1));

        RemoteConnectionException failure = await FailureOfAsync<RemoteConnectionException>(link, opening);
        Assert.True(failure.IsTransient);
        Assert.Equal("The server ended the SFTP session.", failure.Message);
    }

    [Theory(Timeout = SftpSessionLinkForTests.Limit)]
    [InlineData("VERSION")]
    [InlineData("the limits")]
    [InlineData("the exit code")]
    public async Task An_opening_can_be_cancelled_while_it_waits(string awaited)
    {
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var link = new SftpSessionLinkForTests();
        Task<SftpSession> opening = link.OpenAsync(cancelling.Token);
        switch (awaited)
        {
            case "the limits":
                await ReadQuestionAsync(link);
                break;
            case "the exit code":
                link.Session.OnEnd(null);
                await link.Clock.AdvanceWhenArmedAsync(TimeSpan.Zero);
                break;
        }

        await cancelling.CancelAsync();

        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            opening.WaitAsync(Token)
        );
        Assert.Equal(cancelling.Token, cancelled.CancellationToken);
        Assert.Equal(1, link.Disposals);

        // What is still on its way finds nobody and changes nothing.
        Assert.True(link.Session.Completion.IsCompleted);
        TaskStatus end = link.Session.Completion.Status;
        link.Say(PlainVersion);
        link.Session.OnEnd(null);
        Assert.Equal(end, link.Session.Completion.Status);
        Assert.Equal(1, link.Disposals);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_link_that_is_refused_leaves_its_own_exception()
    {
        var refusal = new InvalidOperationException("The server did not open a channel.");
        SftpSessionSettings settings = new SftpSessionLinkForTests().SettingsWith();

        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SftpSession.OpenAsync((_, _) => Task.FromException<ISftpLink>(refusal), settings, Token)
        );

        Assert.Same(refusal, thrown);
    }

    // The receive loop goes on while the task that brings the link waits for a thread, so the session may hear from the server
    // before it has the link.
    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_version_that_comes_before_the_link_counts()
    {
        var link = new SftpSessionLinkForTests();

        SftpSession session = await link.OpenAsync(Token, static sink => sink.OnData(PlainVersion)).WaitAsync(Token);

        Assert.Equal(SftpSessionLinkForTests.Plain, session.Hello);
        Assert.Equal(SftpMessageType.Init, Assert.Single(link.Messages).Type);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task An_end_that_comes_before_the_link_is_kept_until_it_is_there()
    {
        var link = new SftpSessionLinkForTests();
        link.Exit(new TerminalExit(127));

        Task<SftpSession> opening = link.OpenAsync(Token, static sink => sink.OnEnd(null));

        RemoteConnectionException failure = await FailureOfAsync<RemoteConnectionException>(link, opening);
        Assert.Contains("(exit code 127)", failure.Message, StringComparison.Ordinal);
        Assert.Empty(link.Writes);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_connection_that_is_lost_before_the_link_is_there_is_thrown_as_it_is()
    {
        RemoteConnectionException cause = Lost();
        var link = new SftpSessionLinkForTests();

        Task<SftpSession> opening = link.OpenAsync(Token, sink => sink.OnEnd(cause));

        Assert.Same(cause, await FailureOfAsync<RemoteConnectionException>(link, opening));
        Assert.Empty(link.Writes);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task What_is_no_sftp_is_told_when_it_comes_before_the_link_too()
    {
        var link = new SftpSessionLinkForTests();

        Task<SftpSession> opening = link.OpenAsync(Token, static sink => sink.OnData("Welcome!"u8));

        RemoteProtocolException failure = await FailureOfAsync<RemoteProtocolException>(link, opening);
        Assert.Contains("\"Welcome!\"", failure.Message, StringComparison.Ordinal);
        Assert.Empty(link.Writes);
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_link_may_answer_inside_the_write()
    {
        var link = new SftpSessionLinkForTests
        {
            Answers = static message =>
                message.Type == SftpMessageType.Init ? VersionWithLimits : LimitsAnswer(message.Id, 40_000, 0, 0, 0),
        };

        SftpSession session = await link.OpenAsync(Token).WaitAsync(Token);

        Assert.Equal(new SftpHello(SftpExtensions.FSync | SftpExtensions.Limits, 32_768, 32_768, 40_000), session.Hello);
    }

    // Announces the limits and returns the question for them.
    private static async Task<SftpSessionLinkForTests.SentMessage> ReadQuestionAsync(SftpSessionLinkForTests link)
    {
        link.Say(VersionWithLimits);
        Assert.Equal(SftpMessageType.Init, (await link.ReadAsync()).Type);
        return await link.ReadAsync();
    }

    // How an opening has failed. Its link was closed, and once.
    private static async Task<T> FailureOfAsync<T>(SftpSessionLinkForTests link, Task<SftpSession> opening)
        where T : RemoteException
    {
        T failure = await Assert.ThrowsAsync<T>(() => opening.WaitAsync(Token));
        Assert.Equal(SftpSessionLinkForTests.Endpoint, failure.Endpoint);
        Assert.Equal(1, link.Disposals);
        return failure;
    }

    private static RemoteConnectionException Lost() =>
        new("The server has answered nothing for a while.", isTransient: true, SftpSessionLinkForTests.Endpoint);

    private static byte[] LimitsAnswer(uint id, params ulong[] numbers)
    {
        byte[] body = new byte[numbers.Length * sizeof(ulong)];
        for (int i = 0; i < numbers.Length; i++)
        {
            BinaryPrimitives.WriteUInt64BigEndian(body.AsSpan(i * sizeof(ulong)), numbers[i]);
        }

        return SftpPeerMessages.Message(SftpMessageType.ExtendedReply, id, body);
    }
}
