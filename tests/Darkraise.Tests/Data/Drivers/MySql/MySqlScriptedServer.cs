using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Text;
using Darkraise.Data.Drivers.MySql.Protocol;
using static Darkraise.Tests.Data.Drivers.MySql.MySqlScriptedStream;

namespace Darkraise.Tests.Data.Drivers.MySql;

internal sealed record MySqlScriptedServerOptions
{
    // Sets both socket buffers of every accepted connection (and the listener's receive buffer).
    public int? SocketBufferSize { get; init; }
}

// One packet the client sent, as its sequence id and payload.
internal readonly record struct ReceivedPacket(byte SequenceId, byte[] Payload);

// A loopback MySQL server that runs a script for every connection it accepts.
internal sealed class MySqlScriptedServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly Func<MySqlScriptedSession, CancellationToken, Task> _script;
    private readonly MySqlScriptedServerOptions _options;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<MySqlScriptedSession> _sessions = [];
    private readonly List<Task> _scripts = [];
    private readonly Task _accepting;

    private MySqlScriptedServer(Func<MySqlScriptedSession, CancellationToken, Task> script, MySqlScriptedServerOptions options)
    {
        _script = script;
        _options = options;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        if (options.SocketBufferSize is int size)
        {
            _listener.Server.ReceiveBufferSize = size;
        }

        _listener.Start();
        _accepting = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public IReadOnlyList<MySqlScriptedSession> Sessions
    {
        get
        {
            lock (_sessions)
            {
                return [.. _sessions];
            }
        }
    }

    public static Task<MySqlScriptedServer> StartAsync(
        Func<MySqlScriptedSession, CancellationToken, Task> script,
        MySqlScriptedServerOptions? options = null
    ) => Task.FromResult(new MySqlScriptedServer(script, options ?? new MySqlScriptedServerOptions()));

    // Waits for every script started so far; a script's failure is rethrown here.
    public Task WhenScriptsCompleteAsync()
    {
        lock (_sessions)
        {
            return Task.WhenAll(_scripts);
        }
    }

    // Rethrows a script's failure; an ending the disposal or the client's departure causes is not one.
    public async ValueTask DisposeAsync()
    {
        try
        {
            await _stop.CancelAsync();
            _listener.Stop();
            await _accepting;
            foreach (MySqlScriptedSession session in Sessions)
            {
                session.Dispose();
            }

            Task scripts = WhenScriptsCompleteAsync();
            await scripts.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Exception? failure = scripts.Exception?.InnerExceptions.FirstOrDefault(e => !IsStopped(e));
            if (failure is not null)
            {
                ExceptionDispatchInfo.Throw(failure);
            }
        }
        finally
        {
            _stop.Dispose();
        }
    }

    private static bool IsStopped(Exception e) =>
        e is OperationCanceledException or ObjectDisposedException or IOException or SocketException;

    private async Task AcceptAsync()
    {
        while (true)
        {
            Socket socket;
            try
            {
                socket = await _listener.AcceptSocketAsync(_stop.Token);
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }
            // A listener stopped between two accepts refuses the next one as not listening before it looks at the token.
            catch (InvalidOperationException) when (_stop.IsCancellationRequested)
            {
                return;
            }

            if (_options.SocketBufferSize is int size)
            {
                socket.ReceiveBufferSize = size;
                socket.SendBufferSize = size;
            }

            var session = new MySqlScriptedSession(socket);
            lock (_sessions)
            {
                _sessions.Add(session);
                _scripts.Add(Task.Run(() => _script(session, _stop.Token)));
            }
        }
    }
}

// One accepted connection. Sends number their packets on from the last packet read (a command's first packet has
// id 0, so its answer starts at 1); SendHandshakeAsync starts at 0.
internal sealed class MySqlScriptedSession : IDisposable
{
    public const uint RequiredCapabilities =
        CapabilityFlags.Protocol41
        | CapabilityFlags.PluginAuth
        | CapabilityFlags.DeprecateEof
        | CapabilityFlags.SessionTrack
        | CapabilityFlags.SecureConnection;

    public const uint DefaultCapabilities = RequiredCapabilities | CapabilityFlags.Ssl;

