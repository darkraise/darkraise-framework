using System.Globalization;
using System.Text;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Configuration;

// The user's own OpenSSH reads the same files: `ssh -G` prints what is in effect for a host and connects nowhere.
public sealed class SshConfigurationOpenSshTests(ITestOutputHelper output) : IDisposable
{
    // The variable of the files. What it holds is not looked at again, and it looks like no path, which Git's shell would change.
    private const string Variable = "DARKRAISE_PART";
    private const string VariableValue = "part-%h";

    // What most of the files need.
    private static readonly (int Major, int Minor) OldestVersion = (8, 0);

    // A block that holds sends a variable of its own, so the variables tell which blocks do.
    private static readonly OpenSshFile[] Files =
    [
        new(
            "lines",
            (8, 0),
            $"""
            # a comment
            hostname = "Real.Example.org"
            {"\t"}PORT=2222
            Port 23
            User=bob
            IdentityFile /keys/a
            IdentityFile "/keys/b c"
            IdentityFile /keys/a
            identityfile=/keys/d#e # f
            IdentityFile 'C:\keys\g'
            IdentityFile h\ i
            RemoteCommand echo "yes" # no comment
            BindAddress	127.0.0.1   # a comment
            Compression yes
            Compression no
            """
        ),
        new(
            "hosts",
            (8, 0),
            """
            Host web
              SendEnv M1
            Host w?b !web
              SendEnv M2
            Host *.org "web"
              SendEnv M3
            Host Web
              SendEnv M4
            Host * !db*
              SendEnv M5
            Host=web
              SendEnv M6
            Host web,db
              SendEnv M7
            Host !db
              SendEnv M8
            """
        ),
        new(
            "matches",
            (8, 0),
            """
            Hostname Real.example.org
            User bob
            Match host web
              SendEnv M1
            Match host REAL.*
              SendEnv M2
            Match originalhost WEB user bob
              SendEnv M3
            Match user Bob
              SendEnv M4
            Match !user root,al* host *.example.org
              SendEnv M5
            Match host *,!real.*
              SendEnv M6
            Match localuser *
              SendEnv M7
            Match localuser no-such-user
              SendEnv M8
            Match all
              SendEnv M9
            Match host real.example.org all
              SendEnv M10
            Match !host web
              Port 2222
            """
        ),
        new(
            "query",
            (8, 0),
            """
            User bob
            Port 23
            Match user root
              SendEnv M1
            Match user bob
              SendEnv M2
            RemoteCommand %r %p
            """
        )
        {
            UserName = "root",
            Port = 24,
        },
        new(
            "final pass",
            (8, 0),
            """
            Hostname Real.example.org
            Host real.example.org
              Port 2222
            Host web
              SendEnv M1
            Match final
              SendEnv M2
              User bob
            Match canonical host real.example.org
              SendEnv M3
              Hostname other.example.org
            Match !final
              SendEnv M4
            """
        ),
        new(
            "canonical",
            (8, 0),
            """
            CanonicalizeHostname yes
            CanonicalDomains none
            Match canonical host web
              SendEnv M1
            Match host WEB
              SendEnv M2
            Match !canonical
              Port 2222
            """
        )
        {
            Host = "WEB",
        },
        new(
            "address",
            (8, 0),
            """
            Match final host 2001:db8::1
              SendEnv M1
            Host 2001:DB8*
              SendEnv M2
            """
        )
        {
            Host = "2001:DB8:0:0::1",
        },
        new(
            "includes",
            (8, 0),
            """
            Host other
              Include "{folder}/never"
            Host web
              Include "{folder}/part-*" "{folder}/nothing"
              SendEnv M1
            Include "{folder}/part-[!1b]"
            Host real.example.org
              SendEnv M2
            """
        )
        {
            Included =
            [
                ("never", "SendEnv M3\nMatch all\nSendEnv M4\nMatch final\nHostname real.example.org"),
                ("part-1", "Hostname Real.example.org\nHost other\nSendEnv M5"),
                ("part-B", "SendEnv M6\nPort 2222"),
                ("part-a", "Port 23\nMatch host real.*\nSendEnv M7"),
            ],
        },
        new(
            "environment",
            (8, 7),
            """
            SendEnv LANG LC_* A* M1
            SendEnv -LC_? -A? M2
            SendEnv M3 M1
            SetEnv A=1 "B=2 3" A=4
            SetEnv C=5
            """
        ),
        new(
            "command then jump",
            (8, 0),
            """
            ProxyCommand nc %h %p # 1
            ProxyJump gate
            """
        ),
        new(
            "jump then command",
            (8, 0),
            """
            ProxyJump bob@gate:2200,[2001:db8::1]:23,last
            ProxyCommand nc %h %p
            """
        ),
        new(
            "no jump then command",
            (8, 0),
            """
            ProxyJump none
            ProxyCommand nc %h %p
            """
        ),
        new(
            "tokens",
            (9, 0),
            """
            Hostname %h.example.org
            User bob
            Port 2222
            HostKeyAlias Web-Key
            RemoteCommand %% %d %h %i %k %L %l %n %p %r %u ${DARKRAISE_PART}
            IdentityAgent ~/%k-%h
            UserKnownHostsFile ~/known-%n /${DARKRAISE_PART}/%p "/a b"
            """
        ),
        new(
            "forwards",
            (8, 0),
            """
            LocalForward 8080 intra:80
            LocalForward 127.0.0.1:8081 [2001:db8::1]:80
            LocalForward *:8082 intra:80
            LocalForward 8080 intra:80
            LocalForward /run/a intra:80
            RemoteForward 8080 intra:80
            RemoteForward /run/c /run/d
            RemoteForward 0 intra:80
            """
        ),
        new(
            "dynamic forwards",
            (8, 0),
            """
            DynamicForward 1080
            DynamicForward [::1]:1081
            DynamicForward localhost:1082
            DynamicForward 1080
            """
        ),
        new(
            "others ignored",
            (8, 0),
            """
            IgnoreUnknown Foo*,Bar
            FooOption a b
            Bar 1
            Match user no-such-user
            FooOption x
            Match all
            SendEnv M1
            """
        ),
        new(
            "tags",
            (9, 4),
            """
            Match tagged blue
              SendEnv M1
            Match all
              Tag blue
              Tag red
            Match tagged blue
              SendEnv M2
            Match tagged Blue
              SendEnv M3
            Match !tagged red,b?ue
              SendEnv M4
            """
        ),
        new(
            "networks",
            (9, 4),
            """
            Match localnetwork 127.0.0.0/8
              SendEnv M1
            Match localnetwork 192.0.2.0/24,0.0.0.0/0
              SendEnv M2
            Match localnetwork 192.0.2.0/24
              SendEnv M3
            Match !localnetwork 192.0.2.0/24
              SendEnv M4
            """
        )
        {
            NeedsInterfaces = true,
        },
        new(
            "tag asked for",
            (9, 4),
            """
            Tag red
            Match tagged blue
              SendEnv M1
            """
        )
        {
            Tag = "blue",
        },
        new(
            "all tokens",
            (9, 9),
            """
            User bob
            ProxyJump carol@gate.example.org:2200
            Include "{folder}/%n-%h" "{folder}/${DARKRAISE_PART}"
            RemoteCommand %C %j
            """
        )
        {
            Included = [("web-web", "Port 2222"), ("part-%h", "SendEnv M1")],
        },
        new(
            "name of the key",
            (9, 9),
            """
            Hostname real
            Include "{folder}/%k"
            HostKeyAlias Alias
            Include "{folder}/%k"
            RemoteCommand %k
            """
        )
        {
            Included = [("real", "SendEnv M1"), ("web", "SendEnv M2"), ("Alias", "SendEnv M3")],
        },
        new(
            "sessions",
            (10, 0),
            """
            Match sessiontype shell
              SendEnv M1
            Match sessiontype exec,none command "make *"
              SendEnv M2
            Match command=make*
              SendEnv M3
            Match command ""
              SendEnv M4
            Match host=web version=OpenSSH_*
              SendEnv M5
            Match version Darkraise_*
              SendEnv M6
            """
        )
        {
            Command = "make all",
        },
        new(
            "more tokens",
            (10, 0),
            """
            User on-%n-%k
            HostKeyAlias key
            SetEnv A=%h B%h=%r C=${DARKRAISE_PART}
            Match command "" tagged ""
              SendEnv M1
            """
        ),
        new("refused 1", (8, 0), "User bob carol") { IsRefused = true },
        new("refused 2", (8, 0), "Host \"web") { IsRefused = true },
        new("refused 3", (8, 0), "Match all host web") { IsRefused = true },
        new("refused 4", (8, 0), "ProxyJump a,,b") { IsRefused = true },
        new("refused 5", (8, 0), "Host other\nMatch user") { IsRefused = true },
        new("refused 6", (8, 0), "Port 0") { IsRefused = true },
    ];

