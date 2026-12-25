using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Agent;

namespace Darkraise.Remote.Ssh;

/// <summary>What <see cref="SshConnection.OpenShellAsync"/> starts, and in what terminal.</summary>
/// <remarks>
/// The call copies the options and checks the copy before it sends anything, so changing them afterwards changes nothing.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshShellOptions
{
    /// <summary>
    /// The command that runs in the terminal, as <c>ssh -t host command</c> has it, or null, the default, for the user's login
    /// shell. The server hands the text to the user's shell, which splits it into words, so what comes from elsewhere has to be
    /// quoted for that shell.
    /// </summary>
    public string? Command { get; set; }

    /// <summary>The terminal. The default is an <c>xterm-256color</c> of 80 columns and 24 rows.</summary>
    public SshTerminalOptions Terminal { get; set; } = new();

    /// <summary>
    /// Variables for the environment of what runs, by their names. The default is empty. A server takes only the names it is set
    /// up for, which are often none or <c>LANG</c> and <c>LC_*</c>. One it refuses is logged at Debug and is no error.
    /// </summary>
    public IReadOnlyDictionary<string, string> Environment { get; set; } = ReadOnlyDictionary<string, string>.Empty;

    /// <summary>
    /// The agent that programs in the shell may use, as <c>ssh -A</c> has it, or null, the default: no agent is forwarded.
    /// </summary>
    /// <remarks>
    /// <para>
    /// With it an <c>ssh</c> or a <c>git</c> on the host logs in elsewhere with the keys of the agent here. So can everybody who
    /// controls that host: whoever is its administrator can sign with every key of the agent for as long as the shell is open,
    /// though nobody can copy one. Forward an agent only to a host you trust that far. To reach a host behind another one,
    /// <see cref="SshJumpRoute"/> is the safer way: the login is made from here, and the host in between has no part in it.
    /// </para>
    /// <para>
    /// The host may list the keys and have them sign. Everything else it asks of the agent, such as to add or to remove a key, is
    /// refused here. An agent that knows OpenSSH's <c>session-bind</c> is told which host asks, so keys that were added for
    /// certain hosts alone (<c>ssh-add -h</c>) stay so.
    /// </para>
    /// <para>
    /// The connector is asked for a connection each time a program on the host wants the agent, from the start of the call until
    /// the shell and all other sessions that forward it have closed. What still uses the agent then is cut off. The server does
    /// not say which session wants the agent, so sessions of one connection that are open at the same time forward the same
    /// connector object. A server that does not forward agents opens the shell all the same, and the refusal is logged at Debug.
    /// </para>
    /// </remarks>
    public SshAgentConnector? ForwardAgent { get; set; }
}
