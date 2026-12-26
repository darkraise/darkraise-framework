using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Configuration;

namespace Darkraise.Remote.Sample;

/// <summary>What the command line of <c>connect</c> names.</summary>
/// <param name="Host">The host by the name that <c>ssh</c> would get, with the user and the port where they are given.</param>
/// <param name="KeyFile">The private key to log in with, or null for those of the user's files.</param>
/// <param name="Agent">The agent to log in with, or null for that of the user's files.</param>
/// <param name="Configuration">The <c>ssh_config</c> file, or null for those that <c>ssh</c> reads.</param>
/// <param name="KnownHosts">The <c>known_hosts</c> file, or null for those that the configuration names.</param>
/// <param name="IsLegacy">Whether the host may use weak algorithms without a question.</param>
internal sealed record ConnectArguments(
    SshConfigurationQuery Host,
    string? KeyFile,
    SshAgentConnector? Agent,
    string? Configuration,
    string? KnownHosts,
    bool IsLegacy
)
{
    /// <summary>The command that opens a shell.</summary>
    public const string Command = "connect";

    public const string Usage =
        $"darkraise-remote-sample {Command} <host> [--user <name>] [--port <number>] [--key <file>] [--agent <socket or pipe>] "
        + $"[--config <file>] [--known-hosts <file>] [{CommandLine.Legacy}]";

    private static readonly string[] Options = ["--user", "--port", "--key", "--agent", "--config", "--known-hosts"];

    /// <summary>Reads the command line.</summary>
    /// <param name="args">The command, the host, then the options.</param>
    /// <param name="reason">What is wrong, or empty. It never repeats an argument.</param>
    /// <returns>The arguments, or null when something is wrong.</returns>
    public static ConnectArguments? Parse(IReadOnlyList<string> args, out string reason)
    {
        if (args.Count < 2)
        {
            reason = "the host is missing";
            return null;
        }

        if (CommandLine.Read(args, 2, Options, out reason) is not { } line)
        {
            return null;
        }

        int? port = line["--port"] is { } number ? CommandLine.ReadPort(number) : null;
        if (line["--port"] is not null && port is null)
        {
            reason = "--port is not a number from 1 to 65535";
            return null;
        }

        if (Try(() => new SshConfigurationQuery(args[1]) { Port = port }) is not { } host)
        {
            reason = "argument 2 is not the name or the address of a host";
            return null;
        }

        if (line["--user"] is { } user)
        {
            if (Try(() => host with { UserName = user }) is not { } named)
            {
                reason = "--user is not the name of a user";
                return null;
            }

            host = named;
        }

        SshAgentConnector? agent = line["--agent"] is { } path ? Try(() => ReadAgent(path)) : null;
        if (line["--agent"] is not null && agent is null)
        {
            reason = "--agent is not the path of a socket or a pipe";
            return null;
        }

        return new ConnectArguments(host, line["--key"], agent, line["--config"], line["--known-hosts"], line.IsLegacy);
    }

    // Agents on Windows listen on a pipe, and some of them on a socket.
    private static SshAgentConnector ReadAgent(string path) =>
        OperatingSystem.IsWindows() && path.Replace('/', '\\').StartsWith(@"\\.\pipe\", StringComparison.Ordinal)
            ? SshAgentConnector.NamedPipe(path)
            : SshAgentConnector.UnixSocket(path);

    private static T? Try<T>(Func<T> make)
        where T : class
    {
        try
        {
            return make();
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
