using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Forwarding;

/// <summary>Which side of the SSH connection a forward listens on, and who names the target.</summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum SshForwardKind
{
    /// <summary>It listens on this machine, and the server connects to the target. This is <c>ssh -L</c>.</summary>
    Local,

    /// <summary>It listens on the server, and this machine connects to the target. This is <c>ssh -R</c>.</summary>
    Remote,

    /// <summary>
    /// It listens on this machine as a SOCKS5 proxy, and the server connects to the target that each program asks for. This is
    /// <c>ssh -D</c>.
    /// </summary>
    Dynamic,
}
