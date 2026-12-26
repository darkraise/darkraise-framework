using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Benchmarks;

// What the benchmark's server is to the managed side of a remote row: the connection file of openssh_bench.py, and behind its port
// a scripted server for each connection, in this process, that knows the commands of the rows. The one thing that is not in
// memory is the socket, because a row reaches its server by the file's host and port and by nothing else.
internal sealed partial class RemoteRowServer : IAsyncDisposable
{
    // More than a rekey row's turn, and no whole number of blocks.
    public const int PayloadLength = (1024 * 1024) + 4_321;

    private static readonly byte[] Payload = MakePayload();

    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-bench-rows-").FullName;
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _ending = new();
    private readonly ConcurrentBag<Task> _connections = [];
    private readonly string _payloadPath;
    private readonly Task _accepting;

    public RemoteRowServer()
    {
        _payloadPath = Path.Combine(_folder, "payload");
        ConnectionFile = Path.Combine(_folder, "ssh-connection.json");
        _listener.Start();
        int port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        string knownHosts = Path.Combine(_folder, "known_hosts");
        string keyFile = Path.Combine(_folder, "user_key");
        File.WriteAllBytes(_payloadPath, Payload);
        File.WriteAllText(keyFile, PeerKeys.Ed25519UserFile);
        File.WriteAllText(
            knownHosts,
            string.Create(CultureInfo.InvariantCulture, $"[127.0.0.1]:{port} {PeerKeys.Ed25519Host.PublicKey}\n")
        );
        File.WriteAllText(
            ConnectionFile,
            JsonSerializer.Serialize(
                new Dictionary<string, object>
                {
                    ["host"] = "127.0.0.1",
                    ["port"] = port,
                    ["user"] = "user",
                    ["keyFile"] = keyFile,
                    ["knownHosts"] = knownHosts,
                    ["payload"] = _payloadPath,
                    ["payloadSha256"] = Convert.ToHexStringLower(SHA256.HashData(Payload)),
                    ["scratch"] = _folder,
                }
            )
        );
        _accepting = AcceptAsync();
    }

    public string ConnectionFile { get; }

    // What is wrong with whatever this server sends of the payload, or with what a terminal echoes.
    public RowFault Fault { get; init; }

    public int Connections => _connections.Count;

    // The names of what the rows have left in the folder that they write to.
    public IReadOnlyList<string> Left => [.. Directory.GetFiles(_folder, "managed-*")];

    public static string DigestOf(int length, int times = 1)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int i = 0; i < times; i++)
        {
            hash.AppendData(Payload, 0, length);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset())[..16];
    }

    public async ValueTask DisposeAsync()
    {
        await _ending.CancelAsync();
        _listener.Stop();
        await _accepting;
        await Task.WhenAll(_connections).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _ending.Dispose();
        _listener.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private static byte[] MakePayload()
    {
        byte[] payload = new byte[PayloadLength];
        new Random(11).NextBytes(payload);
        return payload;
    }

    [GeneratedRegex("head -c ([0-9]+)", RegexOptions.CultureInvariant)]
    private static partial Regex Head { get; }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                Socket socket = await _listener.AcceptSocketAsync(_ending.Token);
                socket.NoDelay = true;
                _connections.Add(ServeAsync(socket));
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // The end of the test.
        }
    }

    private async Task ServeAsync(Socket socket)
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Program = RunAsync });
        await peer.ServeAsync(new NetworkStream(socket, ownsSocket: true), _ending.Token);
    }

    private Task RunAsync(PeerSession session) =>
        session switch
        {
            { Start: "subsystem", Argument: "sftp" } => ServeFilesAsync(session),
            { Start: "exec", Argument: "true" } => session.ExitAsync(0),
            { Start: "exec" } when session.Argument.StartsWith("stty -icanon; echo ready; ", StringComparison.Ordinal) =>
                EchoAsync(session),
            { Start: "exec" } when session.Argument.StartsWith("while read -r _; do ", StringComparison.Ordinal) =>
                AnswerLinesAsync(session),
            { Start: "exec" } when session.Argument.StartsWith("head -c ", StringComparison.Ordinal) => SendAsync(session),
            _ => throw new InvalidOperationException("No row runs " + session.Start + " " + session.Argument),
        };

    private static int LengthOf(PeerSession session) =>
        int.Parse(Head.Match(session.Argument).Groups[1].ValueSpan, CultureInfo.InvariantCulture);

    private Task ExitAsync(PeerSession session) => session.ExitAsync(Fault == RowFault.BadStatus ? 3u : 0u);

    private byte[] Spoiled(int length)
    {
        byte[] content = Payload[..(Fault == RowFault.ShortOutput ? length - 1 : length)];
        if (Fault == RowFault.WrongByte)
        {
            content[length / 2] ^= 1;
        }

        return content;
    }

    private async Task SendAsync(PeerSession session)
    {
        await session.Output.WriteAsync(Spoiled(LengthOf(session)));
        await ExitAsync(session);
    }

    // A line each, however they come.
    private async Task AnswerLinesAsync(PeerSession session)
    {
        byte[] content = Spoiled(LengthOf(session));
        byte[] line = new byte[1];
        while (await session.Input.ReadAsync(line) > 0)
        {
            await session.Output.WriteAsync(content);
        }

        await ExitAsync(session);
    }

    private async Task EchoAsync(PeerSession session)
    {
        Assert.NotNull(session.Size);
        int length = LengthOf(session);
        await session.Output.WriteAsync("ready\r\n"u8.ToArray());
        byte[] key = new byte[1];
        for (int i = 0; i < length && await session.Input.ReadAsync(key) > 0; i++)
        {
            if (Fault == RowFault.ShortOutput && i == length - 1)
            {
                break;
            }

            key[0] ^= (byte)(Fault == RowFault.WrongByte && i == length - 1 ? 1 : 0);
            await session.Output.WriteAsync(key);
        }

        await ExitAsync(session);
    }

    // The files of the SFTP rows. The server of the benchmark is on this machine, so the row finds on the disk what it has
    // uploaded: here a file gets there with the rename that puts it in its place, before the client hears of that.
    private Task ServeFilesAsync(PeerSession session)
    {
        var files = new SftpPeerFiles();
        files.AddFile(_payloadPath, Spoiled(Payload.Length));
        return SftpServerPeer.ServeAsync(
            session,
            files,
            new SftpServerPeerOptions
            {
                Script = request =>
                {
                    if (request.Type is SftpMessageType.Read or SftpMessageType.Write && Fault == RowFault.BadStatus)
                    {
                        return new SftpPeerAnswer(SftpPeerMessages.Status(request.Id, SftpError.Failure));
                    }

                    if (request.NewPath is not { } path)
                    {
                        return null;
                    }

                    byte[] answer = request.Serve();
                    byte[] content = files.Read(path);
                    if (Fault == RowFault.ShortOutput)
                    {
                        content = content[..^1];
                    }
                    else if (Fault == RowFault.WrongByte)
                    {
                        content[0] ^= 1;
                    }

                    File.WriteAllBytes(Path.Combine(_folder, Path.GetFileName(path)), content);
                    return new SftpPeerAnswer(answer);
                },
            }
        );
    }
}

internal enum RowFault
{
    None,
    WrongByte,
    ShortOutput,
    BadStatus,
}
