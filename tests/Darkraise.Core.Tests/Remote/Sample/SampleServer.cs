using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Sample;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sample;

// What darkraise-remote-sample needs of a server: a port of this machine with a scripted server for each connection, which all share
// one tree of files, a shell that knows the commands of the scenarios, itself once more behind a tunnel, and an agent with the key.
internal sealed class SampleServer : IAsyncDisposable
{
    // Where the server reaches itself. Nothing listens there but behind a tunnel.
    private static readonly RemoteEndpoint Inner = new("127.0.0.1", 22);

    // The key files of all tests, by what is in them. A virus scanner may hold the first look at a new private key for ten seconds,
    // which is all that a scenario has. So each is written once in a run, and read once before a scenario opens it.
    private static readonly ConcurrentDictionary<string, Lazy<string>> KeyFiles = new();
    private static readonly Lazy<string> KeyFolder = new(MakeKeyFolder);

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-sample-server-").FullName;
    private readonly ConcurrentQueue<SshServerPeer> _peers = new();
    private readonly ConcurrentQueue<string> _seen = new();
    private readonly List<Task> _serving = [];
    private readonly Task _accepting;

    public SampleServer()
    {
        Files.AddDirectory("/tmp", (UnixFileMode)0x3FF);
        _listener.Start();
        _accepting = AcceptAsync();
    }

    public SftpPeerFiles Files { get; } = new();

    public IReadOnlyList<string> Methods { get; init; } = ["publickey", "password", "keyboard-interactive"];

    // An old device: it has nothing that a client of today takes, and a login by RSA key with SHA-1 alone.
    public bool IsOld { get; init; }

    // Null: the one of the server's age.
    public SshPrivateKey? HostKey { get; init; }

    // The key that opens the account. Null: the one of the server's age.
    public SshPrivateKey? User { get; init; }

    // The keys that open it in the place of that one, where a test has no private key for the server's files.
    public IReadOnlyList<SshPublicKey>? UserKeys { get; init; }

    // Behind so many refused passwords it names the method no more. Null names it for ever.
    public int? PasswordTries { get; init; }

    // The algorithms that a login may use. Null: those of the server's age.
    public IReadOnlyList<string>? LoginAlgorithms { get; init; }

    public IReadOnlyList<string>? Ciphers { get; init; }

    public string? Banner { get; init; }

    // Whether it lets the user in with the key of the key file.
    public bool KnowsUser { get; init; } = true;

    // What the key file and the known_hosts file of the scenarios have in place of the right thing.
    public string? KeyFile { get; init; }

    public string? KnownHosts { get; init; }

    public string? Code { get; init; }

    // Runs in place of the server's own program where it returns true.
    public Func<PeerSession, Task<bool>>? Program { get; init; }

    public Func<string, bool>? Refuses { get; init; }

    // Whether the connection of this number, from 1 on, is served. Any other one is closed at once.
    public Func<int, bool>? Serves { get; init; }

    public Func<ReadOnlyMemory<byte>, IReadOnlyList<ReadOnlyMemory<byte>>>? Outgoing { get; init; }

    // Sees each request of SFTP, as SftpServerPeerOptions.Script does.
    public Func<SftpPeerRequest, SftpPeerAnswer?>? Script { get; init; }

    // Gets the number of the connection, from 1 on, before anything is said on it.
    public Action<int>? Accepted { get; init; }

    // The paths that the server was asked to make a directory at.
    public IEnumerable<string> Seen => _seen;

    // How many servers were spoken to, one behind a tunnel included.
    public int Servers => _peers.Count;

    // How often the user's key was refused.
    public int RefusedKeys => _peers.Sum(static peer => peer.RefusedAlgorithms.Count);

    public RemoteEndpoint Endpoint => new("127.0.0.1", ((IPEndPoint)_listener.LocalEndpoint).Port);

    private SshPrivateKey UserKey => User ?? (IsOld ? PeerKeys.RsaUser : PeerKeys.Ed25519User);

    public SshPrivateKey ShownKey => HostKey ?? (IsOld ? PeerKeys.Rsa1024Host : PeerKeys.Ed25519Host);

