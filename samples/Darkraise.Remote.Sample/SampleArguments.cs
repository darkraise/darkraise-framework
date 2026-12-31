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

    /// <inheritdoc cref="CommandLine.Legacy"/>
    public const string Legacy = CommandLine.Legacy;

    public const string Usage =
        $"darkraise-remote-sample {Command} --host <name> --user <name> --key <file> [--port 22] [--known-hosts <file>] "
        + $"[--inner 127.0.0.1:22] [{Legacy}]";

    private static readonly string[] Required = ["--host", "--user", "--key"];
    private static readonly string[] Options = [.. Required, "--port", "--known-hosts", "--inner"];

    /// <summary>Reads the command line.</summary>
    /// <param name="args">The command, then the options, each at most once and all but one with a value behind it.</param>
    /// <param name="reason">
    /// What is wrong, or empty. It never repeats an argument, which may be a password that somebody has put there.
    /// </param>
    /// <returns>The arguments, or null when something is wrong.</returns>
    public static SampleArguments? Parse(IReadOnlyList<string> args, out string reason) => Parse(args, UserFiles.Own, out reason);

    /// <summary>Reads the command line, with another place for the user's own <c>known_hosts</c> file.</summary>
    internal static SampleArguments? Parse(IReadOnlyList<string> args, UserFiles files, out string reason)
    {
        if (args.Count == 0)
        {
            return Refuse($"no command, and there are two: {Command} and {ConnectArguments.Command}", out reason);
        }

        if (args[0] != Command)
        {
            return Refuse($"argument 1 is no command, and there are two: {Command} and {ConnectArguments.Command}", out reason);
        }

        if (CommandLine.Read(args, 1, Options, [Legacy], out reason) is not { } line)
        {
            return null;
        }

        foreach (string option in Required)
        {
            if (line[option] is null)
            {
                return Refuse($"{option} is missing", out reason);
            }
        }

        if (CommandLine.ReadPort(line["--port"] ?? "22") is not { } port)
        {
            return Refuse("--port is not a number from 1 to 65535", out reason);
        }

        if (ReadEndpoint(line["--host"]!, port) is not { } server)
        {
            return Refuse("--host is not the name or the address of a host", out reason);
        }

        if (ReadInner(line["--inner"] ?? "127.0.0.1:22") is not { } inner)
        {
            return Refuse("--inner is not a host and a port, as in 127.0.0.1:22 or [::1]:22", out reason);
        }

        if ((line["--known-hosts"] ?? Find(files.KnownHosts)) is not { } knownHosts)
        {
            return Refuse("--known-hosts is missing, and the user has no home directory", out reason);
        }

        return new SampleArguments(server, line["--user"]!, line["--key"]!, knownHosts, inner, line.Has(Legacy));
    }

    private static SampleArguments? Refuse(string why, out string reason)
    {
        reason = why;
        return null;
    }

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
            : CommandLine.ReadPort(text[(colon + 1)..]) is { } port ? ReadEndpoint(host, port)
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
