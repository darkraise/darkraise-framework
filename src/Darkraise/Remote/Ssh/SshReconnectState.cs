using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh;

/// <summary>What an <see cref="SshReconnectingConnection"/> is doing.</summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum SshReconnectState
{
    /// <summary>
    /// It has stopped for good: the application ended it, or it met a failure that another attempt would only meet again. No
    /// other state follows.
    /// </summary>
    Stopped,

    /// <summary>The connection was lost, or an attempt has failed, and the next attempt waits for its time.</summary>
    Waiting,

    /// <summary>An attempt is under way: it reaches the host, checks its key and logs the user in.</summary>
    Connecting,

    /// <summary>The host is reached and the user is logged in.</summary>
    Connected,
}