    // The text-row values AcceptLoginAsync answers the session setup's SELECT with.
    public static readonly string[] DefaultSetupValues = ["1", "4194304", "0"];

    private const int MaxPacketBytes = 64 * 1024 * 1024;

    private readonly Socket _socket;
    private readonly NetworkStream _stream;
    private readonly List<ReceivedPacket> _received = [];
    private byte _sequence;

    internal MySqlScriptedSession(Socket socket)
    {
        _socket = socket;
        _stream = new NetworkStream(socket, ownsSocket: true);
    }

    public IReadOnlyList<ReceivedPacket> Received
    {
        get
        {
            lock (_received)
            {
                return [.. _received];
            }
        }
    }

    public static byte[] DefaultNonce { get; } = [.. Enumerable.Range(1, 20).Select(i => (byte)(i * 7 + 1))];

    // HandshakeV10: the nonce's first 8 bytes, then its last 12 and a NUL, as MySQL 8 sends them.
    public Task SendHandshakeAsync(
        string version = "8.4.3",
        uint capabilities = DefaultCapabilities,
        string plugin = "caching_sha2_password",
        byte[]? nonce = null,
        CancellationToken cancellationToken = default
    )
    {
        _sequence = 0;
        return SendPacketAsync(HandshakePayload(version, capabilities, plugin, nonce), cancellationToken);
    }

    public static byte[] HandshakePayload(
        string version = "8.4.3",
        uint capabilities = DefaultCapabilities,
        string plugin = "caching_sha2_password",
        byte[]? nonce = null
    )
    {
        nonce ??= DefaultNonce;
        return Join(
            [10],
            Encoding.ASCII.GetBytes(version),
            [0],
            UInt32(77),
            nonce[..8],
            [0],
            UInt16((ushort)capabilities),
            [255],
            UInt16(0x0002),
            UInt16((ushort)(capabilities >> 16)),
            [(byte)(nonce.Length + 1)],
            new byte[10],
            nonce[8..],
            [0],
            Encoding.ASCII.GetBytes(plugin),
            [0]
        );
    }

    // Null when the client closed the connection before the packet began.
    public async Task<byte[]?> ReadPacketAsync(CancellationToken cancellationToken = default)
    {
        byte[]? header = await ReadExactlyAsync(4, atPacketStart: true, cancellationToken);
        if (header is null)
        {
            return null;
        }

        int length = header[0] | (header[1] << 8) | (header[2] << 16);
        if (length > MaxPacketBytes)
        {
            throw new InvalidDataException($"The client declared a packet of {length} bytes.");
        }

        byte[] payload = await ReadExactlyAsync(length, atPacketStart: false, cancellationToken) ?? [];
        _sequence = (byte)(header[3] + 1);
        lock (_received)
        {
            _received.Add(new ReceivedPacket(header[3], payload));
        }

        return payload;
    }

