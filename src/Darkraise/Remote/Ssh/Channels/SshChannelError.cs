using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

/// <summary>Why a channel was not opened, or why something on an open one failed.</summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
// The first four after Other have the reason codes of RFC 4254 section 5.1, as SshChannelOpenFailure has them.
[Experimental("DRREMOTE001")]
public enum SshChannelError
{
    /// <summary>The server gave a reason of its own for not opening the channel. Its code is in the message.</summary>
    Other = 0,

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

    /// <summary>
    /// The server opened the session and then refused what was to run in it: the terminal, the shell, the command or the
    /// subsystem. A server without SFTP answers this to an <see cref="Sftp.SftpClient"/>.
    /// </summary>
    RequestRefused = 5,

    /// <summary>
    /// The server has closed the channel. For a command that is its end, and <see cref="SshCommand.Completion"/> has the status.
    /// </summary>
    Closed = 6,
}
