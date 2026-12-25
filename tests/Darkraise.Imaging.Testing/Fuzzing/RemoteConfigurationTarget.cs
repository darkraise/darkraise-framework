using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Configuration;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>remote-ssh-configuration-files</c> target: files in the format of <c>ssh_config</c>, parted by a NUL, and what they
/// hold for the host <c>web</c>. The first is the user's, the second the system's, the next five are those that an
/// <c>Include</c> can find, and the last is what DNS answers.
/// </summary>
/// <remarks>
/// The files, the variables, the addresses and DNS are tables of the run, so no result depends on this machine. A run is a
/// finding too when the same files say something else the second time, when a file is opened without the look at who can write
/// to it, when the host in effect is none that can be connected to, or when an option that has one value has two. Every value
/// goes through the readers of values, which promise a form as well.
/// </remarks>
public static class RemoteConfigurationTarget
{
    /// <summary>The largest input.</summary>
    public const int MaxInputBytes = 65_536;

    // MaxConfigurationLength of a run. An input can pass it, and one that takes away many names from many others ends in time,
    // long before the limit that the evaluation has for that.
    private const int MaxLength = 16_384;
    private const int MaxLineLength = 2_048;
    private const int MaxFiles = 32;
    private const int MaxDepth = 4;

    // The buffer that a file is read into, and the one that keeps what was read, which is no longer than MaxLength.
    private const long MaxRequest = MaxLength;

    // Those two for each file: two evaluations of two passes each.
    private const long BufferBudget = 2 * 2 * MaxFiles * 2 * MaxRequest;

    // The most that was measured is 39 MB, for Include lines full of one-letter patterns, each of which lists the folder.
    private const long HeapCeiling = 64 * 1024 * 1024;

    // The options with a value for each line.
    private static readonly string[] Additive =
    [
        "IdentityFile",
        "CertificateFile",
        "LocalForward",
        "RemoteForward",
        "DynamicForward",
        "SendEnv",
        "Match",
        "Include",
    ];

    private static readonly string[] Paths =
    [
        "/home/alice/.ssh/config",
        "/etc/ssh/ssh_config",
        "/home/alice/.ssh/a",
        "/home/alice/.ssh/b",
        "/home/alice/.ssh/d/web",
        "/home/alice/.ssh/d/.c",
        "/etc/ssh/a",
    ];

