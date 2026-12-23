using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

/// <summary>Why a channel was not opened. The values are the reason codes of RFC 4254 section 5.1.</summary>
[Experimental("DRREMOTE001")]
public enum SshChannelOpenFailure
{
    /// <summary>The server does not allow it: a tunnel to that target, say, or a session.</summary>
    AdministrativelyProhibited = 1,

    /// <summary>
    /// The server could not reach the target of a tunnel. OpenSSH also answers this to one session more than it allows on a
    /// connection.
    /// </summary>
    ConnectFailed = 2,

    /// <summary>The server has no channels of this type.</summary>
    UnknownChannelType = 3,

    /// <summary>
    /// The server has no room for another channel, or this side holds as many as <see cref="RemoteLimits.MaxChannels"/> allows.
    /// </summary>
    ResourceShortage = 4,
}
