using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

// The number that starts every payload and says what follows it (RFC 4250 section 4.1). 30 to 49 belong to the key exchange
// method under way and 60 to 79 to the login method under way, so those numbers mean another message with another method.
[Experimental("DRREMOTE001")]
internal static class SshMessage
{
    // RFC 4253 section 11, and RFC 8308 for ExtInfo.
    internal const byte Disconnect = 1;
    internal const byte Ignore = 2;
    internal const byte Unimplemented = 3;
    internal const byte Debug = 4;
    internal const byte ServiceRequest = 5;
    internal const byte ServiceAccept = 6;
    internal const byte ExtInfo = 7;

    // RFC 4253 section 7. A method starts with KexFirst from the client, and where one answer is enough that is KexReply; KexLast
    // is the last number a method may use.
    internal const byte KexInit = 20;
    internal const byte NewKeys = 21;
    internal const byte KexFirst = 30;
    internal const byte KexReply = 31;
    internal const byte KexLast = 49;

    // RFC 4252 and RFC 4256. 60 answers the request before it: a key the server would take, a password that has expired or the
    // questions of keyboard-interactive.
    internal const byte UserAuthRequest = 50;
    internal const byte UserAuthFailure = 51;
    internal const byte UserAuthSuccess = 52;
    internal const byte UserAuthBanner = 53;
    internal const byte UserAuthReply60 = 60;
    internal const byte UserAuthInfoResponse = 61;

    // RFC 4254 section 9.
    internal const byte GlobalRequest = 80;
    internal const byte RequestSuccess = 81;
    internal const byte RequestFailure = 82;
    internal const byte ChannelOpen = 90;
    internal const byte ChannelOpenConfirmation = 91;
    internal const byte ChannelOpenFailure = 92;
    internal const byte ChannelWindowAdjust = 93;
    internal const byte ChannelData = 94;
    internal const byte ChannelExtendedData = 95;
    internal const byte ChannelEof = 96;
    internal const byte ChannelClose = 97;
    internal const byte ChannelRequest = 98;
    internal const byte ChannelSuccess = 99;
    internal const byte ChannelFailure = 100;

    // OpenSSH's extension ping@openssh.com.
    internal const byte Ping = 192;
    internal const byte Pong = 193;
}