    private static readonly string[] Algorithms = ["aes128-ctr", "aes256-ctr", "aes256-gcm@openssh.com"];

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "remote-ssh-configuration-files",
            [RemoteRun.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/RemoteConfigurationTarget.cs",
                "src/Darkraise/Remote/RemoteDiagnostics.cs",
                "src/Darkraise/Remote/RemotePattern.cs",
                "src/Darkraise/Remote/Ssh/Configuration",
                .. RemoteRun.SharedSources,
            ],
            RemoteRun.Budgets(MaxRequest) with
            {
                BufferBudget = BufferBudget,
                HeapCeiling = HeapCeiling,
            },
            "remote-ssh-configuration-files.dict",
            false,
            Run,
            RemoteRun.IsExpected
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is 0 or > MaxInputBytes)
        {
            return;
        }

        context.MarkIdentifyDone();
        RemoteRun.Counted(() => Evaluate(input, context.CancellationToken));
    }

    private static void Evaluate(ReadOnlyMemory<byte> input, CancellationToken cancellationToken)
    {
        SshConfiguration files = Part(input);
        (SshHostConfiguration? first, string said) = Read(files, cancellationToken);
        (_, string again) = Read(files, cancellationToken);
        Promise(said == again, "The same files say something else the second time.");
        if (first is null)
        {
            return;
        }

        try
        {
            _ = new RemoteEndpoint(first.HostName, first.Port);
        }
        catch (ArgumentException e)
        {
            throw new InvalidOperationException("The host in effect is none that can be connected to.", e);
        }

        Promise(first.UserName.Length > 0, "There is no user in effect.");
        HashSet<string> options = new(StringComparer.OrdinalIgnoreCase);
        foreach (SshDirective directive in Lines(first))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Promise(directive.Line > 0 && Paths.Contains(directive.File), "A line is in no file.");
            Promise(
                Additive.Contains(directive.Keyword) || options.Add(directive.Keyword),
                "An option that has one value has two."
            );
            foreach (string argument in directive.Arguments)
            {
                ReadValue(argument);
            }
        }
    }

    // What the files say in one text, or how they failed.
    private static (SshHostConfiguration? Configuration, string Said) Read(
        SshConfiguration files,
        CancellationToken cancellationToken
    )
    {
        SshHostConfiguration configuration;
        try
        {
            configuration = files.EvaluateHereAsync(new SshConfigurationQuery("web"), cancellationToken).GetAwaiter().GetResult();
        }
        catch (SshConfigurationException e)
        {
            return (null, e.Message);
        }

        var said = new StringBuilder();
        said.Append(
            CultureInfo.InvariantCulture,
            $"{configuration.HostName}\n{configuration.UserName}\n{configuration.Port}\n{configuration.Directives.Count}\n"
        );
        foreach (SshDirective directive in Lines(configuration))
        {
            said.Append(CultureInfo.InvariantCulture, $"{directive.File} {directive.Line} {directive.Keyword}");
            foreach (string argument in directive.Arguments)
            {
                said.Append('\0').Append(argument);
            }

            said.Append('\n');
        }

        foreach (SshUnappliedDirective left in configuration.NotApplied)
        {
            said.Append(CultureInfo.InvariantCulture, $"{left.Host} {left.IsSecurityRelevant} {left.Reason}\n");
        }

        return (configuration, said.ToString());
    }

    private static IEnumerable<SshDirective> Lines(SshHostConfiguration configuration) =>
        configuration.Directives.Concat(configuration.NotApplied.Select(static left => left.Directive));

    // Each reader takes any text. What one of them takes has the form it promises.
    private static void ReadValue(string value)
    {
        if (ConfigurationValues.TryReadTime(value, out TimeSpan time))
        {
            Promise(time >= TimeSpan.Zero || time == Timeout.InfiniteTimeSpan, "A time is negative.");
        }

        if (ConfigurationValues.TryReadSize(value, out long size))
        {
            Promise(size >= 0, "A size is negative.");
        }

        if (ConfigurationValues.TryReadPort(value, out int number))
        {
            Promise(number is >= 0 and <= IPEndPoint.MaxPort, "A port is out of its range.");
        }

        if (ConfigurationValues.TryReadForwardEnd(value, out string? host, out int port, out string? path))
        {
            Promise(port is >= 0 and <= IPEndPoint.MaxPort, "A port of a forward is out of its range.");
            Promise(path is null || (host is null && path.Contains('/')), "A path of a forward is none.");
        }

        foreach ((string? User, string Host, int? Port) hop in ConfigurationValues.ReadJump(value) ?? [])
        {
            Promise(hop.Host.Length > 0 && !hop.Host.Any(char.IsWhiteSpace), "A jump host has no name.");
            Promise(hop.User is null || (hop.User.Length > 0 && !hop.User.Any(char.IsControl)), "A user of a jump host is none.");
            Promise(hop.Port is null or (> 0 and <= IPEndPoint.MaxPort), "A port of a jump host is out of its range.");
        }

        bool isFlag = ConfigurationValues.TryReadFlag(value, out bool flag);
        Promise(isFlag || !flag, "What is no flag is set.");
        _ = ConfigurationValues.Matches("aes128-ctr", value, ignoreCase: false);
        IReadOnlyList<string> names = ConfigurationValues.Assemble(value, Algorithms[..2], Algorithms, wildcards: true);
        Promise(names.Distinct().Count() == names.Count, "A list of algorithms names one twice.");
    }

    // A machine with the files of the input. It is made in the run, as all that touches the module.
    private static SshConfiguration Part(ReadOnlyMemory<byte> input)
    {
        Dictionary<string, byte[]> files = new(StringComparer.Ordinal);
        string? answer = null;
        ReadOnlyMemory<byte> rest = input;
        for (int i = 0; i <= Paths.Length; i++)
        {
            int end = rest.Span.IndexOf((byte)0);
            ReadOnlyMemory<byte> part = end < 0 ? rest : rest[..end];
            if (i == Paths.Length)
            {
                answer = Encoding.UTF8.GetString(part.Span);
            }
            else
            {
                files.Add(Paths[i], part.ToArray());
            }

            if (end < 0)
            {
                break;
            }

            rest = rest[(end + 1)..];
        }

        return new SshConfiguration
        {
            Limits = new RemoteLimits
            {
                MaxConfigurationLength = MaxLength,
                MaxConfigurationLineLength = MaxLineLength,
                MaxConfigurationFiles = MaxFiles,
                MaxConfigurationDepth = MaxDepth,
            },
            Machine = new ConfigurationMachine
            {
                Home = "/home/alice",
                SystemDirectory = "/etc/ssh",
                LocalUser = "alice",
                LocalHost = "desk.example.net",
                UserId = "1000",
                IsWindows = false,
                SoftwareVersion = "Darkraise_1.0.0",
                Variable = static name =>
                    name switch
                    {
                        "PATHS" => "/run/%h",
                        "HOSTS" => "a,b@c",
                        "EMPTY" => "",
                        _ => null,
                    },
                VariableNames = static () => ["PATHS", "HOSTS", "EMPTY"],
                OpenFile = (path, isGuarded) =>
                {
                    // What a file system may throw would come back as a failure of the configuration.
                    return !isGuarded
                            ? throw new UnreachableException("A file is opened without the look at who can write to it.")
                        : files.TryGetValue(path, out byte[]? content) ? new MemoryStream(content, writable: false)
                        : null;
                },
                ListDirectory = directory => Names(files.Keys, directory),
                LocalAddresses = static _ => [IPAddress.Loopback, IPAddress.IPv6Loopback],
                // As the resolver of a system, which knows no name of more than 255 characters.
                CanonicalName = (name, _) => Task.FromResult(name.Length <= 255 && !name.StartsWith('x') ? answer : null),
            },
        };
    }

    private static string[] Names(IEnumerable<string> paths, string directory) =>
        [
            .. paths
                .Where(path => path.StartsWith(directory, StringComparison.Ordinal))
                .Select(path => path[directory.Length..].Split('/')[0])
                .Distinct(),
        ];

    private static void Promise(bool holds, string broken)
    {
        if (!holds)
        {
            throw new InvalidOperationException(broken);
        }
    }
}
