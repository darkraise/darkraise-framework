using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Configuration;

/// <summary>What <c>ssh_config</c> files say of one host. It is plain data and does not change.</summary>
/// <remarks>
/// <para>
/// Every line that is in effect for the host stands in <see cref="Directives"/> or in <see cref="NotApplied"/>, never in both.
/// <c>Host</c>, <c>Match</c> and <c>Include</c> have done their work by then, and stand in the second alone when they could not.
/// </para>
/// <para>
/// Nothing here is applied, and nothing is refused because it is not: a <c>ProxyJump</c> or a <c>HostKeyAlias</c> stands in
/// <see cref="Directives"/> like any other line, and a <c>ProxyCommand</c> in <see cref="NotApplied"/>. <c>SshHostResolver</c>
/// makes the options of a connection from it and stops where a line must not be passed over. Whoever connects with the answer
/// itself looks first for lines of <see cref="NotApplied"/> whose <see cref="SshUnappliedDirective.IsSecurityRelevant"/> is true.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshHostConfiguration
{
    internal SshHostConfiguration(
        string originalHost,
        string hostName,
        string userName,
        int port,
        IReadOnlyList<SshDirective> directives,
        IReadOnlyList<SshUnappliedDirective> notApplied
    )
    {
        OriginalHost = originalHost;
        HostName = hostName;
        UserName = userName;
        Port = port;
        Directives = directives;
        NotApplied = notApplied;
    }

    /// <summary>The host that was asked for.</summary>
    public string OriginalHost { get; }

    /// <summary>The host to connect to: a name in lower case or an address.</summary>
    public string HostName { get; }

    /// <summary>The user to log in as: the query's, that of the files, or else the local user.</summary>
    public string UserName { get; }

    /// <summary>The port to connect to: the query's, that of the files, or else 22.</summary>
    public int Port { get; }

    /// <summary>
    /// The lines in effect, in the order of the files, with their tokens replaced. An option that takes one value is there at
    /// most once. A line that is not applied and asks for nothing, such as <c>ProxyCommand none</c>, is there too.
    /// </summary>
    public IReadOnlyList<SshDirective> Directives { get; }

    /// <summary>
    /// The lines in effect that are not applied: those with a token or a variable that stands for nothing here, and those of an
    /// option that this module does not have.
    /// </summary>
    public IReadOnlyList<SshUnappliedDirective> NotApplied { get; }
}