    private static readonly string[] AlgorithmLines =
    [
        "HostKeyAlgorithms ssh-ed25519",
        "HostKeyAlgorithms *-cert-v01@openssh.com",
        "HostKeyAlgorithms ssh-ed25519-cert-v01@openssh.com,rsa-sha2-256",
        "HostKeyAlgorithms -ecdsa*",
        "HostKeyAlgorithms ^rsa-sha2-512-cert-v01@openssh.com",
        "HostKeyAlgorithms +ssh-rsa",
        "HostKeyAlgorithms ^ssh-rsa",
        "HostKeyAlgorithms -ssh-rsa",
        "HostKeyAlgorithms ssh-rsa,ssh-ed25519",
        "PubkeyAcceptedAlgorithms *-cert-v01@openssh.com",
        "PubkeyAcceptedAlgorithms -*-cert-v01@openssh.com",
        "PubkeyAcceptedAlgorithms sk-*,ssh-ed25519-cert-v01@openssh.com",
        "PubkeyAcceptedAlgorithms +ssh-rsa",
        "CASignatureAlgorithms ssh-ed25519,rsa-sha2-512",
        "CASignatureAlgorithms -rsa*",
        "CASignatureAlgorithms ^sk-*",
    ];

    // Those of the options that name no signatures, with names that only an old server needs.
    private static readonly string[] OldLines =
    [
        "MACs +hmac-sha1",
        "MACs ^hmac-sha2-256,hmac-sha1",
        "MACs hmac-sha1,hmac-sha2-512,hmac-sha1-etm@openssh.com,hmac-sha2-256",
        "MACs -hmac-sha1*,hmac-sha2-256",
        "MACs hmac-md5,umac-64@openssh.com,hmac-sha1",
        "KexAlgorithms +diffie-hellman-group14-sha1",
        "KexAlgorithms ^diffie-hellman-group14-sha1,diffie-hellman-group-exchange-sha256",
        "KexAlgorithms diffie-hellman-group18-sha512,diffie-hellman-group14-sha256,diffie-hellman-group16-sha512",
        "KexAlgorithms -diffie-hellman-*",
        "KexAlgorithms diffie-hellman-group1-sha1,diffie-hellman-group14-sha1,curve25519-sha256",
    ];

