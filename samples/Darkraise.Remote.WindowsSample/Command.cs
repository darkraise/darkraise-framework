using Darkraise.Remote.Sample;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Configuration;

namespace Darkraise.Remote.WindowsSample;

/// <summary>One of the commands of this program, with what its command line names.</summary>
internal abstract record Command
{
    public const string Program = "darkraise-remote-windows-sample";

    public const string Usage = $"""
        usage: {Program} connect <host> [--user <name>] [--port <number>] [--key <file>] [--agent pageant|<pipe>|<socket>]
                   [--config <file>] [--known-hosts <file>] [--legacy] [--remember]
               {Program} forget <host> [--user <name>] [--port <number>] [--config <file>]
               {Program} serial [<port>]
        """;

    private static readonly string[] ForgetOptions = ["--user", "--port", "--config"];

    /// <summary>Reads the command line.</summary>
    /// <param name="args">The command line.</param>
    /// <param name="pageant">What <c>--agent pageant</c> means.</param>
    /// <param name="reason">What is wrong, or empty. It never repeats an argument.</param>
    /// <returns>The command, or null when something is wrong.</returns>
    public static Command? Parse(IReadOnlyList<string> args, SshAgentConnector pageant, out string reason)
    {
        reason = "";
        switch (args)
        {
            case ["connect", ..]:
                return ConnectArguments.Parse(args, out reason, pageant, canRemember: true) is { } arguments
                    ? new ConnectCommand(arguments)
                    : null;
            case ["forget", ..]:
                return ConnectArguments.ReadHost(args, ForgetOptions, [], out CommandLine line, out reason) is { } host
                    ? new ForgetCommand(host, line["--config"])
                    : null;
            case ["serial"]:
                return new SerialCommand(null);
            case ["serial", { Length: > 0 } port]:
                return new SerialCommand(port);
            case ["serial", ..]:
                reason = "serial takes the name of one port, or nothing";
                return null;
            default:
                reason = "the first argument is not connect, forget or serial";
                return null;
        }
    }

    /// <summary>Runs it.</summary>
    /// <param name="terminal">The terminal of the program.</param>
    /// <param name="files">The files of the user, for what the command line does not name.</param>
    /// <param name="store">Where passwords are remembered.</param>
    /// <param name="cancellationToken">Ends it.</param>
    /// <returns>The exit code of the program.</returns>
    public abstract Task<int> RunAsync(
        ITerminal terminal,
        UserFiles files,
        IRemoteSecretStore store,
        CancellationToken cancellationToken
    );

    private sealed record ConnectCommand(ConnectArguments Arguments) : Command
    {
        public override async Task<int> RunAsync(
            ITerminal terminal,
            UserFiles files,
            IRemoteSecretStore store,
            CancellationToken cancellationToken
        )
        {
            // Without the option nothing looks into the store.
            using RememberedPassword? password = Arguments.Remembers ? new RememberedPassword(store) : null;
            return await new Connect(Arguments, terminal, files, password).RunAsync(cancellationToken);
        }
    }

    private sealed record ForgetCommand(SshConfigurationQuery Host, string? Configuration) : Command
    {
        public override Task<int> RunAsync(
            ITerminal terminal,
            UserFiles files,
            IRemoteSecretStore store,
            CancellationToken cancellationToken
        ) =>
            RememberedPassword.ForgetAsync(
                Host,
                Configuration is { } file ? new SshConfiguration(file) : files.Configuration(),
                store,
                terminal,
                cancellationToken
            );
    }

    private sealed record SerialCommand(string? Port) : Command
    {
        public override Task<int> RunAsync(
            ITerminal terminal,
            UserFiles files,
            IRemoteSecretStore store,
            CancellationToken cancellationToken
        ) =>
            Port is { } port
                ? new SerialSession(port, terminal).RunAsync(cancellationToken)
                : SerialSession.ListAsync(terminal, cancellationToken);
    }
}