    public async Task SendPacketAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        await _stream.WriteAsync(Join(Header(payload.Length, _sequence++), payload.ToArray()), cancellationToken);
        await _stream.FlushAsync(cancellationToken);
    }

    public Task SendOkAsync(
        ushort status = ServerStatus.Autocommit,
        ulong affected = 0,
        ulong lastInsertId = 0,
        IReadOnlyList<(byte, byte[])>? sessionState = null,
        CancellationToken cancellationToken = default
    ) => SendPacketAsync(Ok(PacketHeaders.Ok, status, affected, lastInsertId, sessionState), cancellationToken);

    // An ERR packet with the SQLSTATE marker; an empty sqlState leaves the marker out, as at the handshake.
    public Task SendErrAsync(ushort code, string sqlState, string message, CancellationToken cancellationToken = default) =>
        SendPacketAsync(
            Join(
                [PacketHeaders.Err],
                UInt16(code),
                sqlState.Length == 0 ? [] : Join("#"u8.ToArray(), Encoding.ASCII.GetBytes(sqlState)),
                Encoding.UTF8.GetBytes(message)
            ),
            cancellationToken
        );

    // A text result set: the column count, one VAR_STRING definition per column, the rows, then the OK ending it.
    public async Task SendTextResultSetAsync(
        IReadOnlyList<string> columns,
        IReadOnlyList<string?[]> rows,
        ushort status = ServerStatus.Autocommit,
        CancellationToken cancellationToken = default
    )
    {
        await SendPacketAsync(LengthEncoded((ulong)columns.Count), cancellationToken);
        foreach (string column in columns)
        {
            await SendPacketAsync(ColumnDefinition(column), cancellationToken);
        }

        foreach (string?[] row in rows)
        {
            await SendPacketAsync(
                Join([.. row.Select(v => v is null ? [PacketHeaders.Null] : LengthEncoded(v))]),
                cancellationToken
            );
        }

        await SendPacketAsync(Ok(PacketHeaders.Eof, status, 0, 0, null), cancellationToken);
    }

    // The whole login as a MySQL 8 server with caching_sha2_password's fast path: the handshake, the client's response,
    // fast-auth success and OK, then the session setup's three statements answered. Returns the handshake response.
    public async Task<byte[]> AcceptLoginAsync(string[]? setupValues = null, CancellationToken cancellationToken = default)
    {
        await SendHandshakeAsync(cancellationToken: cancellationToken);
        byte[] response =
            await ReadPacketAsync(cancellationToken) ?? throw new EndOfStreamException("The client sent no handshake response.");
        await SendPacketAsync(new byte[] { 0x01, 0x03 }, cancellationToken);
        await SendOkAsync(cancellationToken: cancellationToken);
        await AnswerSessionSetupAsync(setupValues, cancellationToken);
        return response;
    }

    public async Task AnswerSessionSetupAsync(string[]? values = null, CancellationToken cancellationToken = default)
    {
        await ReadPacketAsync(cancellationToken);
        await SendOkAsync(cancellationToken: cancellationToken);
        await ReadPacketAsync(cancellationToken);
        await SendOkAsync(cancellationToken: cancellationToken);
        await ReadPacketAsync(cancellationToken);
        await SendTextResultSetAsync(
            ["@@innodb_rollback_on_timeout", "@@max_allowed_packet", "@@activate_all_roles_on_login"],
            [values ?? DefaultSetupValues],
            cancellationToken: cancellationToken
        );
    }

    public Task CloseAsync()
    {
        try
        {
            _socket.Shutdown(SocketShutdown.Both);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // Already gone.
        }

        _stream.Dispose();
        return Task.CompletedTask;
    }

    public void Dispose() => _stream.Dispose();

    private static byte[] Ok(byte header, ushort status, ulong affected, ulong lastInsertId, IReadOnlyList<(byte, byte[])>? state)
    {
        if (state is null)
        {
            return Join([header], LengthEncoded(affected), LengthEncoded(lastInsertId), UInt16(status), UInt16(0));
        }

        byte[] entries = Join([.. state.Select(e => Join([e.Item1], LengthEncoded((ulong)e.Item2.Length), e.Item2))]);
        return Join(
            [header],
            LengthEncoded(affected),
            LengthEncoded(lastInsertId),
            UInt16((ushort)(status | ServerStatus.SessionStateChanged)),
            UInt16(0),
            LengthEncoded(""),
            LengthEncoded((ulong)entries.Length),
            entries
        );
    }

    private static byte[] ColumnDefinition(string name) =>
        Join(
            LengthEncoded("def"),
            LengthEncoded(""),
            LengthEncoded(""),
            LengthEncoded(""),
            LengthEncoded(name),
            LengthEncoded(""),
            [0x0C],
            UInt16(255),
            UInt32(1024),
            [ColumnTypes.VarString],
            UInt16(0),
            [0],
            [0, 0]
        );

    // Null when the stream ends (or is reset) before the first byte of a packet; an end inside a packet throws.
    private async Task<byte[]?> ReadExactlyAsync(int count, bool atPacketStart, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[count];
        if (count == 0)
        {
            return buffer;
        }

        int read;
        try
        {
            read = await _stream.ReadAtLeastAsync(buffer, count, throwOnEndOfStream: false, cancellationToken);
        }
        catch (IOException e)
            when (atPacketStart && e.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset })
        {
            return null;
        }

        if (read == count)
        {
            return buffer;
        }

        return read == 0 && atPacketStart
            ? null
            : throw new EndOfStreamException("The client closed the connection inside a packet.");
    }
}
