using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.KnownHosts;

namespace Darkraise.Remote.Sample;

/// <summary>
/// The files that are used when the command line names none: those of the user who runs the program. Nothing else of the sample
/// asks for them, so that a test can stand in for the user.
/// </summary>
/// <param name="KnownHosts">Gives the path of the <c>known_hosts</c> file.</param>
/// <param name="Configuration">Gives the <c>ssh_config</c> files.</param>
internal sealed record UserFiles(Func<string> KnownHosts, Func<SshConfiguration> Configuration)
{
    public static UserFiles Own { get; } = new(static () => KnownHostsFile.DefaultPath, static () => new SshConfiguration());
}