    // The options that both sides are compared by, beside the host, the user and the port.
    private static readonly HashSet<string> Compared = new(StringComparer.Ordinal)
    {
        "bindaddress",
        "compression",
        "dynamicforward",
        "hostkeyalias",
        "identityagent",
        "identityfile",
        "localforward",
        "proxycommand",
        "proxyjump",
        "remotecommand",
        "remoteforward",
        "sendenv",
        "setenv",
        "tag",
        "userknownhostsfile",
    };

    // Those that ssh prints when no file has them.
    private static readonly HashSet<string> Defaulted = new(StringComparer.Ordinal)
    {
        "compression",
        "identityfile",
        "userknownhostsfile",
    };

    private readonly ConfigurationFolder _folder = new();

    // The files that both sides have read, and those that both have refused.
    private int _compared;
    private int _refused;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    // Two programs, and one for each file. As many files as an ssh of the first version here knows have to be compared, or an ssh
    // whose version is misread would find no difference in nothing.
    [Fact(Timeout = 120_000)]
    public async Task Ssh_reads_the_same_out_of_the_same_files()
    {
        OpenSshClient client = await StartAsync();
        Assert.SkipWhen(client.Version.CompareTo(OldestVersion) < 0, "This ssh is older than every file here.");
        string?[] differences = await Task.WhenAll(Files.Select(file => CompareAsync(client, file)));
        string[] wrong = [.. differences.OfType<string>()];
        Assert.True(wrong.Length == 0, string.Join("\n\n", wrong));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Compared: {_compared} files, and {_refused} refused."));
        Assert.True(_compared >= Files.Count(static file => file.Version == OldestVersion && !file.IsRefused));
        Assert.Equal(Files.Count(static file => file.IsRefused), _refused);
    }

