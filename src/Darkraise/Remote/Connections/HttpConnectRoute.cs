using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Darkraise.Remote.Connections;

/// <summary>Reaches a host through an HTTP proxy, with the method CONNECT (RFC 9110 section 9.3.6).</summary>
/// <remarks>
/// <para>
/// The proxy is given the target's name and looks it up itself. So <c>localhost</c> is the proxy's own machine, and a name of
/// the proxy's private network works although this side does not know it. Many proxies open a tunnel to port 443 alone. The zone
/// of an IPv6 literal names an interface of this machine and HTTP cannot carry it, so a target such as <c>fe80::1%eth0</c> is an
/// <see cref="ArgumentException"/>.
/// </para>
/// <para>
/// Nothing on the way to the proxy is encrypted: whoever can read that traffic reads the target's name and the user name and
/// password of <see cref="Credentials"/>. What runs through the tunnel is as safe as its own protocol makes it.
/// </para>
/// <para>
/// A proxy that refuses is a <see cref="RemoteConnectionException"/> that quotes the proxy's status line. A status of 500 to
/// 599 says that the proxy could not reach the target: the failure is transient and its endpoint is the target. With any other
/// status it is not transient, and its endpoint is the proxy. Status 407, where the proxy wants a
/// login or another one, is a <see cref="RemoteAuthenticationException"/> whose endpoint is the proxy. A proxy that does not
/// speak HTTP/1.x is a <see cref="RemoteProtocolException"/>.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class HttpConnectRoute : ConnectionRoute
{
    /// <summary>Creates a route through a proxy.</summary>
    /// <param name="proxy">The proxy, which usually listens on port 3128 or 8080.</param>
    /// <exception cref="ArgumentNullException"><paramref name="proxy"/> is null.</exception>
    public HttpConnectRoute(RemoteEndpoint proxy)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        Proxy = proxy;
    }

    /// <summary>The proxy.</summary>
    public RemoteEndpoint Proxy { get; }

    /// <summary>
    /// How the proxy itself is reached, which may be through another proxy. The default is <see cref="ConnectionRoute.Direct"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public ConnectionRoute Via
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value, nameof(Via));
            field = value;
        }
    } = Direct;

    /// <summary>
    /// Asked for the user name and password that go to the proxy with the request (Basic authentication, RFC 7617), or null,
    /// the default, when there are none to give.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The request names the proxy, for a way may lead through more than one that wants a login. Each connect asks anew, and
    /// several may ask at the same time. The callback returns new credentials at every call, because the route disposes them as
    /// soon as they have been sent.
    /// </para>
    /// <para>
    /// It is asked before the proxy is connected to, because a proxy soon hangs up on a client that sends no request. The route
    /// disposes what the callback returns, as soon as it has been sent. Null means that the request goes without any. A user
    /// name with a colon, which this kind of login cannot carry, fails the connect before anything is sent, with a
    /// <see cref="RemoteAuthenticationException"/>, as a login that the proxy does not take fails it.
    /// </para>
    /// <para>
    /// The callback runs on a thread of the connect and not on the one that <see cref="ConnectionRoute.OpenAsync"/> was called
    /// on, so an application with a user interface moves to its own thread. The time it takes does not count against the
    /// connect's timeout. Its token is cancelled when the caller cancels, and the connect fails at once then, whether or not the
    /// callback has returned. What the callback throws comes out of the connect unchanged.
    /// </para>
    /// </remarks>
    public Func<ProxyCredentialsRequest, CancellationToken, ValueTask<ProxyCredentials?>>? Credentials { get; init; }

    // The same route with another way to its proxy.
    internal HttpConnectRoute With(ConnectionRoute via) => new(Proxy) { Via = via, Credentials = Credentials };

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The target is an IPv6 literal with a zone.</exception>
    public override async Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ProxyExchange.RequireNoZone(request);
        ProxyCredentials? given = null;
        try
        {
            if (Credentials is { } credentials)
            {
                given = await ProxyCredentialsPrompt
                    .AskAsync(credentials, Proxy, request.Deadline, hangUp: null, cancellationToken)
                    .ConfigureAwait(false);

                // The colon ends the user name in what Basic authentication sends, so the proxy would read another name and
                // another password.
                if (given is not null && given.UserName.Contains(':'))
                {
                    throw ConnectionRouteLog.Failed(
                        request,
                        ProxyExchange.LoginNotSent(Proxy, "an HTTP proxy takes no user name with a colon in it")
                    );
                }
            }

            return await ProxyExchange
                .OpenAsync(request, Proxy, Via, exchange => ConnectAsync(exchange, request, given), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException e) when (cancellationToken.IsCancellationRequested)
        {
            throw ConnectionRouteLog.Failed(request, request.Cancelled(e, cancellationToken));
        }
        finally
        {
            given?.Dispose();
        }
    }

    private async Task ConnectAsync(ProxyExchange exchange, ConnectionRequest request, ProxyCredentials? credentials)
    {
        using (var message = new WireBuffer(512))
        {
            WriteRequest(message, request.Target, credentials);
            await exchange.SendAsync(message.Memory, carriesLogin: credentials is not null).ConfigureAwait(false);
        }

        credentials?.Dispose();
        using var answer = new HttpConnectRouteAnswer(Proxy, request.Target, request.Limits);
        await exchange.ReceiveAsync(answer).ConfigureAwait(false);
    }

    // The target is written as RemoteEndpoint formats it, an IPv6 literal in brackets. That type refuses every character
    // that could end the line or the field.
    private static void WriteRequest(WireBuffer message, RemoteEndpoint target, ProxyCredentials? credentials)
    {
        message.WriteBytes(Encoding.UTF8.GetBytes($"CONNECT {target} HTTP/1.1\r\nHost: {target}\r\n"));
        if (credentials is not null)
        {
            message.WriteBytes("Proxy-Authorization: Basic "u8);
            WriteLogin(message, credentials);
            message.WriteBytes("\r\n"u8);
        }

        message.WriteBytes("\r\n"u8);
    }

    // user-name:password in base64, encoded in place, so that the password stands in the clear in no second buffer.
    private static void WriteLogin(WireBuffer message, ProxyCredentials credentials)
    {
        ReadOnlySpan<byte> password = credentials.Password.Span;
        int length = checked(Encoding.UTF8.GetByteCount(credentials.UserName) + 1 + password.Length);
        byte[] login = RemoteBuffers.Rent(Base64.GetMaxEncodedToUtf8Length(length));
        try
        {
            int colon = Encoding.UTF8.GetBytes(credentials.UserName, login);
            login[colon] = (byte)':';
            password.CopyTo(login.AsSpan(colon + 1));
            Base64.EncodeToUtf8InPlace(login, length, out int encoded);
            message.WriteBytes(login.AsSpan(0, encoded));
        }
        finally
        {
            RemoteBuffers.Return(login, clear: true);
        }
    }
}
