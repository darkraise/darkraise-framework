using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Remote.Connections;

// What a SOCKS5 proxy answers: which login it wants, whether it took the login, and whether it has connected (RFC 1928
// sections 3 and 6, RFC 1929). A refusal is final at its code, so nothing behind the code is waited for.
[Experimental("DRREMOTE001")]
internal sealed class Socks5RouteAnswer : ProxyAnswer
{
    // The logins of RFC 1928 section 3, and what stands in their place when none of those offered will do.
    public const byte PasswordLogin = 0x02;
    private const byte NoLogin = 0x00;
    private const byte NoneAcceptable = 0xFF;

    // The version of the protocol, and that of the exchange that hands over a user name and a password.
    private const byte Version = 0x05;
    private const byte LoginVersion = 0x01;

    // Up to the first byte of the address, which for a name is its length: this many bytes tell how long the reply is.
    private const int ReplyHead = 5;

    private readonly Kind _kind;
    private readonly bool _offersPassword;

    private Socks5RouteAnswer(
        Kind kind,
        int wanted,
        RemoteEndpoint proxy,
        RemoteEndpoint target,
        RemoteLimits limits,
        bool offersPassword = false
    )
        : base(proxy, target, limits, wanted)
    {
        _kind = kind;
        _offersPassword = offersPassword;
    }

    private enum Kind
    {
        Method,
        Login,
        Reply,
    }

    // The login the proxy has chosen, once its answer to the greeting is complete.
    public byte Method { get; private set; }

    public static Socks5RouteAnswer ToGreeting(
        RemoteEndpoint proxy,
        RemoteEndpoint target,
        RemoteLimits limits,
        bool offersPassword
    ) => new(Kind.Method, 2, proxy, target, limits, offersPassword);

    public static Socks5RouteAnswer ToLogin(RemoteEndpoint proxy, RemoteEndpoint target, RemoteLimits limits) =>
        new(Kind.Login, 2, proxy, target, limits);

    public static Socks5RouteAnswer ToConnect(RemoteEndpoint proxy, RemoteEndpoint target, RemoteLimits limits) =>
        new(Kind.Reply, ReplyHead, proxy, target, limits);

    protected override int Read(ReadOnlySpan<byte> part)
    {
        Kept.WriteBytes(part);
        ReadOnlySpan<byte> answer = Kept.Span;
        byte version = _kind == Kind.Login ? LoginVersion : Version;
        if (answer[0] != version)
        {
            throw Malformed(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"does not speak SOCKS5: an answer starts with 0x{answer[0]:X2} and not with 0x{version:X2}"
                )
            );
        }

        if (answer.Length == 1)
        {
            return Wanted - part.Length;
        }

        return _kind switch
        {
            Kind.Method => ReadMethod(answer[1]),
            Kind.Login => ReadLogin(answer[1]),
            _ => ReadReply(answer),
        };
    }

    private int ReadMethod(byte method)
    {
        Method = method switch
        {
            NoLogin => method,
            PasswordLogin when _offersPassword => method,
            PasswordLogin => throw NotLoggedIn("it wants a user name and a password, and the route has none"),
            NoneAcceptable when _offersPassword => throw NotLoggedIn(
                "it takes neither a user name and a password nor a client without them"
            ),
            NoneAcceptable => throw NotLoggedIn("it takes no client without a login, and the route has no credentials"),
            _ => throw Refused(
                string.Create(CultureInfo.InvariantCulture, $"it wants login method 0x{method:X2}, which was not offered")
            ),
        };
        return 0;
    }

    private int ReadLogin(byte status) =>
        status == 0 ? 0 : throw NotLoggedIn("it does not accept the user name and the password");

    private int ReadReply(ReadOnlySpan<byte> answer)
    {
        if (answer[1] != 0)
        {
            throw NotConnected(answer[1]);
        }

        if (answer.Length > 2 && answer[2] != 0)
        {
            throw Malformed("sent a SOCKS5 reply whose reserved byte is not 0");
        }

        if (answer.Length < ReplyHead)
        {
            return ReplyHead - answer.Length;
        }

        int address = answer[3] switch
        {
            0x01 => 4,
            0x03 => 1 + answer[4],
            0x04 => 16,
            byte type => throw Malformed(
                string.Create(CultureInfo.InvariantCulture, $"sent a SOCKS5 reply with address type 0x{type:X2}")
            ),
        };
        return 4 + address + 2 - answer.Length;
    }

    private RemoteException NotConnected(byte code) =>
        code switch
        {
            0x01 => Refused("general SOCKS server failure", isTransient: true),
            0x02 => Refused("connection not allowed by ruleset"),
            0x03 => Refused("network unreachable", isTransient: true),
            0x04 => Refused("host unreachable", isTransient: true),
            0x05 => Refused("connection refused", isTransient: true),
            0x06 => Refused("TTL expired", isTransient: true),
            0x07 => Refused("command not supported"),
            0x08 => Refused("address type not supported"),
            _ => Malformed(string.Create(CultureInfo.InvariantCulture, $"sent a SOCKS5 reply with the unknown code 0x{code:X2}")),
        };
}