    // The scenarios with a key file and a known_hosts file of the test's own. An empty KeyFile is one that is not there.
    public async Task<Scenarios> ScenariosAsync(
        string? password = "password",
        SshAgentConnector? agent = null,
        bool isLegacy = false
    )
    {
        RemoteEndpoint endpoint = Endpoint;
        string knownHosts = PathOf("known_hosts");
        string key = KeyFile ?? (IsOld ? PeerKeys.RsaUserFile : PeerKeys.Ed25519UserFile);
        string keyFile = key.Length == 0 ? PathOf("key") : KeyFileOf(key);

        if (KnownHosts is { } known)
        {
            await File.WriteAllTextAsync(knownHosts, known.Replace("HOST", $"[127.0.0.1]:{endpoint.Port}"), _stop.Token);
        }
        else
        {
            await new KnownHostsFile(knownHosts).AddAsync(endpoint, ShownKey.PublicKey, hashHost: false, _stop.Token);
        }

        return new Scenarios(new SampleArguments(endpoint, "user", keyFile, knownHosts, Inner, isLegacy), password)
        {
            Agent = agent ?? new ScriptedAgent(UserKey),
        };
    }

    // The command line of a connect, with an ssh_config and a known_hosts file of the test's own. The host `web` is the server. The
    // known_hosts file has its key under the port of the server and under 22, where it is behind itself.
    public async Task<string[]> CommandLineAsync(string configuration = "", string host = "web")
    {
        string knownHosts = PathOf("known_hosts");
        if (!File.Exists(knownHosts))
        {
            string shown = ShownKey.PublicKey.ToString();
            string content = KnownHosts ?? $"HOST {shown}\n127.0.0.1 {shown}\n";
            await File.WriteAllTextAsync(knownHosts, content.Replace("HOST", $"[127.0.0.1]:{Endpoint.Port}"), _stop.Token);
        }

        // The user's agent and keys are ruled out by name, for the files would else take them.
        string key = KeyFileOf(KeyFile ?? (IsOld ? PeerKeys.RsaUserFile : PeerKeys.Ed25519UserFile));
        string config = PathOf("config");
        string rest = $"""
            Host web
              HostName 127.0.0.1
              Port {Endpoint.Port}
            Host *
              User user
              IdentityAgent none
              IdentityFile "{key.Replace('\\', '/')}"
              UserKnownHostsFile "{knownHosts.Replace('\\', '/')}"
              GlobalKnownHostsFile none
            """;
        await File.WriteAllTextAsync(config, configuration + rest, _stop.Token);
        return ["connect", host, "--config", config, "--known-hosts", knownHosts];
    }

    // A file of this server's test, which goes with the server.
    public string PathOf(string name) => Path.Combine(_folder, name);

    // The file of a private key with this content.
    public static string KeyFileOf(string content) =>
        KeyFiles.GetOrAdd(content, static content => new Lazy<string>(() => WriteKeyFile(content))).Value;

    // Ends every connection without a word.
    public void Cut()
    {
        foreach (SshServerPeer peer in _peers)
        {
            peer.Cut();
        }
    }

    // How many requests to log in have come, by whatever method, once all connections have ended.
    public async Task<int> LoginsAsync()
    {
        int count = 0;
        foreach (SshServerPeer peer in _peers)
        {
            while (await NextAsync(peer, SshMessage.UserAuthRequest) is not null)
            {
                count++;
            }
        }

        return count;
    }

    // Every answer that keyboard-interactive has got, once all connections have ended.
    public async Task<IReadOnlyList<string>> AnswersAsync()
    {
        List<string> answers = [];
        foreach (SshServerPeer peer in _peers)
        {
            while (await NextAsync(peer, SshMessage.UserAuthInfoResponse) is { } payload)
            {
                answers.AddRange(Read(payload));
            }
        }

        return answers;

        static IEnumerable<string> Read(byte[] payload)
        {
            var reader = new WireReader(payload, "the answers");
            _ = reader.ReadByte();
            string[] answers = new string[reader.ReadUInt32()];
            for (int i = 0; i < answers.Length; i++)
            {
                answers[i] = reader.ReadText();
            }

            return answers;
        }
    }

    private static string MakeKeyFolder()
    {
        string folder = Directory.CreateTempSubdirectory("darkraise-sample-keys-").FullName;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Directory.Delete(folder, recursive: true);
        return folder;
    }

    private static string WriteKeyFile(string content)
    {
        string file = Path.Combine(KeyFolder.Value, Guid.NewGuid().ToString("N") + ".key");
        File.WriteAllText(file, content);
        _ = File.ReadAllBytes(file);
        return file;
    }

