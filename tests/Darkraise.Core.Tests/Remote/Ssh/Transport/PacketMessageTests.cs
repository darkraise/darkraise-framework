using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

public sealed class PacketMessageTests
{
    // RFC 4250 section 4.1.2, RFC 8308 section 2.3 for 7, RFC 5656 section 7.1 for 30 and 31, RFC 4256 section 5 for 60 and 61,
    // and section 1.8 of OpenSSH's PROTOCOL for 192 and 193. The scripted server takes the same constants as the client, so a
    // wrong one would show in no test between the two.
    [Fact]
    public void The_message_numbers_are_those_of_the_specifications()
    {
        byte[] transport = [1, 2, 3, 4, 5, 6, 7, 20, 21, 30, 31, 49, 192, 193];
        byte[] login = [50, 51, 52, 53, 60, 61];
        byte[] connection = [80, 81, 82, 90, 91, 92, 93, 94, 95, 96, 97, 98, 99, 100];

        byte[] ofTheTransport =
        [
            SshMessage.Disconnect,
            SshMessage.Ignore,
            SshMessage.Unimplemented,
            SshMessage.Debug,
            SshMessage.ServiceRequest,
            SshMessage.ServiceAccept,
            SshMessage.ExtInfo,
            SshMessage.KexInit,
            SshMessage.NewKeys,
            SshMessage.KexFirst,
            SshMessage.KexReply,
            SshMessage.KexLast,
            SshMessage.Ping,
            SshMessage.Pong,
        ];
        byte[] ofTheLogin =
        [
            SshMessage.UserAuthRequest,
            SshMessage.UserAuthFailure,
            SshMessage.UserAuthSuccess,
            SshMessage.UserAuthBanner,
            SshMessage.UserAuthReply60,
            SshMessage.UserAuthInfoResponse,
        ];
        byte[] ofTheConnection =
        [
            SshMessage.GlobalRequest,
            SshMessage.RequestSuccess,
            SshMessage.RequestFailure,
            SshMessage.ChannelOpen,
            SshMessage.ChannelOpenConfirmation,
            SshMessage.ChannelOpenFailure,
            SshMessage.ChannelWindowAdjust,
            SshMessage.ChannelData,
            SshMessage.ChannelExtendedData,
            SshMessage.ChannelEof,
            SshMessage.ChannelClose,
            SshMessage.ChannelRequest,
            SshMessage.ChannelSuccess,
            SshMessage.ChannelFailure,
        ];

        Assert.Equal(transport, ofTheTransport);
        Assert.Equal(login, ofTheLogin);
        Assert.Equal(connection, ofTheConnection);
    }
}
