using System.Globalization;
using Darkraise.Remote.Ssh.KnownHosts;

namespace Darkraise.Remote.Sample;

/// <summary>What the command line of <c>check</c> names.</summary>
/// <param name="Server">The server.</param>
/// <param name="User">The account on it.</param>
/// <param name="KeyFile">The private key that opens the account. It has no passphrase.</param>
/// <param name="KnownHosts">The known_hosts file that has the server's key.</param>
/// <param name="Inner">The server's SSH port as the server itself reaches it.</param>
/// <param name="IsLegacy">Whether the server is so old that it needs algorithms which are off by default.</param>
internal sealed record SampleArguments(
    RemoteEndpoint Server,
    string User,
    string KeyFile,
    string KnownHosts,
    RemoteEndpoint Inner,
    bool IsLegacy
)
{
    /// <summary>
    /// The variable that has the account's password. No option takes it, because others can see a command line.
    /// </summary>
    public const string PasswordVariable = "DARKRAISE_REMOTE_SAMPLE_PASSWORD";

    /// <summary>The command that runs the scenarios.</summary>
    public const string Command = "check";

    /// <summary>The option that allows weak algorithms. It has no value.</summary>
    public const string Legacy = "--legacy";

    public const string Usage =
        $"usage: darkraise-remote-sample {Command} --host <name> --user <name> --key <file> [--port 22] [--known-hosts <file>] "
        + $"[--inner 127.0.0.1:22] [{Legacy}]";

    private static readonly string[] Required = ["--host", "--user", "--key"];
    private static readonly string[] Optional = ["--port", "--known-hosts", "--inner"];

    /// <summary>Reads the command line.</summary>
    /// <param name="args">The command, then the options, each at most once and all but one with a value behind it.</param>
    /// <param name="reason">
    /// What is wrong, or empty. It never repeats an argument, which may be a password that somebody has put there.
    /// </param>
    /// <returns>The arguments, or null when something is wrong.</returns>
    public static SampleArguments? Parse(IReadOnlyList<string> args, out string reason) =>
        Parse(args, static () => KnownHostsFile.DefaultPath, out reason);

    /// <summary>Reads the command line, with another place for the user's own <c>known_hosts</c> file.</summary>
    internal static SampleArguments? Parse(IReadOnlyList<string> args, Func<string> defaultKnownHosts, out string reason)
    {
        reason = "";
        if (args.Count == 0)
        {
            return Refuse($"no command, and there is one: {Command}", out reason);
        }

        if (args[0] != Command)
        {
            return Refuse($"argument 1 is no command, and there is one: {Command}", out reason);
        }

        Dictionary<string, string> values = [];
        bool isLegacy = false;
        for (int i = 1; i < args.Count; i++)
        {
            string option = args[i];
            if (option == Legacy)
            {
                if (isLegacy)
                {
                    return Refuse($"{option} is there twice", out reason);
                }

                isLegacy = true;
                continue;
            }

            if (!Required.Contains(option) && !Optional.Contains(option))
            {
                return Refuse($"argument {i + 1} is not one of the options", out reason);
            }

            i++;
            if (i == args.Count || args[i].Length == 0)
            {
                return Refuse($"{option} has no value", out reason);
            }

            if (!values.TryAdd(option, args[i]))
            {
                return Refuse($"{option} is there twice", out reason);
            }
        }

        foreach (string option in Required)
        {
            if (!values.ContainsKey(option))
            {
                return Refuse($"{option} is missing", out reason);
            }
        }

        if (ReadPort(values.GetValueOrDefault("--port", "22")) is not { } port)
        {
            return Refuse("--port is not a number from 1 to 65535", out reason);
        }

        if (ReadEndpoint(values["--host"], port) is not { } server)
        {
            return Refuse("--host is not the name or the address of a host", out reason);
        }

        if (ReadInner(values.GetValueOrDefault("--inner", "127.0.0.1:22")) is not { } inner)
        {
            return Refuse("--inner is not a host and a port, as in 127.0.0.1:22 or [::1]:22", out reason);
        }

        if ((values.GetValueOrDefault("--known-hosts") ?? Find(defaultKnownHosts)) is not { } knownHosts)
        {
            return Refuse("--known-hosts is missing, and the user has no home directory", out reason);
        }

        return new SampleArguments(server, values["--user"], values["--key"], knownHosts, inner, isLegacy);
    }

    private static SampleArguments? Refuse(string why, out string reason)
    {
        reason = why;
        return null;
    }

    private static int? ReadPort(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int port) && port is >= 1 and <= 65535
            ? port
            : null;

    private static RemoteEndpoint? ReadEndpoint(string host, int port)
    {
        try
        {
            return new RemoteEndpoint(host, port);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // Without brackets nobody can tell where an IPv6 address ends and its port begins.
    private static RemoteEndpoint? ReadInner(string text)
    {
        int colon = text.LastIndexOf(':');
        string host = text[..Math.Max(colon, 0)];
        return host.Contains(':') && !host.StartsWith('[') ? null
            : ReadPort(text[(colon + 1)..]) is { } port ? ReadEndpoint(host, port)
            : null;
    }

    private static string? Find(Func<string> defaultKnownHosts)
    {
        try
        {
            return defaultKnownHosts();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