    // The lists that name certificates. What ssh has and this module does not is left out, and the order of its own lists is
    // another one, so each list is held to the same names. Before 8.8 ssh had ssh-rsa in its own lists, which this module takes only
    // where a line writes it out.
    [Fact(Timeout = 120_000)]
    public async Task Ssh_makes_the_same_lists_of_algorithms_with_certificates()
    {
        OpenSshClient client = await StartAsync();
        Assert.SkipWhen(client.Version.CompareTo((8, 8)) < 0, "This ssh has ssh-rsa in its own lists.");
        string?[] differences = await Task.WhenAll(
            AlgorithmLines.Select((line, index) => CompareAlgorithmsAsync(client, line, $"algorithms-{index}"))
        );
        string[] wrong = [.. differences.OfType<string>()];
        Assert.True(wrong.Length == 0, string.Join("\n\n", wrong));
    }

    // The same of the MACs and the key exchanges. ssh has some of the old names among its own, which this module takes only where
    // a line writes them out, so those that the line does not name are left out. So is what this ssh does not know yet.
    [Fact(Timeout = 120_000)]
    public async Task Ssh_makes_the_same_lists_of_old_MACs_and_key_exchanges()
    {
        OpenSshClient client = await StartAsync();
        Assert.SkipWhen(client.Version.CompareTo(OldestVersion) < 0, "This ssh is older than every file here.");
        LimitedProgramResult[] known = await Task.WhenAll(
            client.Program.RunAsync([], ["-Q", "mac"]),
            client.Program.RunAsync([], ["-Q", "kex"])
        );
        Assert.All(known, static one => Assert.True(one.ExitCode == 0, one.Text));
        HashSet<string> names = [.. known.SelectMany(ReadLines).Select(static line => line.Key)];
        string?[] differences = await Task.WhenAll(
            OldLines.Select((line, index) => CompareOldAsync(client, names, line, $"old-{index}"))
        );
        string[] wrong = [.. differences.OfType<string>()];
        Assert.True(wrong.Length == 0, string.Join("\n\n", wrong));
    }

