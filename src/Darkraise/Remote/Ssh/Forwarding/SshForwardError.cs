using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Forwarding;

/// <summary>Why a forward, or one connection through it, failed.</summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum SshForwardError
{
    /// <summary>
    /// This machine cannot listen on the address: its port is in use or needs rights the program lacks, no interface has the
    /// address, or a file stands where the socket should be.
    /// </summary>
    CannotListen,

    /// <summary>The server does not listen on the address. It gives no reason.</summary>
    RefusedByServer,

    /// <summary>
    /// A program that connected to a dynamic forward asked for something other than a SOCKS5 connection to a host and port. The
    /// forward goes on.
    /// </summary>
    UnusableRequest,
}
