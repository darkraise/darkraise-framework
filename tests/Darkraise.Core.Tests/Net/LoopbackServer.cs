using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Internal;

namespace Darkraise.Tests.Net;

// A socket on 127.0.0.1 that sends what the test says, byte by byte; HttpSite is the server that keeps the rules.
//
//   new LoopbackServer(async connection => { ... })   Url, Port, Connections (accepted), RequestHeads (read)
//   connection   ReadRequestHeadAsync(), ReadBodyAsync(head), ReadLineAsync(), SendAsync(LoopbackServer.Response(200, body, "A: b")),
//                Close(), Reset(), Index, Received, Stream
//   connection.ForwardAsync(head)          a plain proxy: the request goes on to the server its URL names, without the Proxy- headers,
//                                          and the answer comes back; the connection then ends
//   new LoopbackServer(serve, tls: true)   https, with a certificate that no system trusts; serve runs once the handshake is done
//   new LoopbackServer(serve, tls: true, protocol: SslApplicationProtocol.Http2)   the same, and the server chooses this protocol
//   new LoopbackServer(serve, tls: true, certificate: mine)   the same with this certificate, which it disposes; what is missing between
//                                          it and its authority is neither sent nor looked for
//   server.CreateTrustingClient(options)   a client that trusts this certificate and no other
internal sealed class LoopbackServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<LoopbackConnection, Task> _serve;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly List<LoopbackConnection> _accepted = [];
    private readonly List<Task> _serving = [];
    private readonly X509Certificate2? _certificate;
    private readonly bool _isGiven;
    private readonly SslApplicationProtocol? _protocol;
    private readonly Task _accepting;
    private int _connections;
    private int _requestHeads;

    public LoopbackServer(
        Func<LoopbackConnection, Task> serve,
        bool tls = false,
        SslApplicationProtocol? protocol = null,
        X509Certificate2? certificate = null
    )
    {
        _serve = serve;
        _protocol = protocol;
        _isGiven = certificate is not null;
        _certificate = tls ? certificate ?? CreateCertificate() : null;
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _accepting = AcceptAsync();
    }

    public int Port { get; }

    public string Url => $"{(_certificate is null ? "http" : "https")}://127.0.0.1:{Port}/";

    public int Connections => Volatile.Read(ref _connections);

    public int RequestHeads => Volatile.Read(ref _requestHeads);

    public RestClient CreateTrustingClient(RestClientOptions options)
    {
        var expected = _certificate!.RawData;
        var transport = RestClient.CreateTransport(options);
        var sockets = (SocketsHttpHandler)(transport is RedirectHandler redirects ? redirects.InnerHandler! : transport);
        sockets.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
            certificate is not null && certificate.GetRawCertData().AsSpan().SequenceEqual(expected);
        return new RestClient(options, TimeProvider.System, transport);
    }

    private static X509Certificate2 CreateCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        // The TLS of Windows takes no key that lives in memory alone. The key of the loaded one goes when it is disposed.
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null);
    }

    /// <summary>A port that refuses every connection: nobody listens there on any host, and no test is ever given it. A port
    /// that is bound and not listened on is none on macOS, where the connection waits for an answer.</summary>
    public const int ClosedPort = 1;

    /// <summary>A port to listen on at once. Another test can take it first, so it is no port that surely refuses: for
    /// that there is <see cref="ClosedPort"/>.</summary>
    public static int UnusedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public static string Response(int status, string body = "", params string[] headers) =>
        Head(status, Encoding.Latin1.GetByteCount(body), headers) + body;

    public static byte[] Response(int status, byte[] body, params string[] headers) =>
        [.. Encoding.Latin1.GetBytes(Head(status, body.Length, headers)), .. body];

    private static string Head(int status, int length, string[] headers)
    {
        var head = new StringBuilder();
        head.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {status} X\r\n");
        head.Append(CultureInfo.InvariantCulture, $"Content-Length: {length}\r\n");
        head.Append("Connection: close\r\n");
        foreach (var header in headers)
            head.Append(header).Append("\r\n");
        return head.Append("\r\n").ToString();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var socket = await _listener.AcceptSocketAsync(_stop.Token).ConfigureAwait(false);
                var connection = new LoopbackConnection(
                    socket,
                    Interlocked.Increment(ref _connections) - 1,
                    () => Interlocked.Increment(ref _requestHeads)
                );
                lock (_gate)
                {
                    _accepted.Add(connection);
                    _serving.Add(Task.Run(() => ServeAsync(connection)));
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
        // A listener stopped between two accepts refuses the next one as not listening before it looks at the token.
        catch (InvalidOperationException) when (_stop.IsCancellationRequested) { }
    }

    private async Task ServeAsync(LoopbackConnection connection)
    {
        try
        {
            if (_certificate is not null)
                await connection.StartTlsAsync(_certificate, _isGiven, _protocol, _stop.Token).ConfigureAwait(false);
            await _serve(connection).ConfigureAwait(false);
        }
        catch
        {
            connection.Close();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        await _accepting.ConfigureAwait(false);

        LoopbackConnection[] accepted;
        Task[] serving;
        lock (_gate)
        {
            accepted = [.. _accepted];
            serving = [.. _serving];
        }

        foreach (var connection in accepted)
            connection.Close();

        try
        {
            await Task.WhenAll(serving).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (TimeoutException) { }

        _certificate?.Dispose();
        _stop.Dispose();
    }
}

internal sealed class LoopbackConnection
{
    private readonly Socket _socket;
    private readonly Action _headRead;
    private readonly Lock _gate = new();
    private readonly ArrayBufferWriter<byte> _received = new();
    private int _consumed;
    private int _closed;

    internal LoopbackConnection(Socket socket, int index, Action headRead)
    {
        _socket = socket;
        _headRead = headRead;
        Index = index;
        Stream = new NetworkStream(socket, ownsSocket: false);
    }

    public int Index { get; }

    public Stream Stream { get; private set; }

    public string Received
    {
        get
        {
            lock (_gate)
                return Encoding.Latin1.GetString(_received.WrittenSpan);
        }
    }

    internal async Task StartTlsAsync(
        X509Certificate2 certificate,
        bool isGiven,
        SslApplicationProtocol? protocol,
        CancellationToken cancellationToken
    )
    {
        var tls = new SslStream(Stream);
        var options = new SslServerAuthenticationOptions { ServerCertificate = certificate };
        if (protocol is { } chosen)
            options.ApplicationProtocols = [chosen];
        if (isGiven)
        {
            options.ServerCertificate = null;
            options.ServerCertificateContext = SslStreamCertificateContext.Create(certificate, null, offline: true);
        }
        await tls.AuthenticateAsServerAsync(options, cancellationToken).ConfigureAwait(false);
        Stream = tls;
    }

    public async Task ForwardAsync(string head)
    {
        var lines = head.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var first = lines[0].Split(' ');
        var target = new Uri(first[1], UriKind.Absolute);
        var body = await ReadBodyAsync(head).ConfigureAwait(false);
        IEnumerable<string> sent =
        [
            $"{first[0]} {target.PathAndQuery} {first[2]}",
            .. lines
                .Skip(1)
                .Where(line =>
                    !line.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase)
                    && !line.StartsWith("Connection:", StringComparison.OrdinalIgnoreCase)
                ),
            "Connection: close",
        ];

        using var server = new TcpClient();
        await server.ConnectAsync(target.Host, target.Port).ConfigureAwait(false);
        var stream = server.GetStream();
        await stream.WriteAsync(Encoding.Latin1.GetBytes(string.Join("\r\n", sent) + "\r\n\r\n")).ConfigureAwait(false);
        await stream.WriteAsync(body).ConfigureAwait(false);
        await stream.CopyToAsync(Stream).ConfigureAwait(false);
        Close();
    }

    public async Task<string?> ReadRequestHeadAsync()
    {
        var head = await ReadThroughAsync("\r\n\r\n"u8.ToArray()).ConfigureAwait(false);
        if (head is null)
            return null;

        _headRead();
        return head;
    }

    public async Task<byte[]> ReadBodyAsync(string head)
    {
        var length = 0;
        foreach (var line in head.Split("\r\n"))
        {
            const string name = "Content-Length:";
            if (line.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                length = int.Parse(line[name.Length..].Trim(), CultureInfo.InvariantCulture);
        }

        while (Unconsumed() < length)
        {
            if (!await FillAsync().ConfigureAwait(false))
                throw new EndOfStreamException($"The request body ended after {Unconsumed()} of {length} bytes.");
        }

        lock (_gate)
        {
            var body = _received.WrittenSpan.Slice(_consumed, length).ToArray();
            _consumed += length;
            return body;
        }
    }

    public async Task<string?> ReadLineAsync()
    {
        var line = await ReadThroughAsync("\n"u8.ToArray()).ConfigureAwait(false);
        if (line is null)
            return null;

        return line.EndsWith("\r\n", StringComparison.Ordinal) ? line[..^2] : line[..^1];
    }

    public Task SendAsync(string text) => SendAsync(Encoding.Latin1.GetBytes(text));

    public Task SendAsync(byte[] bytes)
    {
        Stream.Write(bytes);
        return Task.CompletedTask;
    }

    public void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
            return;

        try
        {
            _socket.Shutdown(SocketShutdown.Both);
        }
        catch (SocketException) { }

        _socket.Dispose();
    }

    public void Reset()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
            return;

        _socket.LingerState = new LingerOption(true, 0);
        _socket.Dispose();
    }

    private int Unconsumed()
    {
        lock (_gate)
            return _received.WrittenCount - _consumed;
    }

    private async Task<string?> ReadThroughAsync(byte[] delimiter)
    {
        var searched = 0;
        while (true)
        {
            lock (_gate)
            {
                var pending = _received.WrittenSpan[_consumed..];
                var found = pending[searched..].IndexOf(delimiter);
                if (found >= 0)
                {
                    var text = Encoding.Latin1.GetString(pending[..(searched + found + delimiter.Length)]);
                    _consumed += text.Length;
                    return text;
                }

                searched = Math.Max(0, pending.Length - delimiter.Length + 1);
            }

            if (!await FillAsync().ConfigureAwait(false))
                return null;
        }
    }

    private async Task<bool> FillAsync()
    {
        var buffer = new byte[16 * 1024];
        var read = await Stream.ReadAsync(buffer).ConfigureAwait(false);
        if (read == 0)
            return false;

        lock (_gate)
        {
            _received.Write(buffer.AsSpan(0, read));
        }

        return true;
    }
}
