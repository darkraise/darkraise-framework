using Darkraise.Remote;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Channels;

namespace Darkraise.Tests.Remote.Sftp;

// A session over a channel of SSH, whose server the test plays: what SshSubsystemLink passes on both ways, and what the callers
// of a session hear when its channel or the connection ends.
public sealed class SftpSessionChannelTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task Requests_and_answers_are_the_data_of_the_channel()
    {
        await using var server = new ChannelServer();
        (SftpSession session, SshChannel channel) = await OpenAsync(server);

        Assert.True(session.TryTakePlace());
        SftpCall read = session.Start(new SftpMessage(SftpMessageType.Read).Bytes("h"u8), SftpMessageType.Data, maxData: 5);
        byte[] request = SftpPeerMessages.Message(SftpMessageType.Read, 1, SftpSessionLinkForTests.Text("h"));
        Assert.Equal(DataOf(channel, request), await server.ReceiveAsync());

        // The packets of the channel are cut without regard to the messages in them.
        byte[] answer = SftpPeerMessages.Data(1, "hello"u8);
        server.Send(SshMessage.ChannelData, channel.Id, answer[..6]);
        server.Send(SshMessage.ChannelData, channel.Id, answer[6..]);
        using (SftpReply reply = await read.Answer.WaitAsync(Token))
        {
            Assert.Equal("hello"u8.ToArray(), reply.Body.ToArray());
        }

        await session.DisposeAsync().AsTask().WaitAsync(Token);
        await session.Completion.WaitAsync(Token);
        await server.ExpectAsync(CloseOf(channel));
    }

    // The shell of an account does not find sftp-server, and its exit code comes behind the end of its data.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_server_without_sftp_is_known_by_the_exit_code()
    {
        await using var server = new ChannelServer();
        (Task<SftpSession> opening, SshChannel channel) = await GreetAsync(server);

        server.Send(SshMessage.ChannelEof, channel.Id);
        server.Send(SshMessage.ChannelRequest, channel.Id, "exit-status", false, 127);
        server.Send(SshMessage.ChannelClose, channel.Id);

        RemoteConnectionException failure = await Assert.ThrowsAsync<RemoteConnectionException>(() => opening.WaitAsync(Token));
        Assert.False(failure.IsTransient);
        Assert.Equal(
            "The server ended the SFTP session before it answered. It has no program for SFTP (exit code 127).",
            failure.Message
        );
        await server.ExpectAsync(CloseOf(channel));
    }

    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData("the server closes the channel", true, "The server ended the SFTP session.")]
    [InlineData("the connection is lost", true, "The line is dead.")]
    [InlineData("this side disposes the connection", false, "")]
    public async Task An_end_reaches_the_callers_as_what_it_is(string end, bool isTransient, string words)
    {
        await using var server = new ChannelServer();
        (SftpSession session, SshChannel channel) = await OpenAsync(server);
        Assert.True(session.TryTakePlace());
        SftpCall read = session.Start(new SftpMessage(SftpMessageType.Read), SftpMessageType.Data);

        switch (end)
        {
            case "the server closes the channel":
                server.Send(SshMessage.ChannelClose, channel.Id);
                break;
            case "the connection is lost":
                server.Link.End(new RemoteConnectionException("The line is dead.", isTransient: true));
                break;
            default:
                await server.Link.DisposeAsync();
                break;
        }

        RemoteConnectionException failure = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            read.Answer.WaitAsync(Token)
        );
        Assert.Equal(isTransient, failure.IsTransient);
        Assert.Contains(words, failure.Message, StringComparison.Ordinal);
        Assert.Same(failure, await Assert.ThrowsAsync<RemoteConnectionException>(() => session.Completion.WaitAsync(Token)));
    }

    // The window is used up, so a part of the WRITE waits in the channel, and that wait fails before the session hears of the
    // end. The caller is told of the end and not of the wait.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_server_that_closes_the_channel_in_the_middle_of_a_write_is_the_cause()
    {
        await using var server = new ChannelServer();
        (SftpSession session, SshChannel channel) = await OpenAsync(server, window: 100);
        SftpCall write = Write(session);
        Assert.StartsWith($"DATA {ChannelServer.PeerId(channel.Id)} ", await DescribeNextAsync(server), StringComparison.Ordinal);

        server.Send(SshMessage.ChannelClose, channel.Id);

        RemoteConnectionException failure = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            write.Answer.WaitAsync(Token)
        );
        Assert.True(failure.IsTransient);
        Assert.Equal("The server ended the SFTP session.", failure.Message);
    }

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_session_can_be_disposed_while_the_channel_takes_nothing()
    {
        await using var server = new ChannelServer();
        (SftpSession session, SshChannel channel) = await OpenAsync(server, window: 100);
        SftpCall write = Write(session);
        Assert.StartsWith($"DATA {ChannelServer.PeerId(channel.Id)} ", await DescribeNextAsync(server), StringComparison.Ordinal);

        await session.DisposeAsync().AsTask().WaitAsync(Token);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => write.Answer.WaitAsync(Token));
        await session.Completion.WaitAsync(Token);
        await server.ExpectAsync(CloseOf(channel));
    }

    // Longer than what is left of a window of 100 bytes behind INIT.
    private static SftpCall Write(SftpSession session)
    {
        Assert.True(session.TryTakePlace());
        return session.Start(new SftpMessage(SftpMessageType.Write).Bytes(new byte[1_000]), SftpMessageType.Status);
    }

    private static async Task<(SftpSession Session, SshChannel Channel)> OpenAsync(
        ChannelServer server,
        uint window = ChannelServer.Window
    )
    {
        (Task<SftpSession> opening, SshChannel channel) = await GreetAsync(server, window);
        server.Send(SshMessage.ChannelData, channel.Id, SftpPeerMessages.Version(3));
        return (await opening.WaitAsync(Token), channel);
    }

    // An opening whose INIT the server has read and not answered.
    private static async Task<(Task<SftpSession> Opening, SshChannel Channel)> GreetAsync(
        ChannelServer server,
        uint window = ChannelServer.Window
    )
    {
        var opened = new TaskCompletionSource<SshChannel>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<SftpSession> opening = SftpSession.OpenAsync(
            async (sink, _) =>
            {
                opened.SetResult(await server.OpenAsync(SshErrorOutput.Discard, sink, window));
                return new SshSubsystemLink(new SshSubsystem(await opened.Task));
            },
            new SftpSessionLinkForTests().SettingsWith(),
            Token
        );
        SshChannel channel = await opened.Task.WaitAsync(Token);
        Assert.Equal(DataOf(channel, [0, 0, 0, 5, 1, 0, 0, 0, 3]), await server.ReceiveAsync());
        return (opening, channel);
    }

    private static async Task<string> DescribeNextAsync(ChannelServer server) =>
        ChannelServer.Describe(await server.ReceiveAsync());

    private static byte[] DataOf(SshChannel channel, byte[] data) =>
        ChannelServer.Message(SshMessage.ChannelData, ChannelServer.PeerId(channel.Id), data);

    private static string CloseOf(SshChannel channel) => $"CLOSE {ChannelServer.PeerId(channel.Id)}";
}
