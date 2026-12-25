using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;

namespace Darkraise.Remote.Connections;

// The talk with one proxy over the stream to it, until the tunnel stands. The stream itself is what the route returns, so it
// is never wrapped, and no more is read from it than an answer wants. A RemoteException that it throws is that of another
// connection of the module that it runs through, and passes unchanged.
[Experimental("DRREMOTE001")]
internal sealed class ProxyExchange
{
    private readonly Stream _stream;
    private readonly RemoteEndpoint _proxy;
    private readonly CancellationToken _cancellationToken;

    // Not rented: a stream that ignores its token may still write into it when the talk is long over.
    private readonly byte[] _buffer = new byte[256];

    // The read under way. It stays here until its bytes are taken, for a stream takes one read at a time.
    private Task<int>? _read;

    private ProxyExchange(Stream stream, RemoteEndpoint proxy, CancellationToken cancellationToken)
    {
        _stream = stream;
        _proxy = proxy;
        _cancellationToken = cancellationToken;
    }

    // The zone of an IPv6 literal names an interface of this machine. SOCKS5 has no place for it, and neither has the host of a
    // CONNECT (RFC 3986 section 3.2.2). Left out, it would be another address that the proxy is asked for.
    public static void RequireNoZone(ConnectionRequest request)
    {
        if (request.Target.Host.Contains('%'))
        {
            throw new ArgumentException(
                "A proxy cannot be given the zone of an IPv6 address, which names an interface of this machine.",
                nameof(request)
            );
        }
    }

    // For a user name or a password that the proxy's protocol cannot carry. A person has typed them, so the message says what is
    // wrong with them and quotes neither.
    public static RemoteAuthenticationException LoginNotSent(RemoteEndpoint proxy, string rule) =>
        new($"The login at the proxy {proxy} was not sent: {rule}.", proxy);

    // Reaches the proxy, has the route shake hands with it and returns the stream at the first byte of the tunnel. A failure
    // closes the stream.
    public static async Task<Stream> OpenAsync(
        ConnectionRequest request,
        RemoteEndpoint proxy,
        ConnectionRoute via,
        Func<ProxyExchange, Task> handshake,
        CancellationToken cancellationToken
    )
    {
        // Only a route of the application's can give none.
        Stream stream =
            await via.OpenAsync(request with { Target = proxy }, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The route to the proxy gave no stream.");
        var exchange = new ProxyExchange(stream, proxy, cancellationToken);
        try
        {
            request.Enter(RemotePhase.ProxyHandshake, proxy);
            ConnectionRouteLog.AskingProxy(request, proxy);
            await handshake(exchange).ConfigureAwait(false);
            ConnectionRouteLog.TunnelOpened(request, proxy);
            return stream;
        }
        catch (Exception e)
        {
            ConnectionRouteLog.Failed(request, e);
            await exchange.CloseAsync().ConfigureAwait(false);
            throw;
        }
    }

    // One write per message, for some proxies read no further than what came first.
    public async Task SendAsync(ReadOnlyMemory<byte> message)
    {
        try
        {
            await _stream.WriteAsync(message, _cancellationToken).ConfigureAwait(false);
            await _stream.FlushAsync(_cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (IsLoss(e))
        {
            // A socket whose call is cancelled while it begins says that the call was aborted, and not that it was cancelled.
            _cancellationToken.ThrowIfCancellationRequested();
            throw Lost(e);
        }
    }

    public async Task ReceiveAsync(ProxyAnswer answer)
    {
        while (answer.Wanted > 0)
        {
            _read ??= ReadAsync(Math.Min(answer.Wanted, _buffer.Length));

            // The wait looks at the token itself, for the stream may be the application's and ignore it.
            int count = await _read.WaitAsync(_cancellationToken).ConfigureAwait(false);
            _read = null;
            if (count == 0)
            {
                throw Closed();
            }

            answer.Take(_buffer.AsSpan(0, count));
        }
    }

    // Asks the application while the proxy waits, which has nothing to say until it has its answer. So the read that is
    // begun here ends the connect at once when the proxy hangs up or breaks the protocol, and else it is the first of the
    // next answer.
    public async Task<ProxyCredentials?> AskAsync(
        Func<CancellationToken, ValueTask<ProxyCredentials?>> credentials,
        RemoteDeadline? deadline
    )
    {
        _read = ReadAsync(1);
        ProxyCredentials? given = await ProxyCredentialsPrompt
            .AskAsync(credentials, deadline, _read, _cancellationToken)
            .ConfigureAwait(false);
        if (!_read.IsCompleted)
        {
            return given;
        }

        given?.Dispose();
        int count = await _read.ConfigureAwait(false);
        if (count == 0)
        {
            throw Closed();
        }

        throw new RemoteProtocolException($"The proxy {_proxy} sent more than it was asked for.", _proxy);
    }

    private async Task<int> ReadAsync(int count)
    {
        try
        {
            return await _stream.ReadAsync(_buffer.AsMemory(0, count), _cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (IsLoss(e))
        {
            // A socket whose call is cancelled while it begins says that the call was aborted, and not that it was cancelled.
            _cancellationToken.ThrowIfCancellationRequested();
            throw Lost(e);
        }
    }

    // The failure that ends the talk is the one to report, not what closing the stream or the read under way comes to.
    private async Task CloseAsync()
    {
        _ = _read?.ContinueWith(
            static abandoned => _ = abandoned.Exception,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
        try
        {
            await _stream.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception) { }
    }

    private static bool IsLoss(Exception e) =>
        e is (IOException and not RemoteException) or SocketException or ObjectDisposedException;

    private RemoteConnectionException Lost(Exception cause)
    {
        string reason = (cause as SocketException ?? cause.InnerException as SocketException) is { } failure
            ? failure.SocketErrorCode.ToString()
            : cause.GetType().Name;
        return new RemoteConnectionException(
            $"The connection to the proxy {_proxy} was lost before the tunnel stood: {reason}.",
            isTransient: true,
            _proxy,
            cause
        )
        {
            Phase = RemotePhase.ProxyHandshake,
        };
    }

    private RemoteConnectionException Closed() =>
        new($"The proxy {_proxy} closed the connection before the tunnel stood.", isTransient: true, _proxy)
        {
            Phase = RemotePhase.ProxyHandshake,
        };
}
