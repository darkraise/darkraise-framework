using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Forwarding;

namespace Darkraise.Remote.Ssh;

/// <summary>What a <see cref="SshHostResolver"/> made of a host: what to connect with, and what to open then.</summary>
/// <remarks>
/// <para>
/// The options are new objects, which the application may still change before it connects: it gives them its
/// <see cref="SshConnectionOptions.Progress"/> and its <see cref="SshConnectionOptions.Banner"/>, or other limits. A change
/// counts for every connect that begins after it, for a jump host too. Each host has its own: what is set on
/// <see cref="Options"/> alone is not told of a jump host.
/// </para>
/// <para>
/// The <see cref="SshConnectionOptions.Route"/> of each jump host, and of <see cref="Options"/>, is already the way through the
/// one before it. A proxy of the application therefore goes to the first host that is dialled: to the one at index 0 of
/// <see cref="JumpHosts"/>, or to <see cref="Options"/> when there is none.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshResolvedHost
{
    internal SshResolvedHost(
        SshConnectionOptions options,
        IReadOnlyList<SshConnectionOptions> jumpHosts,
        IReadOnlyList<SshForwardRequest> forwards,
        SshShellOptions shell,
        SshCommandOptions commandOptions,
        string? remoteCommand,
        IReadOnlyList<SshUnappliedDirective> notApplied
    )
    {
        Options = options;
        JumpHosts = jumpHosts;
        Forwards = forwards;
        ShellOptions = shell;
        CommandOptions = commandOptions;
        RemoteCommand = remoteCommand;
        NotApplied = notApplied;
    }

    /// <summary>
    /// What <see cref="SshConnection.ConnectAsync(SshConnectionOptions, CancellationToken)"/> connects to the host with. It
    /// connects to the jump hosts by itself.
    /// </summary>
    public SshConnectionOptions Options { get; }

    /// <summary>
    /// The options of the jump hosts, in the order in which they are dialled. It is empty without a <c>ProxyJump</c>.
    /// </summary>
    public IReadOnlyList<SshConnectionOptions> JumpHosts { get; }

    /// <summary>
    /// The forwards of the files, for <see cref="SshConnection.AddForward"/>. Nothing starts them but the application.
    /// </summary>
    public IReadOnlyList<SshForwardRequest> Forwards { get; }

    /// <summary>
    /// What <see cref="SshConnection.OpenShellAsync"/> opens a terminal with. Its <see cref="SshShellOptions.Command"/> is
    /// <see cref="RemoteCommand"/> when the files ask for a terminal with <c>RequestTTY yes</c> or <c>force</c>.
    /// </summary>
    public SshShellOptions ShellOptions { get; }

    /// <summary>
    /// What <see cref="RemoteCommand"/> is run with when the files ask for no terminal: the environment and the forwarded agent
    /// of the files, and no terminal. It is a new object, which the application may change.
    /// </summary>
    public SshCommandOptions CommandOptions { get; }

    /// <summary>
    /// The command of <c>RemoteCommand</c>, or null without one. Unless <c>RequestTTY</c> asks for a terminal, <c>ssh</c> runs it
    /// without one, and so does the application, with <see cref="SshConnection.StartCommandAsync"/> or
    /// <see cref="SshConnection.RunCommandAsync"/> and <see cref="CommandOptions"/>.
    /// </summary>
    public string? RemoteCommand { get; }

    /// <summary>
    /// The lines in effect, for the jump hosts too, that are not applied, or not in everything that they name. The
    /// <see cref="SshUnappliedDirective.Reason"/> of each says what is left out. A person may want to know of them. With
    /// <see cref="SshHostResolver.AllowUnapplied"/> the list also holds the lines that would otherwise have stopped the resolver:
    /// <see cref="SshUnappliedDirective.IsSecurityRelevant"/> is true for those, and the connection may go elsewhere or check
    /// less than the files ask.
    /// </summary>
    public IReadOnlyList<SshUnappliedDirective> NotApplied { get; }
}
