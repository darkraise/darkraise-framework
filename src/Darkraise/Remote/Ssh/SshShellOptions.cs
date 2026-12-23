using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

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
}