    private async Task<string?> CompareOldAsync(OpenSshClient client, HashSet<string> known, string line, string name)
    {
        (string printed, SshAlgorithms algorithms) = await ReadBothAsync(client, line, name);
        bool isMac = line.StartsWith("MACs ", StringComparison.Ordinal);
        string list = line.Split(' ')[1];
        string[] written = list.TrimStart('+', '-', '^').Split(',');
        IEnumerable<string> theirs = printed.Split(',').Where(one => IsHere(one) && (!IsOld(one) || written.Contains(one)));
        IEnumerable<string> own = (
            isMac ? algorithms.Macs.Select(SshAlgorithms.NameOf) : algorithms.KeyExchanges.Select(SshAlgorithms.NameOf)
        ).Where(known.Contains);

        // The order of a line is that of both. Behind it each has its own.
        int ordered = list[0] switch
        {
            '+' or '-' => 0,
            '^' => written.Length,
            _ => int.MaxValue,
        };
        string[] ofSsh = Arrange(theirs);
        string[] here = Arrange(own);
        return ofSsh.Length > 0 && here.SequenceEqual(ofSsh)
            ? null
            : $"{line}: ssh has\n{string.Join(' ', ofSsh)}\nand this side\n{string.Join(' ', here)}";

        string[] Arrange(IEnumerable<string> all) => [.. all.Take(ordered), .. all.Skip(ordered).Order(StringComparer.Ordinal)];

        bool IsHere(string one) =>
            isMac
                ? SshAlgorithmNames.TryParse(one, out SshMacAlgorithm _)
                : SshAlgorithmNames.TryParse(one, out SshKeyExchangeAlgorithm _);

        bool IsOld(string one) =>
            isMac
                ? SshAlgorithmNames.TryParse(one, out SshMacAlgorithm mac) && SshAlgorithms.IsLegacy(mac)
                : SshAlgorithmNames.TryParse(one, out SshKeyExchangeAlgorithm exchange) && SshAlgorithms.IsLegacy(exchange);
    }

    // The list that ssh prints for the option of the line, and all lists of this side.
    private async Task<(string Printed, SshAlgorithms Own)> ReadBothAsync(OpenSshClient client, string line, string name)
    {
        string path = _folder.Write(line + "\n", name);
        LimitedProgramResult read = await client.Program.RunAsync(
            [],
            ["-G", "-F", client.HasUnixPaths ? ToUnix(path) : path, "web"]
        );
        Assert.True(read.ExitCode == 0, read.Text);
        string option = line.Split(' ')[0].ToLowerInvariant();
        var resolver = new SshHostResolver(new SshConfiguration(path) { Machine = client.Machine });
        return (
            ReadLines(read).Single(one => one.Key == option).Value,
            (await resolver.ResolveAsync("web", Token)).Options.Algorithms
        );
    }

    private async Task<string?> CompareAlgorithmsAsync(OpenSshClient client, string line, string name)
    {
        (string printed, SshAlgorithms algorithms) = await ReadBothAsync(client, line, name);
        string[] theirs =
        [
            .. printed
                .Split(',')
                .Where(static one => SshSignatureAlgorithms.TryParse(one, out _, out _))
                .Order(StringComparer.Ordinal),
        ];

        (IReadOnlyList<SshSignatureAlgorithm> keys, IReadOnlyList<SshSignatureAlgorithm> certificates) = line.Split(' ')[0] switch
        {
            "HostKeyAlgorithms" => (algorithms.HostKeys, algorithms.HostCertificatesInEffect),
            "PubkeyAcceptedAlgorithms" => (algorithms.UserKeys, algorithms.UserCertificatesInEffect),
            _ => (algorithms.AuthoritySignatures!, []),
        };
        string[] own =
        [
            .. keys.Select(SshSignatureAlgorithms.NameOf)
                .Concat(certificates.Select(SshSignatureAlgorithms.CertificateNameOf))
                .Order(StringComparer.Ordinal),
        ];
        return theirs.Length > 0 && own.SequenceEqual(theirs)
            ? null
            : $"{line}: ssh has\n{string.Join(' ', theirs)}\nand this side\n{string.Join(' ', own)}";
    }

