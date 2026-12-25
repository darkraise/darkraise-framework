using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Forwarding;

/// <summary>A state that a forward has entered.</summary>
/// <param name="state">The state.</param>
/// <param name="boundTo">Where the forward listens, or null unless it does.</param>
[Experimental("DRREMOTE001")]
public sealed class SshForwardStateEventArgs(SshForwardState state, SshForwardAddress? boundTo) : EventArgs
{
    /// <summary>The state. By the time a handler runs the forward may be in another one.</summary>
    public SshForwardState State { get; } = state;

    /// <summary>
    /// Where the forward listens, with the port that is in use, when <see cref="State"/> is
    /// <see cref="SshForwardState.Listening"/>. Else null.
    /// </summary>
    public SshForwardAddress? BoundTo { get; } = boundTo;
}
