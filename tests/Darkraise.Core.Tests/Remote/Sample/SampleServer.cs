using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Sample;
using Darkraise.Remote.Sftp.Protocol;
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

    public string? Code { get; init; }

    public Func<ReadOnlyMemory<byte>, IReadOnlyList<ReadOnlyMemory<byte>>>? Outgoing { get; init; }

    // Sees each request of SFTP, as SftpServerPeerOptions.Script does.
    public Func<SftpPeerRequest, SftpPeerAnswer?>? Script { get; init; }

    // Gets the number of the connection, from 1 on, before anything is said on it.
    public Action<int>? Accepted { get; init; }

    // The paths that the server was asked to make a directory at.
    public IEnumerable<string> Seen => _seen;

    // The scenarios with a key file and a known_hosts file of the test's own.
    public async Task<Scenarios> ScenariosAsync(string? password = "password")
    {
        var endpoint = new RemoteEndpoint("127.0.0.1", ((IPEndPoint)_listener.LocalEndpoint).Port);
        string keyFile = Path.Combine(_folder, "key");
        string knownHosts = Path.Combine(_folder, "known_hosts");
        await File.WriteAllTextAsync(keyFile, PeerKeys.Ed25519UserFile, _stop.Token);
        await new KnownHostsFile(knownHosts).AddAsync(endpoint, PeerKeys.Ed25519Host.PublicKey, hashHost: false, _stop.Token);
        return new Scenarios(new SampleArguments(endpoint, "user", keyFile, knownHosts, Inner), password)
        {
            Agent = new ScriptedAgent(PeerKeys.Ed25519User),
        };
    }

    // Every answer that keyboard-interactive has got, once all connections have ended.
    public async Task<IReadOnlyList<string>> AnswersAsync()
    {
        List<string> answers = [];
        foreach (SshServerPeer peer in _peers)
        {
            while (await NextAsync(peer) is { } payload)
            {
                answers.AddRange(Read(payload));
            }
        }

        return answers;

        async Task<byte[]?> NextAsync(SshServerPeer peer)
        {
            try
            {
                return await peer.ReceivedAsync(SshMessage.UserAuthInfoResponse, _stop.Token);
            }
            catch (EndOfStreamException)
            {
                return null;
            }
        }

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

    private async Task AcceptAsync()
    {
        while (true)
        {
            Socket socket = await _listener.AcceptSocketAsync(_stop.Token);
            Accepted?.Invoke(_serving.Count + 1);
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
                    Methods = Methods,
                    Code = Code,
                    Outgoing = Outgoing,
                    Program = RunAsync,
                }
            );
            _peers.Enqueue(peer);
            await peer.ServeAsync(stream, _stop.Token);
        }
    }

    private async Task RunAsync(PeerSession session)
    {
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
