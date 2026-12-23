using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Peers;

// The scripted server is a correct one because OpenSSH's own client says so, over a loopback socket. It logs in with
// every algorithm and method of the module that this client knows, checks the host key against a known_hosts file, sends its
// input to a command and gets the same back. A name that it does not know is written to the test's output and left out.
// The client sees nothing of the user who runs the tests: no configuration, no known_hosts, no key and no agent.
public sealed class OpenSshClientTests : IDisposable
{
    // How long a server may go on behind the end of its client, which a socket reports at once. The client itself, and its wait
    // for a turn, are LimitedProgram's to limit.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dr-ssh-");
    private readonly ITestOutputHelper _output;
    private LimitedProgram? _ssh;

    public OpenSshClientTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact(Timeout = 120_000)]
    public async Task It_exchanges_keys_with_every_method()
    {
        string[] names = await KnownAsync(
            "kex",
            SshAlgorithms.Modern.KeyExchanges.Select(static item => SshAlgorithms.NameOf(item))
        );
        await CheckAsync(
            names.Select(static name => new Row(name, With(keyExchanges: [name]), [.. Quiet, "-o", $"KexAlgorithms={name}"]))
        );
    }

    [Fact(Timeout = 120_000)]
    public async Task It_talks_under_every_cipher()
    {
        string[] names = await KnownAsync(
            "cipher",
            SshAlgorithms.Modern.Ciphers.Select(static item => SshAlgorithms.NameOf(item))
        );
        await CheckAsync(names.Select(static name => new Row(name, With(ciphers: [name]), [.. Quiet, "-o", $"Ciphers={name}"])));
    }

    // Counter mode is what a MAC goes with.
    [Fact(Timeout = 120_000)]
    public async Task It_talks_under_every_mac()
    {
        string[] names = await KnownAsync("mac", SshAlgorithms.Modern.Macs.Select(static item => SshAlgorithms.NameOf(item)));
        await CheckAsync(
            names.Select(static name => new Row(
                name,
                With(ciphers: ["aes256-ctr"], macs: [name]),
                [.. Quiet, "-o", "Ciphers=aes256-ctr", "-o", $"MACs={name}"]
            ))
        );
    }

    // StrictHostKeyChecking lets it connect only to the key that known_hosts has.
    [Fact(Timeout = 120_000)]
    public async Task It_accepts_a_host_key_of_every_type()
    {
        RequireSsh();
        SshPrivateKey[] keys =
        [
            PeerKeys.Ed25519Host,
            PeerKeys.EcdsaP256Host,
            PeerKeys.EcdsaP384Host,
            PeerKeys.EcdsaP521Host,
            PeerKeys.RsaHost,
        ];
        await CheckAsync(
            from key in keys
            from algorithm in key.PublicKey.SignatureAlgorithms
            let name = SshAlgorithms.NameOf(algorithm)
            select new Row(
                name,
                new SshServerPeerOptions { Methods = ["none"], HostKeys = [key] },
                [.. Quiet, "-o", $"HostKeyAlgorithms={name}"]
            )
        );
    }

    // An RSA key is offered only to a server that has announced one of its algorithms.
    [Fact(Timeout = 120_000)]
    public async Task It_logs_in_with_every_method()
    {
        RequireSsh();
        string ed25519 = WriteKey("ed25519", PeerKeys.Ed25519UserFile);
        string rsa = WriteKey("rsa", PeerKeys.RsaUserFile);
        await CheckAsync([
            new("ssh-ed25519", new() { Methods = ["publickey"] }, Method("publickey", "-i", ed25519)),
            new(
                "rsa-sha2-512",
                new()
                {
                    Methods = ["publickey"],
                    UserKeys = [PeerKeys.RsaUser.PublicKey],
                    SignatureAlgorithms = ["rsa-sha2-512"],
                },
                Method("publickey", "-i", rsa)
            ),
            new(
                "rsa-sha2-256",
                new()
                {
                    Methods = ["publickey"],
                    UserKeys = [PeerKeys.RsaUser.PublicKey],
                    SignatureAlgorithms = ["rsa-sha2-256"],
                },
                Method("publickey", "-i", rsa)
            ),
            new("password", new() { Methods = ["password"] }, Method("password", "-o", "IdentityFile=none")),
            new(
                "keyboard-interactive",
                new() { Methods = ["keyboard-interactive"], Banner = "A word before.\n" },
                Method("keyboard-interactive", "-o", "IdentityFile=none")
            ),
            new(
                "all three",
                new() { RequiresAllMethods = true, SignatureAlgorithms = ["ssh-ed25519"] },
                Method("publickey,password,keyboard-interactive", "-i", ed25519)
            ),
        ]);
    }

    // In the middle of a transfer both ways: once the server begins the exchanges, once the client, which counts what it sends.
    // Behind its own NEWKEYS the server may send all that the client's window of 2 MiB takes before the client's NEWKEYS comes,
    // and it begins no further exchange until then. Only more data than that make a third exchange certain.
    [Fact(Timeout = 120_000)]
    public async Task It_exchanges_keys_again_while_data_passes()
    {
        const int MiB = 1024 * 1024;
        RequireSsh();
        await CheckAsync([
            new("the server begins", new() { Methods = ["none"], RekeyAfterPackets = 10 }, Quiet)
            {
                Data = RandomNumberGenerator.GetBytes(3 * MiB),
                Exchanges = 3,
            },
            new("the client begins", new() { Methods = ["none"] }, [.. Quiet, "-o", "RekeyLimit=300K"])
            {
                Data = RandomNumberGenerator.GetBytes(MiB),
                Exchanges = 3,
            },
        ]);
    }

    // The options of a connection that asks its user for nothing.
    private static string[] Quiet => ["-o", "BatchMode=yes", "-o", "IdentityFile=none"];

    private static SshServerPeerOptions With(string[]? keyExchanges = null, string[]? ciphers = null, string[]? macs = null) =>
        new()
        {
            Methods = ["none"],
            KeyExchanges = keyExchanges,
            Ciphers = ciphers,
            Macs = macs,
        };

    private static string[] Method(string names, params string[] options) =>
        ["-o", $"PreferredAuthentications={names}", "-o", "NumberOfPasswordPrompts=1", .. options];

    // The peer runs on the thread pool of all the tests. On a machine with few processors it can be many seconds until it has a
    // thread and says its first word, and ConnectTimeout counts those too.
    private void RequireSsh() => _ssh ??= LimitedProgram.Require("ssh", TimeSpan.FromSeconds(40));

    // Those of the names that `ssh -Q` lists too.
    private async Task<string[]> KnownAsync(string kind, IEnumerable<string> names)
    {
        RequireSsh();
        LimitedProgramResult listed = await _ssh!.RunAsync([], ["-Q", kind]);
        Assert.True(listed.ExitCode == 0, listed.Text);
        string[] known = Encoding.ASCII.GetString(listed.Output).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string name in names.Except(known))
        {
            _output.WriteLine($"This ssh does not know {name}.");
        }

        string[] common = [.. names.Intersect(known)];
        Assert.NotEmpty(common);
        return common;
    }

    // Every row that fails is reported. The clients wait for each other in LimitedProgram.
    private async Task CheckAsync(IEnumerable<Row> rows)
    {
        string?[] faults = await Task.WhenAll(rows.Select(ConnectAsync));
        string[] wrong = [.. faults.OfType<string>()];
        Assert.True(wrong.Length == 0, string.Join("\n\n", wrong));
    }

    private async Task<string?> ConnectAsync(Row row)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string port = ((IPEndPoint)listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture);
        Task<int> serving = ServeAsync(listener, row.Options, limit.Token);

        string folder = _folder.FullName.Replace('\\', '/');
        string askpass = WriteAskpass($"askpass_{port}");
        await File.WriteAllTextAsync(
            Path.Combine(_folder.FullName, $"known_hosts_{port}"),
            string.Concat(row.Options.HostKeys.Select(key => $"[127.0.0.1]:{port} {key.PublicKey}\n")),
            limit.Token
        );
        string[] arguments =
        [
            "-F",
            "none",
            "-v",
            "-p",
            port,
            "-o",
            $"UserKnownHostsFile=\"{folder}/known_hosts_{port}\"",
            "-o",
            $"GlobalKnownHostsFile=\"{folder}/none\"",
            "-o",
            "StrictHostKeyChecking=yes",
            "-o",
            "UpdateHostKeys=no",
            "-o",
            "IdentitiesOnly=yes",
            "-o",
            "IdentityAgent=none",
            "-o",
            "ConnectTimeout=30",
            .. row.Arguments,
            "user@127.0.0.1",
            "a command",
        ];
        string fault = "";
        string log = "";
        try
        {
            LimitedProgramResult client = await _ssh!.RunAsync(
                row.Data,
                arguments,
                ("SSH_ASKPASS", askpass),
                ("SSH_ASKPASS_REQUIRE", "force")
            );
            log = client.Error;
            if (client.ExitCode != 0 || !client.Output.AsSpan().SequenceEqual(row.Data))
            {
                fault = $"exit code {client.ExitCode} and {client.Output.Length} of {row.Data.Length} bytes back; ";
            }
        }
        catch (TimeoutException)
        {
            fault = "the client did not end; ";
        }

        // The server of a client that failed may be waiting for one that never came.
        limit.CancelAfter(fault.Length > 0 ? TimeSpan.Zero : Limit);

        try
        {
            int exchanges = await serving;
            fault += exchanges < row.Exchanges ? $"{exchanges} key exchanges; " : "";
        }
        catch (Exception e)
        {
            fault += $"the server: {e.GetType().Name}: {e.Message}";
        }

        return fault.Length == 0 ? null : $"{row.Name}: {fault}\n{log}";
    }

    // Serves one client and returns how many key exchanges it made.
    private static async Task<int> ServeAsync(
        TcpListener listener,
        SshServerPeerOptions options,
        CancellationToken cancellationToken
    )
    {
        using Socket socket = await listener.AcceptSocketAsync(cancellationToken);
        await using var peer = new SshServerPeer(options);
        await peer.ServeAsync(new NetworkStream(socket, ownsSocket: true), cancellationToken);
        for (int exchanges = 0; ; exchanges++)
        {
            try
            {
                _ = await peer.ReceivedAsync(SshMessage.NewKeys, cancellationToken);
            }
            catch (EndOfStreamException)
            {
                return exchanges;
            }
        }
    }

    // The program that types the password. The client that comes with Windows runs no shell script, and that of Git no batch
    // file in a folder with a space in its name.
    private string WriteAskpass(string name)
    {
        if (OperatingSystem.IsWindows() && _ssh!.Path.StartsWith(Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase))
        {
            string batch = Path.Combine(_folder.FullName, $"{name}.cmd");
            File.WriteAllText(batch, "@echo password\r\n");
            return batch;
        }

        string script = Path.Combine(_folder.FullName, name);
        File.WriteAllText(script, "#!/bin/sh\necho password\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return script.Replace('\\', '/');
    }

    // A client does not touch a private key that somebody else can read.
    private string WriteKey(string name, string file)
    {
        string path = Path.Combine(_folder.FullName, name);
        File.WriteAllText(path, file);
        if (OperatingSystem.IsWindows())
        {
            KeepToUser(path);
        }
        else
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        return path.Replace('\\', '/');
    }

    [SupportedOSPlatform("windows")]
    private static void KeepToUser(string path)
    {
        using WindowsIdentity user = WindowsIdentity.GetCurrent();
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(user.User!, FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(security);
    }

    // One connection: what the server is, and what the client is told besides.
    private sealed record Row(string Name, SshServerPeerOptions Options, string[] Arguments)
    {
        public byte[] Data { get; init; } = [.. "some input\nand \0 more"u8, 0xff];

        // The first one included.
        public int Exchanges { get; init; } = 1;
    }
}
