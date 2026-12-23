using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Sftp;

// Every line of the SFTP client as it is written. RecordingLogger shows the level of a line that is not of the level Debug.
public sealed class SftpSessionLogTests
{
    private const string WithControls = "/a\n\u001b[2Jb";
    private const string Escaped = @"/a\n\u001B[2Jb";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_session_is_told_from_its_opening_to_its_end()
    {
        var logger = new RecordingLogger();
        var link = new SftpSessionLinkForTests
        {
            Answers = static message =>
                message.Type switch
                {
                    SftpMessageType.Init => SftpPeerMessages.Version(3, ("limits@openssh.com", "1"), ("fsync@openssh.com", "1")),
                    SftpMessageType.Extended => SftpPeerMessages.Status(message.Id, SftpError.OperationUnsupported, "No"),
                    _ => SftpPeerMessages.Data(message.Id, "secret"u8),
                },
        };

        SftpSession session = await link.OpenAsync(Token, logger: logger).WaitAsync(Token);
        Assert.True(session.TryTakePlace());
        session.Start(new SftpMessage(SftpMessageType.Write).Bytes("password"u8), SftpMessageType.Data, maxData: 100);
        await link.CloseAsync();

        // The length is the one in the message, which leaves out its own four bytes. INIT and VERSION have the version where
        // others have their id. What a file holds is in no line.
        Assert.Equal(
            [
                "Trace: Sent to example.org:22: SFTP message Init, id 3, length 5.",
                "Trace: Received from example.org:22: SFTP message Version, id 3, length 58.",
                "Trace: Sent to example.org:22: SFTP message Extended, id 1, length 27.",
                "Trace: Received from example.org:22: SFTP message Status, id 1, length 19.",
                "SFTP to example.org:22 is open. The server gives up to 32768 bytes a READ, takes 32768 a WRITE and 34000 a"
                    + " message. Its extensions: FSync, Limits.",
                "Trace: Sent to example.org:22: SFTP message Write, id 2, length 17.",
                "Trace: Received from example.org:22: SFTP message Data, id 2, length 15.",
                "The SFTP session with example.org:22 was closed by this side.",
            ],
            logger.Lines
        );
    }

    [Fact]
    public void A_failure_that_ends_the_session_is_told()
    {
        var logger = new RecordingLogger();
        var link = SftpSessionLinkForTests.Open(logger: logger);

        link.Session.OnEnd(null);
        link.Session.OnEnd(null);

        Assert.Equal(
            ["The SFTP session with example.org:22 was closed because of a failure: The server ended the SFTP session."],
            logger.Lines
        );
    }

    // The connection goes on, and a host that sees its files stop should find the number that it may have to raise.
    [Fact]
    public void A_limit_that_ends_the_session_is_a_warning()
    {
        var logger = new RecordingLogger();
        var link = SftpSessionLinkForTests.Open(logger: logger);

        link.Say([0, 4, 0, 1]);

        Assert.Equal(
            [
                "Warning: A limit was passed: MaxSftpMessageLength is 262144. It ends the SFTP session with example.org:22.",
                "The SFTP session with example.org:22 was closed because of a failure: A limit was passed: MaxSftpMessageLength"
                    + " is 262144.",
            ],
            logger.Lines
        );
    }

    [Fact]
    public void A_refusal_that_nobody_waits_for_is_told()
    {
        var logger = new RecordingLogger();
        SftpSessionSettings settings = SettingsWith(logger);

        SftpLog.PostAnswered(
            settings,
            SftpMessageType.Close,
            SftpPeerMessages.Status(0, SftpError.Failure, "Disk\nfull").AsSpan(SftpPeerMessages.HeaderLength)
        );
        SftpLog.PostAnswered(
            settings,
            SftpMessageType.Close,
            SftpPeerMessages.Status(0, SftpError.None).AsSpan(SftpPeerMessages.HeaderLength)
        );

        Assert.Equal(
            [
                "Nobody waited for this answer of example.org:22. The server refused to carry out Close: failure. It says:"
                    + @" ""Disk\nfull"".",
            ],
            logger.Lines
        );
    }