    // Throws what went wrong at a server: a client that broke the protocol, or a command that it does not know.
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try
        {
            // Once nothing is accepted any more, the list of the servers is whole.
            await EndOfAsync(_accepting);
            await EndOfAsync(Task.WhenAll(_serving));
        }
        finally
        {
            _listener.Stop();
            _stop.Dispose();
            Directory.Delete(_folder, recursive: true);
        }

        static async Task EndOfAsync(Task task)
        {
            try
            {
                await task;
            }
            catch (OperationCanceledException) { }
        }
    }

    // The next message of this number that the client has sent, or null when the connection has ended without another one.
    private async Task<byte[]?> NextAsync(SshServerPeer peer, byte number)
    {
        try
        {
            return await peer.ReceivedAsync(number, _stop.Token);
        }
        catch (EndOfStreamException)
        {
            return null;
        }
    }

    private async Task AcceptAsync()
    {
        for (int count = 1; ; count++)
        {
            Socket socket = await _listener.AcceptSocketAsync(_stop.Token);
            Accepted?.Invoke(count);
            if (Serves?.Invoke(count) == false)
            {
                socket.Dispose();
                continue;
            }

            _serving.Add(ServeAsync(new NetworkStream(socket, ownsSocket: true)));
        }
    }

    private async Task ServeAsync(Stream stream)
    {
        await using (stream)
        {
            var peer = new SshServerPeer(
                new SshServerPeerOptions
                {
                    HostKeys = [ShownKey],
                    KeyExchanges = IsOld ? ["diffie-hellman-group14-sha1"] : null,
                    HostKeyAlgorithms = IsOld ? ["ssh-rsa"] : null,
                    Ciphers = Ciphers ?? (IsOld ? ["aes128-ctr"] : null),
                    Macs = IsOld ? ["hmac-sha1"] : null,
                    LoginAlgorithms = LoginAlgorithms ?? (IsOld ? ["ssh-rsa"] : null),
                    Banner = Banner,
                    UserKeys = UserKeys ?? (KnowsUser ? [UserKey.PublicKey] : []),
                    Refuses = Refuses,
                    PasswordTries = PasswordTries,
                    Methods = Methods,
                    Code = Code,
                    Outgoing = Outgoing,
                    Program = RunAsync,
                }
            );
            _peers.Enqueue(peer);
            try
            {
                await peer.ServeAsync(stream, _stop.Token);
            }
            catch (SshAlgorithmException) when (IsOld || Ciphers is not null)
            {
                // A client of today, which a test wants to see fail.
            }
        }
    }

    private async Task RunAsync(PeerSession session)
    {
        if (Program is { } program && await program(session))
        {
            return;
        }

        switch (session.Start, session.Argument)
        {
            case (null, _):
                Assert.Equal(Inner, session.Target);
                await ServeAsync(new PeerTunnel(session));
                break;
            case ("subsystem", "sftp"):
                await SftpServerPeer.ServeAsync(session, Files, new SftpServerPeerOptions { Script = Answer });
                break;
            case ("exec", "id -un"):
                await session.Output.WriteAsync("user\n"u8.ToArray());
                await session.ExitAsync(0);
                break;
            case ("exec", "echo out; echo err >&2; exit 7"):
                await session.Output.WriteAsync("out\n"u8.ToArray());
                await session.Error.WriteAsync("err\n"u8.ToArray());
                await session.ExitAsync(7);
                break;
            case ("exec", "cat"):
                await session.Input.CopyToAsync(session.Output);
                await session.ExitAsync(0);
                break;
            case ("shell", _):
                await RunShellAsync(session);
                break;
            default:
                throw new InvalidOperationException($"The scripted server has no {session.Start} '{session.Argument}'.");
        }
    }

    private SftpPeerAnswer? Answer(SftpPeerRequest request)
    {
        if (request is { Type: SftpMessageType.MkDir, Path: { } path })
        {
            _seen.Enqueue(path);
        }

        return Script?.Invoke(request);
    }

    // One line: what `stty size` prints, and the status that the line asks for.
    private static async Task RunShellAsync(PeerSession session)
    {
        using var input = new StreamReader(session.Input);
        string? line = await input.ReadLineAsync();
        Assert.Equal("printf 'size=%s\\n' \"$(stty size)\"; exit 3", line);
        TerminalSize size = Assert.NotNull(session.Size);
        await session.Output.WriteAsync(Encoding.ASCII.GetBytes($"size={size.Rows} {size.Columns}\r\n"));
        await session.ExitAsync(3);
    }
}
