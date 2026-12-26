using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Agent;

/// <summary>Why an SSH agent did not do what it was asked.</summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum SshAgentError
{
    /// <summary>
    /// No agent could be reached, or the connection to it has ended. This is the one kind that may go away by itself: a new
    /// connect may find the agent.
    /// </summary>
    Unavailable,

    /// <summary>
    /// The agent said no. It does not hold the key, does not make signatures of that kind, is locked, or its user declined.
    /// </summary>
    Refused,

    /// <summary>A message broke the agent protocol or passed a member of <see cref="RemoteLimits"/>.</summary>
    Malformed,
}
