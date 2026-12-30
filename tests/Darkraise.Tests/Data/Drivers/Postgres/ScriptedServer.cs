using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Text;

namespace Darkraise.Tests.Data.Drivers.Postgres;

internal sealed record ScriptedServerOptions
{
    public int? ReceiveBufferSize { get; init; }

    public int? SendBufferSize { get; init; }
}

// One message the client sent. A startup-format message (startup, SSLRequest, CancelRequest) has Type 0 and its body
// starts with the protocol or request code.
internal readonly record struct ReceivedMessage(byte Type, byte[] Body);

// A loopback PostgreSQL server that runs a script for every connection it accepts.
internal sealed class ScriptedServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly Func<ScriptedSession, CancellationToken, Task> _script;
    private readonly ScriptedServerOptions _options;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<ScriptedSession> _sessions = [];
    private readonly List<Task> _scripts = [];
    private readonly Task _accepting;

    private ScriptedServer(Func<ScriptedSession, CancellationToken, Task> script, ScriptedServerOptions options)
    {
        _script = script;
        _options = options;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        if (options.ReceiveBufferSize is int receive)
        {
            _listener.Server.ReceiveBufferSize = receive;
        }

        _listener.Start();
        _accepting = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public IReadOnlyList<ScriptedSession> Sessions
    {
        get
        {
            lock (_sessions)
            {
                return [.. _sessions];
            }
        }
    }

    public static Task<ScriptedServer> StartAsync(
        Func<ScriptedSession, CancellationToken, Task> script,
        ScriptedServerOptions? options = null
    ) => Task.FromResult(new ScriptedServer(script, options ?? new ScriptedServerOptions()));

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
            foreach (ScriptedSession session in Sessions)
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

            if (_options.ReceiveBufferSize is int receive)
            {
                socket.ReceiveBufferSize = receive;
            }

            if (_options.SendBufferSize is int send)
            {
                socket.SendBufferSize = send;
            }

            var session = new ScriptedSession(socket);
            lock (_sessions)
            {
                _sessions.Add(session);
                _scripts.Add(Task.Run(() => _script(session, _stop.Token)));
            }
        }
    }
}

internal sealed class ScriptedSession : IDisposable
{
    private const int MaxMessageBytes = 256 * 1024 * 1024;

    private readonly Socket _socket;
    private readonly NetworkStream _stream;
    private readonly List<ReceivedMessage> _received = [];

    internal ScriptedSession(Socket socket)
    {
        _socket = socket;
        _stream = new NetworkStream(socket, ownsSocket: true);
    }

    public Stream Stream => _stream;

    public IReadOnlyList<ReceivedMessage> Received
    {
        get
        {
            lock (_received)
            {
                return [.. _received];
            }
        }
    }

    // Null when the client closed the connection before the message began.
    public async Task<ReceivedMessage?> ReadStartupAsync(CancellationToken cancellationToken = default)
    {
        byte[]? length = await ReadExactlyAsync(4, atMessageStart: true, cancellationToken);
        if (length is null)
        {
            return null;
        }

        byte[] body = await ReadExactlyAsync(BodyLength(length), atMessageStart: false, cancellationToken) ?? [];
        return Record(0, body);
    }

    public async Task<ReceivedMessage?> ReadMessageAsync(CancellationToken cancellationToken = default)
    {
        byte[]? header = await ReadExactlyAsync(5, atMessageStart: true, cancellationToken);
        if (header is null)
        {
            return null;
        }

        byte[] body = await ReadExactlyAsync(BodyLength(header.AsSpan(1)), atMessageStart: false, cancellationToken) ?? [];
        return Record(header[0], body);
    }

    public async Task SendAsync(byte type, ReadOnlyMemory<byte> body, CancellationToken cancellationToken = default)
    {
        byte[] message = new byte[5 + body.Length];
        message[0] = type;
        BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(1), body.Length + 4);
        body.CopyTo(message.AsMemory(5));
        await SendRawAsync(message, cancellationToken);
    }

    public async Task SendRawAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
    {
        await _stream.WriteAsync(bytes, cancellationToken);
        await _stream.FlushAsync(cancellationToken);
    }

    public Task SendAuthenticationAsync(
        int code,
        ReadOnlyMemory<byte> data = default,
        CancellationToken cancellationToken = default
    )
    {
        byte[] body = new byte[4 + data.Length];
        BinaryPrimitives.WriteInt32BigEndian(body, code);
        data.CopyTo(body.AsMemory(4));
        return SendAsync((byte)'R', body, cancellationToken);
    }

    public Task SendAuthenticationOkAsync(CancellationToken cancellationToken = default) =>
        SendAuthenticationAsync(0, default, cancellationToken);

    public Task SendReadyForQueryAsync(byte status, CancellationToken cancellationToken = default) =>
        SendAsync((byte)'Z', new[] { status }, cancellationToken);

    public Task SendErrorAsync(IReadOnlyDictionary<char, string> fields, CancellationToken cancellationToken = default)
    {
        var body = new List<byte>();
        foreach ((char code, string value) in fields)
        {
            body.Add((byte)code);
            body.AddRange(Encoding.UTF8.GetBytes(value));
            body.Add(0);
        }

        body.Add(0);
        return SendAsync((byte)'E', body.ToArray(), cancellationToken);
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

    // A reset: the client sees ECONNRESET instead of an orderly end of stream.
    public Task AbortAsync()
    {
        try
        {
            _socket.LingerState = new LingerOption(true, 0);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // Already gone.
        }

        _stream.Dispose();
        return Task.CompletedTask;
    }

    public void Dispose() => _stream.Dispose();

    private static int BodyLength(ReadOnlySpan<byte> length)
    {
        int declared = BinaryPrimitives.ReadInt32BigEndian(length);
        return declared is >= 4 and <= MaxMessageBytes
            ? declared - 4
            : throw new InvalidDataException($"The client declared a message length of {declared}.");
    }

    private ReceivedMessage Record(byte type, byte[] body)
    {
        var message = new ReceivedMessage(type, body);
        lock (_received)
        {
            _received.Add(message);
        }

        return message;
    }

    // Null when the stream ends (or is reset) before the first byte of a message; an end inside a message throws.
    private async Task<byte[]?> ReadExactlyAsync(int count, bool atMessageStart, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[count];
        int read;
        try
        {
            read = await _stream.ReadAtLeastAsync(buffer, count, throwOnEndOfStream: false, cancellationToken);
        }
        catch (IOException e)
            when (atMessageStart && e.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset })
        {
            return null;
        }

        if (read == count)
        {
            return buffer;
        }

        return read == 0 && atMessageStart
            ? null
            : throw new EndOfStreamException("The client closed the connection inside a message.");
    }
}