    // Which ssh it is, and what it takes the user, his home directory, this machine and the user id for.
    private async Task<OpenSshClient> StartAsync()
    {
        LimitedProgram ssh = LimitedProgram.Require("ssh");

        // Each ssh of Windows takes this form of the path, Git's as well.
        string path = _folder.Write("RemoteCommand %d|%u|%l|%i\n", "probe").Replace('\\', '/');
        Task<LimitedProgramResult> probe = ssh.RunAsync([], ["-G", "-F", path, "web"]);
        string about = (await ssh.RunAsync([], ["-V"])).Text;
        output.WriteLine(about.Trim());
        string name = about.Split(',', ' ')[0];
        int start = name.AsSpan().IndexOfAnyInRange('0', '9');
        Assert.True(start > 0, about);
        string[] numbers = string.Concat(name[start..].TakeWhile(static c => c == '.' || char.IsAsciiDigit(c))).Split('.');
        (int Major, int Minor) version = (
            int.Parse(numbers[0], CultureInfo.InvariantCulture),
            int.Parse(numbers[1], CultureInfo.InvariantCulture)
        );

        // Git's ssh for Windows has the paths of Unix.
        bool isWindows = name.Contains("Windows", StringComparison.Ordinal);
        bool hasUnixPaths = OperatingSystem.IsWindows() && !isWindows;
        LimitedProgramResult read = await probe;
        Assert.True(read.ExitCode == 0, read.Text);
        string[] values = ReadLines(read).Single(static line => line.Key == "remotecommand").Value.Split('|');
        Assert.Equal(4, values.Length);
        ConfigurationMachine machine = ConfigurationMachine.Current with
        {
            Home = values[0],
            LocalUser = values[1],
            LocalHost = values[2],
            UserId = values[3],
            SoftwareVersion = name,
            Variable = static asked => asked == Variable ? VariableValue : null,
        };
        return new OpenSshClient(ssh, version, machine, !isWindows, hasUnixPaths);
    }

    // What the two sides make of a file, or null when it is the same.
    private async Task<string?> CompareAsync(OpenSshClient client, OpenSshFile file)
    {
        if (client.Version.CompareTo(file.Version) < 0 || (file.NeedsInterfaces && !client.KnowsInterfaces))
        {
            output.WriteLine($"Left out, because this ssh does not know all that is in it: {file.Name}");
            return null;
        }

        string own = Write(file, "own", static path => path);
        string theirs = Write(file, "theirs", path => client.HasUnixPaths ? ToUnix(path) : path);
        string[] arguments =
        [
            "-G",
            "-F",
            client.HasUnixPaths ? ToUnix(theirs) : theirs,
            .. file.UserName is { } user ? (string[])["-l", user] : [],
            .. file.Port is { } port ? (string[])["-p", port.ToString(CultureInfo.InvariantCulture)] : [],
            .. file.Tag is { } tag ? (string[])["-P", tag] : [],
            file.Host,
            .. file.Command.Split(' ', StringSplitOptions.RemoveEmptyEntries),
        ];
        LimitedProgramResult read = await client.Program.RunAsync([], arguments, (Variable, VariableValue));
        if ((read.ExitCode != 0) != file.IsRefused)
        {
            return $"{file.Name}: ssh ends with {read.ExitCode.ToString(CultureInfo.InvariantCulture)}\n{read.Text}";
        }

        SshHostConfiguration? configuration = null;
        string? failure = null;
        try
        {
            configuration = await new SshConfiguration(own) { Machine = client.Machine }.EvaluateAsync(
                new SshConfigurationQuery(file.Host)
                {
                    UserName = file.UserName,
                    Port = file.Port,
                    Tag = file.Tag,
                    Command = file.Command,
                },
                Token
            );
        }
        catch (SshConfigurationException error)
        {
            failure = error.Message;
        }

        if (configuration is null)
        {
            Interlocked.Increment(ref _refused);
            return file.IsRefused ? null : $"{file.Name}: {failure}";
        }

        if (file.IsRefused)
        {
            return $"{file.Name}: ssh refuses it alone\n{read.Text}";
        }

        Interlocked.Increment(ref _compared);
        SortedSet<string> ownLines = Describe(configuration, file.Tag);
        SortedSet<string> theirLines = Describe(read, ownLines);
        return ownLines.SetEquals(theirLines)
            ? null
            : $"{file.Name}: ssh reads\n{string.Join('\n', theirLines)}\nand this side\n{string.Join('\n', ownLines)}";
    }

