using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Configuration;

namespace Darkraise.Remote.Ssh;

// What runs on a host: its command, its terminal, its environment and the agent it may use.
[Experimental("DRREMOTE001")]
internal static class SshHostResolverShell
{
    private const string TerminalVariable = "TERM";

    // What the request for a terminal carries beside its type, at most: the size, and each mode there is.
    private const int BesideTerminalType = 1_024;

    // Nothing runs on a jump host, whose lines are only held to the rules. The options of the shell and those of the command are
    // the application's to change, so neither shares with the other what can be changed.
    public static (SshShellOptions Shell, SshCommandOptions CommandOptions, string? Command) Read(
        SshHostResolverLines lines,
        SshAgentConnector? identityAgent,
        CancellationToken cancellationToken
    )
    {
        var shell = new SshShellOptions();
        string? terminal = lines.ReadWord("RequestTTY", "auto", "yes", "true", "force", "no", "false");
        if (lines.IsJumpHost)
        {
            return (shell, new SshCommandOptions(), null);
        }

        if (terminal is "no" or "false" && lines.Find("RequestTTY") is { } directive)
        {
            lines.Report(directive, "A shell is opened on a terminal here. A command can run without one.");
        }

        string? command = lines.Find("RemoteCommand")?.Arguments[0];
        if (command is not null && ConfigurationCheck.IsNone(command))
        {
            command = null;
        }

        if (command is not null && !SshSessionStart.Fits(SshSessionStart.Execute, 0, command))
        {
            throw TooLong(lines.Find("RemoteCommand")!, "The command");
        }

        shell.Command = terminal is "yes" or "true" or "force" ? command : null;
        shell.ForwardAgent = SshHostResolverAgents.ReadForwardedAgent(lines, identityAgent);
        Dictionary<string, string> environment = ReadEnvironment(lines, shell.Terminal, cancellationToken);
        shell.Environment = environment;
        var commandOptions = new SshCommandOptions
        {
            Environment = new Dictionary<string, string>(environment, StringComparer.Ordinal),
            ForwardAgent = shell.ForwardAgent,
        };
        return (shell, commandOptions, command);
    }

    // SetEnv wins over SendEnv. The variable that names the terminal goes with the terminal, as with ssh.
    private static Dictionary<string, string> ReadEnvironment(
        SshHostResolverLines lines,
        SshTerminalOptions terminal,
        CancellationToken cancellationToken
    )
    {
        ConfigurationMachine machine = lines.Machine;
        SshDirective[] sent = [.. lines.FindAll("SendEnv")];
        Dictionary<string, string> environment = new(StringComparer.Ordinal);
        if (sent.Length > 0)
        {
            foreach (string name in machine.VariableNames())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Array.Find(sent, line => Picks(line, name)) is not { } line || machine.Variable(name) is not { } value)
                {
                    continue;
                }

                // The file has not written the value, so its length is no fault of the line.
                if (SshSessionStart.Fits(SshSessionStart.SetVariable, 0, name, value))
                {
                    environment[name] = value;
                }
                else
                {
                    lines.Report(
                        line,
                        $"The variable {RemoteText.EscapeShort(name)} is longer than a message of SSH and is not sent."
                    );
                }
            }
        }

        if (lines.Find("SetEnv") is not { } set)
        {
            return environment;
        }

        foreach (string argument in set.Arguments)
        {
            int equals = argument.IndexOf('=');
            string name = argument[..equals];
            string value = argument[(equals + 1)..];
            bool fits =
                name == TerminalVariable
                    ? SshSessionStart.Fits(SshSessionStart.AskForTerminal, BesideTerminalType, value)
                    : SshSessionStart.Fits(SshSessionStart.SetVariable, 0, name, value);
            if (!fits)
            {
                throw TooLong(set, $"The variable {RemoteText.EscapeShort(name)}");
            }

            if (name != TerminalVariable)
            {
                environment[name] = value;
            }
            else if (value.Length > 0)
            {
                environment.Remove(name);
                terminal.TerminalType = value;
            }
        }

        return environment;
    }

    private static bool Picks(SshDirective directive, string name) =>
        directive.Arguments.Any(pattern => RemotePattern.Matches(name, pattern, ignoreCase: false));

    // Without the text, which may hold a secret and fills the screen in any case.
    private static SshConfigurationException TooLong(SshDirective directive, string what) =>
        ConfigurationText.Fail(directive, $"{what} is longer than a message of SSH.");
}
