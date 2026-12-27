namespace Darkraise.Remote.Ssh.Channels;

/// <summary>
/// Why a channel is not opened, as it stands on the wire: the reason codes of RFC 4254 section 5.1. An application sees
/// <see cref="SshChannelError"/>.
/// </summary>
internal enum SshChannelOpenFailure
{
    /// <summary>It is not allowed: a tunnel to that target, say, or a session.</summary>
    AdministrativelyProhibited = 1,

    /// <summary>The target cannot be reached.</summary>
    ConnectFailed = 2,

    /// <summary>There are no channels of this type.</summary>
    UnknownChannelType = 3,

    /// <summary>There is no room for another channel.</summary>
    ResourceShortage = 4,
}