    // Writes a file and those it includes, with the paths in the form that its reader knows.
    private string Write(OpenSshFile file, string side, Func<string, string> show)
    {
        string folder = _folder.PathOf(side, file.Name);
        foreach ((string name, string content) in file.Included)
        {
            _folder.Write(content + "\n", side, file.Name, name);
        }

        return _folder.Write(
            file.Content.Replace("{folder}", show(folder), StringComparison.Ordinal) + "\n",
            side,
            file.Name,
            "config"
        );
    }

    // `C:\a` as `/c/a`.
    private static string ToUnix(string path) => $"/{char.ToLowerInvariant(path[0])}{path[2..].Replace('\\', '/')}";

    // What is in effect, applied or not, in the words that ssh prints it in. The tag of the query is in no line of a file.
    private static SortedSet<string> Describe(SshHostConfiguration configuration, string? asked)
    {
        SortedSet<string> lines = new(StringComparer.Ordinal)
        {
            $"hostname {configuration.HostName}",
            $"user {configuration.UserName}",
            string.Create(CultureInfo.InvariantCulture, $"port {configuration.Port}"),
        };
        foreach (
            SshDirective one in configuration.Directives.Concat(configuration.NotApplied.Select(static left => left.Directive))
        )
        {
            string name = one.Keyword.ToLowerInvariant();
            if (!Compared.Contains(name))
            {
                continue;
            }

            IEnumerable<string> values = name switch
            {
                "sendenv" or "setenv" => one.Arguments,
                "hostkeyalias" => one.Arguments.Select(static argument => argument.ToLowerInvariant()),
                "localforward" or "remoteforward" or "dynamicforward" => [string.Join(' ', one.Arguments.Select(ShowEnd))],
                _ => [string.Join(' ', one.Arguments)],
            };
            lines.UnionWith(values.Where(static value => value != "none").Select(value => $"{name} {value}"));
        }

        if (asked is not null)
        {
            lines.Add($"tag {asked}");
        }

        return lines;
    }

    private static SortedSet<string> Describe(LimitedProgramResult read, SortedSet<string> own)
    {
        SortedSet<string> lines = new(StringComparer.Ordinal);
        foreach ((string key, string value) in ReadLines(read))
        {
            bool isCompared =
                key is "hostname" or "user" or "port"
                || (Compared.Contains(key) && value != "none")
                    && (!Defaulted.Contains(key) || own.Any(line => line.StartsWith($"{key} ", StringComparison.Ordinal)));
            if (isCompared)
            {
                lines.Add($"{key} {value}");
            }
        }

        return lines;
    }

    private static IEnumerable<(string Key, string Value)> ReadLines(LimitedProgramResult read) =>
        Encoding
            .UTF8.GetString(read.Output)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(static line => line.TrimEnd('\r').Split(' ', 2))
            .Select(static parts => (parts[0], parts.Length > 1 ? parts[1] : ""));

    private static string ShowEnd(string argument)
    {
        Assert.True(ConfigurationValues.TryReadForwardEnd(argument, out string? host, out int port, out string? path), argument);
        string number = port.ToString(CultureInfo.InvariantCulture);
        return path ?? (host is null ? number : $"[{host}]:{number}");
    }

    // Version: the first OpenSSH that knows all that is in the file. `{folder}` in the content is the folder of the files.
    private sealed record OpenSshFile(string Name, (int Major, int Minor) Version, string Content)
    {
        public string Host { get; init; } = "web";

        public string? UserName { get; init; }

        public int? Port { get; init; }

        public string? Tag { get; init; }

        public string Command { get; init; } = "";

        // Whether it asks for the addresses of the machine, which the ssh of Windows does not know.
        public bool NeedsInterfaces { get; init; }

        public bool IsRefused { get; init; }

        public (string Name, string Content)[] Included { get; init; } = [];
    }

    private sealed record OpenSshClient(
        LimitedProgram Program,
        (int Major, int Minor) Version,
        ConfigurationMachine Machine,
        bool KnowsInterfaces,
        bool HasUnixPaths
    );
}
