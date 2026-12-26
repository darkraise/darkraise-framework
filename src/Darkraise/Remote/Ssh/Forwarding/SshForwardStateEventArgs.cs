using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Forwarding;

/// <summary>A state that a forward has entered, or another reason for which it is <see cref="SshForwardState.Failed"/>.</summary>
/// <remarks>An application can make the arguments itself, to test its own handler.</remarks>
/// <param name="state">The state.</param>
/// <param name="boundTo">Where the forward listens, or null unless it does.</param>
/// <param name="failure">Why the forward has failed, or null unless it has.</param>
[Experimental("DRREMOTE001")]
public sealed class SshForwardStateEventArgs(SshForwardState state, SshForwardAddress? boundTo, RemoteException? failure)
    : EventArgs
{
    /// <summary>The state. By the time a handler runs the forward may be in another one.</summary>
    public SshForwardState State { get; } = state;

    /// <summary>
    /// Where the forward listens, with the port that is in use, when <see cref="State"/> is
    /// <see cref="SshForwardState.Listening"/>. Else null.
    /// </summary>
    public SshForwardAddress? BoundTo { get; } = boundTo;

    /// <summary>
    /// Why the forward does not listen, when <see cref="State"/> is <see cref="SshForwardState.Failed"/>: an
    /// <see cref="SshForwardException"/>, or what ended the SSH connection. Its message can be shown as it is. Else null.
    /// </summary>
    public RemoteException? Failure { get; } = failure;
}
