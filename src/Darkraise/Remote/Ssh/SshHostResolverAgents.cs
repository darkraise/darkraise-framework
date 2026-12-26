using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Configuration;

namespace Darkraise.Remote.Ssh;

// The SSH agents of a host: the one whose keys log in, and the one that a session on the host may use.
[Experimental("DRREMOTE001")]
internal static class SshHostResolverAgents
{
    // What is left of the path of a pipe in a file, where two backslashes are one.
    private const string ShortPipePrefix = @"\.\pipe\";

    // Null for no agent.
    public static SshAgentConnector? ReadIdentityAgent(SshHostResolverLines lines)
    {
        if (lines.Find("IdentityAgent") is { } directive)
        {
            return Choose(lines, directive);
        }

        // Whoever names an agent does not mean the keys of the default one for this host.
        return lines.IsMissing("IdentityAgent") ? null : DefaultOf(lines.Machine);
    }

    // `yes` passes on the agent of the login.
    public static SshAgentConnector? ReadForwardedAgent(SshHostResolverLines lines, SshAgentConnector? identityAgent)
    {
        if (lines.Find("ForwardAgent") is not { } directive)
        {
            return null;
        }

        return ConfigurationValues.TryReadFlag(directive.Arguments[0], out bool isForwarded)
            ? (isForwarded ? identityAgent : null)
            : Choose(lines, directive);
    }

    private static SshAgentConnector? Choose(SshHostResolverLines lines, SshDirective directive)
    {
        ConfigurationMachine machine = lines.Machine;
        string value = directive.Arguments[0];
        if (ConfigurationCheck.IsNone(value))
        {
            return null;
        }

        if (value == SshAgentEnvironmentConnector.Variable)
        {
            return DefaultOf(machine);
        }

        if (value.StartsWith('$'))
        {
            string name = value[1..];
            if (machine.Variable(name) is not { Length: > 0 } path)
            {
                lines.Report(directive, $"The variable {RemoteText.EscapeShort(name)} is not set.");
                return null;
            }

            value = path;
        }

        return SshHostResolverLines.Require(directive, () => Connect(value, machine.IsWindows));
    }

    private static SshAgentConnector Connect(string path, bool isWindows)
    {
        string pipe = path.StartsWith(ShortPipePrefix, StringComparison.OrdinalIgnoreCase) ? $@"\{path}" : path;
        return isWindows && SshAgentPipeConnector.IsPipePath(pipe)
            ? SshAgentConnector.NamedPipe(pipe)
            : SshAgentConnector.UnixSocket(path);
    }

    // SshAgentConnector.Default, but for the machine of the configuration.
    private static SshAgentEnvironmentConnector DefaultOf(ConfigurationMachine machine) =>
        new(() => machine.Variable(SshAgentEnvironmentConnector.Variable), machine.IsWindows);
}