    [Fact]
    public void What_becomes_of_files_is_told_with_their_paths_escaped()
    {
        var logger = new RecordingLogger();
        SftpSessionSettings settings = SettingsWith(logger);
        var time = TimeSpan.FromMilliseconds(61_250.4);

        SftpLog.TransferEnded(settings, WithControls, @"C:\b", 5_000_000_000, 100, time);
        SftpLog.TransferEnded(settings, WithControls, "b", 0, 0, TimeSpan.Zero, new IOException("No room for 'a\nb'."));
        SftpLog.TransferEnded(
            settings,
            "a",
            "b",
            7,
            0,
            TimeSpan.Zero,
            new SftpException(@"The server refused to open ""a\\b"": failure.", SftpError.Failure, "a", settings.Endpoint)
        );
        SftpLog.PartialNotUsed(settings, WithControls, "it is longer than its source");
        SftpLog.LimitPassed(
            settings,
            WithControls,
            RemoteProtocolException.Exceeds(nameof(RemoteLimits.MaxDirectoryEntries), 10, settings.Endpoint)
        );
        SftpLog.FailedAfterDispose(settings, WithControls, new IOException("Gone\r."));

        Assert.Equal(
            [
                $@"The transfer of ""{Escaped}"" to ""C:\\b"" with example.org:22 is done: 5000000000 bytes in 61.250 s,"
                    + " resumed from 100.",
                $@"The transfer of ""{Escaped}"" to ""b"" with example.org:22 has failed (No room for 'a\nb'.): 0 bytes"
                    + " in 0.000 s, resumed from 0.",
                // The words of this module's own exceptions are escaped already.
                @"The transfer of ""a"" to ""b"" with example.org:22 has failed (The server refused to open ""a\\b"": failure.):"
                    + " 7 bytes in 0.000 s, resumed from 0.",
                $@"The partial file ""{Escaped}"" is not used: it is longer than its source.",
                $"Warning: A limit was passed: MaxDirectoryEntries is 10. It ends the work on \"{Escaped}\" on example.org:22.",
                $"Warning: \"{Escaped}\" on example.org:22 was disposed before its last writes were acknowledged, and one has"
                    + @" failed: Gone\r.",
            ],
            logger.Lines
        );
    }

    // A path is what the reader looks for, so it is never cut, however long it is.
    [Fact]
    public void A_long_path_is_told_whole()
    {
        var logger = new RecordingLogger();
        string path = new('x', 4_000);

        SftpLog.PartialNotUsed(SettingsWith(logger), path, "it is no file");

        Assert.Equal($"The partial file \"{path}\" is not used: it is no file.", Assert.Single(logger.Lines));
    }

    // As when the server is a program on this machine.
    [Fact]
    public void A_server_without_an_address_is_called_so()
    {
        var logger = new RecordingLogger();

        SftpLog.Ended(SettingsWith(logger) with { Endpoint = null }, failure: null);

        Assert.Equal("The SFTP session with a server without an address was closed by this side.", Assert.Single(logger.Lines));
    }

    [Fact(Timeout = SftpSessionLinkForTests.Limit)]
    public async Task A_logger_that_throws_ends_nothing()
    {
        int lines = 0;
        var logger = new SftpSessionLoggerForTests(line =>
        {
            lines++;
            throw new InvalidOperationException(line);
        });
        var link = SftpSessionLinkForTests.Open(logger: logger);

        SftpCall read = link.Read(maxData: 5);
        link.Say(SftpPeerMessages.Data(read.Id, "hello"u8));
        await SftpSessionLinkForTests.ExpectAsync(read, SftpMessageType.Data, "hello"u8.ToArray());
        await link.CloseAsync();
        await link.Session.Completion.WaitAsync(Token);

        Assert.Equal(3, lines);
    }

    // The logger may wait for a thread that wants something of the session itself.
    [Fact(Timeout = 60_000)]
    public void No_line_is_written_under_the_lock()
    {
        SftpSessionLinkForTests? link = null;
        List<string> stuck = [];
        int lines = 0;
        var logger = new SftpSessionLoggerForTests(line =>
        {
            lines++;
            if (!link!.LetsOthersIn())
            {
                stuck.Add(line);
            }
        });
        link = SftpSessionLinkForTests.Open(logger: logger);

        link.Read();
        link.Session.Post(new SftpMessage(SftpMessageType.Close));
        link.Say(SftpPeerMessages.Status(2, SftpError.Failure), [255, 255, 255, 255]);

        // Two sent, one received and refused, and the end over a limit: a warning and what follows from it.
        Assert.Equal(6, lines);
        Assert.Empty(stuck);
    }

    private static SftpSessionSettings SettingsWith(ISimpleLogger logger) =>
        new SftpSessionLinkForTests().SettingsWith(logger: logger);
}
