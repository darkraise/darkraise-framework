using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Forwarding;

/// <summary>Whether a forward listens.</summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum SshForwardState
{
    /// <summary>It does not listen, because nobody has started it or somebody has stopped it.</summary>
    Stopped,

    /// <summary>A start is under way, or waits for a connection that is being made again.</summary>
    Starting,

    /// <summary>It listens, and passes connections on.</summary>
    Listening,

    /// <summary>
    /// It does not listen, although it was started: it could not, or what it listened with is gone. <c>Failure</c> says why. When the connection is one
    /// that is made again, the forward may still come back by itself.
    /// </summary>
    Failed,
}
