using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;
using System.Text;

namespace Darkraise.Remote.Connections;

/// <summary>Reaches a host through a SOCKS5 proxy (RFC 1928).</summary>
/// <remarks>
/// <para>
/// The proxy is given the target's name and looks it up itself. So <c>localhost</c> is the proxy's own machine, and a name of
/// the proxy's private network works although this side does not know it. The zone of an IPv6 literal names an interface of
/// this machine and SOCKS5 cannot carry it, so a target such as <c>fe80::1%eth0</c> is an <see cref="ArgumentException"/>.
/// </para>
/// <para>
/// Nothing on the way to the proxy is encrypted: whoever can read that traffic reads the target's name and the user name and
/// password of <see cref="Credentials"/>. What runs through the tunnel is as safe as its own protocol makes it.
/// </para>
/// <para>
/// A proxy that refuses is a <see cref="RemoteConnectionException"/> that says why. When the proxy could not reach
/// the target, it is transient and its endpoint is the target; an answer that names no more than a general failure (reply 1)
/// counts among these. When the proxy will not, it is not transient and its endpoint is the proxy. A login that the proxy does
/// not take, or wants and does not get, is a <see cref="RemoteAuthenticationException"/> whose endpoint is the
/// proxy. A proxy that does not speak SOCKS5 is a <see cref="RemoteProtocolException"/>.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class Socks5Route : ConnectionRoute
{
    // The longest message there is: a user name and a password of 255 bytes, a length before each, and the version.
    private const int MaxMessageLength = 513;

    /// <summary>Creates a route through a proxy.</summary>
    /// <param name="proxy">The proxy, which usually listens on port 1080.</param>
    /// <exception cref="ArgumentNullException"><paramref name="proxy"/> is null.</exception>
    public Socks5Route(RemoteEndpoint proxy)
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
    /// Asked for the user name and password when the proxy wants them, or null, the default, when there are none to give.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The request names the proxy, for a way may lead through more than one that wants a login. Each connect asks anew, and
    /// several may ask at the same time. The callback returns new credentials at every call, because the route disposes them as
    /// soon as they have been sent.
    /// </para>
    /// <para>
    /// The route disposes what the callback returns, as soon as it has been sent. Null means that there are none after all, and
    /// the connect fails with a <see cref="RemoteAuthenticationException"/>, as after a login that the proxy did not take.
    /// SOCKS5 carries a user name and a password of 1 to 255 bytes each in UTF-8; others fail the connect in the same way, and
    /// nothing of them is sent.
    /// </para>
    /// <para>
    /// The callback runs on a thread of the connect and not on the one that <see cref="ConnectionRoute.OpenAsync"/> was called
    /// on, so an application with a user interface moves to its own thread. The time it takes does not count against the
    /// connect's timeout. Its token is cancelled when the caller cancels or the proxy hangs up, and the connect fails at once
    /// then, whether or not the callback has returned. What the callback throws comes out of the connect unchanged.
    /// </para>
    /// </remarks>
    public Func<ProxyCredentialsRequest, CancellationToken, ValueTask<ProxyCredentials?>>? Credentials { get; init; }

    // Version 5, the number of logins this side offers, and the logins: none at all, and with it a user name and a password.
    private static ReadOnlySpan<byte> Greeting => [0x05, 0x01, 0x00];
    private static ReadOnlySpan<byte> GreetingWithLogin => [0x05, 0x02, 0x00, 0x02];

    // The same route with another way to its proxy.
    internal Socks5Route With(ConnectionRoute via) => new(Proxy) { Via = via, Credentials = Credentials };

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The target is an IPv6 literal with a zone.</exception>
    public override async Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ProxyExchange.RequireNoZone(request);
        try
        {
            return await ProxyExchange
                .OpenAsync(request, Proxy, Via, exchange => ShakeHandsAsync(exchange, request), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException e) when (cancellationToken.IsCancellationRequested)
        {
            throw ConnectionRouteLog.Failed(request, request.Cancelled(e, cancellationToken));
        }
    }

    private async Task ShakeHandsAsync(ProxyExchange exchange, ConnectionRequest request)
    {
        // One buffer that never grows serves every message.
        using var message = new WireBuffer(MaxMessageLength);
        message.WriteBytes(Credentials is null ? Greeting : GreetingWithLogin);
        await exchange.SendAsync(message.Memory).ConfigureAwait(false);
        bool wantsLogin;
        using (var choice = Socks5RouteAnswer.ToGreeting(Proxy, request.Target, request.Limits, Credentials is not null))
        {
            await exchange.ReceiveAsync(choice).ConfigureAwait(false);
            wantsLogin = choice.Method == Socks5RouteAnswer.PasswordLogin;
        }

        if (wantsLogin && Credentials is { } credentials)
        {
            await LogInAsync(exchange, request, credentials, message).ConfigureAwait(false);
        }

        message.Reset();
        WriteConnect(message, request.Target);
        await exchange.SendAsync(message.Memory).ConfigureAwait(false);
        using var reply = Socks5RouteAnswer.ToConnect(Proxy, request.Target, request.Limits);
        await exchange.ReceiveAsync(reply).ConfigureAwait(false);
    }

    private async Task LogInAsync(
        ProxyExchange exchange,
        ConnectionRequest request,
        Func<ProxyCredentialsRequest, CancellationToken, ValueTask<ProxyCredentials?>> credentials,
        WireBuffer message
    )
    {
        using (ProxyCredentials? given = await exchange.AskAsync(credentials, request.Deadline).ConfigureAwait(false))
        {
            if (given is null)
            {
                throw new RemoteAuthenticationException(
                    $"The proxy {Proxy} wants a user name and a password, and none were given.",
                    Proxy
                );
            }

            message.Reset();
            WriteLogin(message, given);
            await exchange.SendAsync(message.Memory, carriesLogin: true).ConfigureAwait(false);
            message.Reset();
        }

        using var answer = Socks5RouteAnswer.ToLogin(Proxy, request.Target, request.Limits);
        await exchange.ReceiveAsync(answer).ConfigureAwait(false);
    }

    // RFC 1929 section 2: a version of its own, then the user name and the password, each behind a byte with its length.
    private void WriteLogin(WireBuffer message, ProxyCredentials credentials)
    {
        byte[] userName = Encoding.UTF8.GetBytes(credentials.UserName);
        ReadOnlySpan<byte> password = credentials.Password.Span;
        if (userName.Length is < 1 or > 255)
        {
            throw ProxyExchange.LoginNotSent(Proxy, "SOCKS5 carries a user name of 1 to 255 bytes in UTF-8");
        }

        if (password.Length is < 1 or > 255)
        {
            throw ProxyExchange.LoginNotSent(Proxy, "SOCKS5 carries a password of 1 to 255 bytes in UTF-8");
        }

        message.WriteByte(0x01);
        message.WriteByte((byte)userName.Length);
        message.WriteBytes(userName);
        message.WriteByte((byte)password.Length);
        message.WriteBytes(password);
    }

    // RFC 1928 section 4: version, CONNECT, a reserved byte, the address behind its type, the port. RemoteEndpoint holds no
    // host longer than the 255 bytes a name may have here.
    private static void WriteConnect(WireBuffer message, RemoteEndpoint target)
    {
        message.WriteBytes([0x05, 0x01, 0x00]);
        if (target.Address is { } address)
        {
            message.WriteByte(address.AddressFamily == AddressFamily.InterNetwork ? (byte)0x01 : (byte)0x04);
            message.WriteBytes(address.GetAddressBytes());
        }
        else
        {
            byte[] name = Encoding.UTF8.GetBytes(target.Host);
            message.WriteByte(0x03);
            message.WriteByte(checked((byte)name.Length));
            message.WriteBytes(name);
        }

        message.WriteByte((byte)(target.Port >> 8));
        message.WriteByte((byte)target.Port);
    }
}
