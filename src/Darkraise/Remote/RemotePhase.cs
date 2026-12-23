using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>What a connection is doing, as a connect reports it and a timeout names it.</summary>
/// <remarks>
/// A connect reports each phase as it enters it, and nothing once it has returned or failed. A proxy or a jump host on the
/// way goes through phases of its own first. <see cref="Rekeying"/> and <see cref="KeepAlive"/> are never reported: they
/// only name what failed on a connection that was open.
/// </remarks>
[Experimental("DRREMOTE001")]
public enum RemotePhase
{
    /// <summary>The host's name is being looked up.</summary>
    Resolving,

    /// <summary>A TCP connection is being made.</summary>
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
