using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Agent;

namespace Darkraise.Remote.Ssh;

/// <summary>
/// How <see cref="SshConnection.StartCommandAsync"/> and <see cref="SshConnection.RunCommandAsync"/> run a command.
/// </summary>
/// <remarks>
/// The call copies the options and checks the copy before it sends anything, so changing them afterwards changes nothing.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshCommandOptions
{
    /// <summary>
    /// Variables for the environment of the command, by their names. The default is empty. A server takes only the names it is
    /// set up for, which are often none or <c>LANG</c> and <c>LC_*</c>. One it refuses is logged at Debug and is no error.
    /// </summary>
    public IReadOnlyDictionary<string, string> Environment { get; set; } = ReadOnlyDictionary<string, string>.Empty;

    /// <summary>
    /// A terminal for a program that insists on one, as <c>sudo</c> may, or null, the default, for none.
    /// </summary>
    /// <remarks>
    /// In a terminal the command's two outputs arrive as one, on its standard output. The end of the input does not reach the
    /// command, so one that reads its input to the end does not end by itself. The size stays what it is here: what a person
    /// works with is <see cref="SshConnection.OpenShellAsync"/> with <see cref="SshShellOptions.Command"/>, which can be resized.
    /// Most hosts tell a program with a terminal that it is gone (<c>SIGHUP</c>) when the command is disposed or the connection
    /// ends, which ends it unless it ignores that.
    /// </remarks>
    public SshTerminalOptions? Terminal { get; set; }

    /// <summary>
    /// The agent that the command may use, or null, the default: no agent is forwarded.
    /// <see cref="SshShellOptions.ForwardAgent"/> says what it gives the host, and what follows for sessions that are open at the
    /// same time.
    /// </summary>
    public SshAgentConnector? ForwardAgent { get; set; }

    /// <summary>
    /// How many bytes <see cref="SshConnection.RunCommandAsync"/> keeps of each of the two outputs. The default is 16 MiB. What
    /// comes after them is read and dropped, and <see cref="SshCommandResult.IsTruncated"/> says so. With 0 only the exit status
    /// is of interest. It is not negative.
    /// </summary>
    public int MaxOutputLength { get; set; } = 16 * 1024 * 1024;
}
