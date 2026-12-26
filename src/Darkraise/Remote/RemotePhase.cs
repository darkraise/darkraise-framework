using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>What a connection is doing, as a connect reports it and a timeout names it.</summary>
/// <remarks>
/// <para>
/// A connect reports each phase as it enters it, leaves out the ones it does not need, such as <see cref="Resolving"/> for an
/// address, and reports nothing once it has returned or failed. A proxy on the way goes through phases of its own first. Those
/// of a jump host go to the <c>Progress</c> of its own options. <see cref="Rekeying"/> and <see cref="KeepAlive"/> are never
/// reported: they only name what failed on a connection that was open.
/// </para>
/// <para>A later version may add members, so a <c>switch</c> over them has a default arm.</para>
/// </remarks>
[Experimental("DRREMOTE001")]
public enum RemotePhase
{
    /// <summary>The host's name is being looked up.</summary>
    Resolving,

    /// <summary>
    /// A TCP connection is being made, or a tunnel is being opened through a jump host; or, for what is no host, a serial port or
    /// the way to an agent is being opened.
    /// </summary>
    Connecting,

    /// <summary>A proxy is being asked for a tunnel.</summary>
    ProxyHandshake,

    /// <summary>Both sides are saying which protocol and software they are.</summary>
    Identification,

    /// <summary>The keys of the connection are being agreed.</summary>
    KeyExchange,

    /// <summary>The application is being asked whether the host's key is the right one.</summary>
    HostKeyVerification,

    /// <summary>The user is being logged in.</summary>
    Authentication,

    /// <summary>The keys of an open connection are being replaced.</summary>
    Rekeying,

    /// <summary>A silent peer is being asked whether it is still there.</summary>
    KeepAlive,
}
