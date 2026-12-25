using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Configuration;

/// <summary>
/// A line of an <c>ssh_config</c> file that is in effect for a host and is not applied, or not in everything that it names.
/// </summary>
/// <param name="Directive">
/// The line, its arguments as the file has them when a token in them could not be replaced. Unlike <see cref="Reason"/>, its
/// texts are not escaped.
/// </param>
/// <param name="Reason">Why it is not applied, or what of it is not. What it quotes of the file is escaped.</param>
[Experimental("DRREMOTE001")]
public sealed record SshUnappliedDirective(SshDirective Directive, string Reason)
{
    /// <summary>The host the files were read for, which may be a jump host.</summary>
    public string Host { get; init; } = "";

    /// <summary>
    /// Whether leaving the line out could send the connection elsewhere, offer an algorithm that the file excludes, or check the
    /// key of the host less.
    /// </summary>
    public bool IsSecurityRelevant { get; init; }
}
