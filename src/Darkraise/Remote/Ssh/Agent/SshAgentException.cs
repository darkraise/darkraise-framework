using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Agent;

/// <summary>
/// An SSH agent could not be reached, said no, or sent something that is no answer. It is transient when
/// <see cref="Reason"/> is <see cref="SshAgentError.Unavailable"/>, and never else.
/// </summary>
/// <remarks>Only a direct use of <see cref="SshAgentClient"/> throws it. An agent never ends a login.</remarks>
[Experimental("DRREMOTE001")]
public sealed class SshAgentException : RemoteException
{
    internal SshAgentException(string message, SshAgentError reason, Exception? innerException = null)
        : base(message, reason == SshAgentError.Unavailable, endpoint: null, innerException) => Reason = reason;

    /// <summary>What kind of failure this is.</summary>
    public SshAgentError Reason { get; }
}
