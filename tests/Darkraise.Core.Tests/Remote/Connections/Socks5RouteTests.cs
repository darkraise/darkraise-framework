using Darkraise.Remote;
using Darkraise.Remote.Connections;

namespace Darkraise.Tests.Remote.Connections;

// The messages of a SOCKS5 route, byte for byte as RFC 1928 and RFC 1929 lay them out. ProxyRouteTests holds what it has in
// common with the HTTP route, Socks5RouteAnswerTests how it reads the proxy.
public sealed class Socks5RouteTests
{
    private const string Connected = "05000001000000000000";
    private static readonly RemoteEndpoint Target = new("host.example", 22);

    // 63 characters four times and three dots: 255 bytes, the longest name that a byte can count.
    private static readonly string LongestName = string.Join('.', Enumerable.Repeat(new string('a', 63), 4));

    public static TheoryData<string, int, string> Targets =>
        new()
        {
            { "example.org", 22, "050100030B6578616D706C652E6F72670016" },
            { "192.0.2.7", 2222, "05010001C000020708AE" },
            { "2001:db8::7", 443, "0501000420010DB800000000000000000000000701BB" },
            { "[2001:db8::7]", 443, "0501000420010DB800000000000000000000000701BB" },
            { "::ffff:192.0.2.7", 22, "0501000400000000000000000000FFFFC00002070016" },
            { "b\u00FCcher.example", 65535, "050100030F62C3BC636865722E6578616D706C65FFFF" },
            {
                LongestName,
                22,
                "05010003FF" + string.Join("2E", Enumerable.Repeat(string.Concat(Enumerable.Repeat("61", 63)), 4)) + "0016"
            },
        };

    [Theory(Timeout = 30_000)]
    [MemberData(nameof(Targets))]
    public async Task A_literal_goes_as_an_address_and_anything_else_as_a_name(string host, int port, string hex)
    {
        await using ScriptedProxy proxy = Proxy(("050100", "0500"), (hex, Connected));

        Stream stream = await new Socks5Route(proxy.Endpoint).OpenAsync(
            new ConnectionRequest(new RemoteEndpoint(host, port)),
            TestContext.Current.CancellationToken
        );

        await stream.DisposeAsync();
        await proxy.Script;
    }

    public static TheoryData<string, string, string> Logins =>
        new()
        {
            { "user", "password", "0104757365720870617373776F7264" },
            { "Zo\u00EB", "123\u00A3", "01045A6FC3AB05313233C2A3" },
            {
                new string('u', 255),
                new string('p', 255),
                "01FF" + string.Concat(Enumerable.Repeat("75", 255)) + "FF" + string.Concat(Enumerable.Repeat("70", 255))
            },
        };

    [Theory(Timeout = 30_000)]
    [MemberData(nameof(Logins))]
    public async Task A_login_is_carried_whole(string userName, string password, string hex)
    {
        await using ScriptedProxy proxy = Proxy(
            ("05020002", "0502"),
            (hex, "0100"),
            ("050100030C686F73742E6578616D706C650016", Connected)
        );
        var route = new Socks5Route(proxy.Endpoint)
        {
            Credentials = (_, _) => ValueTask.FromResult<ProxyCredentials?>(TestLogin.Create(userName, password)),
        };

        Stream stream = await route.OpenAsync(new ConnectionRequest(Target), TestContext.Current.CancellationToken);

        await stream.DisposeAsync();
        await proxy.Script;
    }

    [Fact(Timeout = 30_000)]
    public async Task Nobody_is_asked_when_the_proxy_wants_no_login()
    {
        bool asked = false;
        await using ScriptedProxy proxy = Proxy(("05020002", "0500"), ("050100030C686F73742E6578616D706C650016", Connected));
        var route = new Socks5Route(proxy.Endpoint)
        {
            Credentials = (_, _) =>
            {
                asked = true;
                return ValueTask.FromResult<ProxyCredentials?>(null);
            },
        };

        Stream stream = await route.OpenAsync(new ConnectionRequest(Target), TestContext.Current.CancellationToken);

        await stream.DisposeAsync();
        await proxy.Script;
        Assert.False(asked);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_proxy_that_wants_a_login_nobody_has_did_not_take_one()
    {
        await using ScriptedProxy proxy = Proxy(("05020002", "0502"));
        var via = new RecordingRoute();
        var route = new Socks5Route(proxy.Endpoint)
        {
            Via = via,
            Credentials = (_, _) => ValueTask.FromResult<ProxyCredentials?>(null),
        };

        var refusal = await Assert.ThrowsAsync<RemoteAuthenticationException>(() =>
            route.OpenAsync(new ConnectionRequest(Target), TestContext.Current.CancellationToken)
        );

        Assert.Equal(proxy.Endpoint, refusal.Endpoint);
        Assert.False(via.Opened?.CanRead);
        await proxy.Script;
    }

    [Theory(Timeout = 30_000)]
    [InlineData("0504")]
    [InlineData("0509")]
    public async Task What_the_answer_reader_throws_leaves_the_route_and_closes_the_stream(string hex)
    {
        await using ScriptedProxy proxy = Proxy(("050100", "0500"), ("050100030C686F73742E6578616D706C650016", hex));
        var via = new RecordingRoute();

        Exception? thrown = await Record.ExceptionAsync(() =>
            new Socks5Route(proxy.Endpoint) { Via = via }.OpenAsync(
                new ConnectionRequest(Target),
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(hex == "0504" ? typeof(RemoteConnectionException) : typeof(RemoteProtocolException), thrown?.GetType());
        Assert.False(via.Opened?.CanRead);
        await proxy.Script;
    }

    public static TheoryData<string, string, string> LoginsOfTheWrongLength =>
        new()
        {
            { "", "password", "a user name" },
            { "user", "", "a password" },
            { new string('u', 256), "password", "a user name" },
            { "user", new string('p', 256), "a password" },
            { string.Concat(Enumerable.Repeat("\u00EB", 128)), "password", "a user name" },
            { "user", string.Concat(Enumerable.Repeat("\u00A3", 128)), "a password" },
        };

    // 128 characters of two bytes each are 256 bytes. The proxy hears nothing after it has asked for a login, and the message
    // says which of the two a person has to type again without quoting it.
    [Theory(Timeout = 30_000)]
    [MemberData(nameof(LoginsOfTheWrongLength))]
    public async Task A_login_that_the_protocol_cannot_carry_is_refused_before_a_byte_of_it_is_sent(
        string userName,
        string password,
        string wrong
    )
    {
        await using ScriptedProxy proxy = Proxy(("05020002", "0502"));
        ProxyCredentials credentials = TestLogin.Create(userName, password);
        var via = new RecordingRoute();
        var route = new Socks5Route(proxy.Endpoint)
        {
            Via = via,
            Credentials = (_, _) => ValueTask.FromResult<ProxyCredentials?>(credentials),
        };

        var refusal = await Assert.ThrowsAsync<RemoteAuthenticationException>(() =>
            route.OpenAsync(new ConnectionRequest(Target), TestContext.Current.CancellationToken)
        );

        Assert.Equal(proxy.Endpoint, refusal.Endpoint);
        Assert.Equal(
            $"The login at the proxy {proxy.Endpoint} was not sent: SOCKS5 carries {wrong} of 1 to 255 bytes in UTF-8.",
            refusal.Message
        );
        Assert.True(TestLogin.IsDisposed(credentials));
        Assert.False(via.Opened?.CanRead);
        await proxy.Script;
    }

    // The proxy may lose patience before the user has found the password. Whatever it says then is out of turn.
    [Theory(Timeout = 30_000)]
    [InlineData("")]
    [InlineData("0100")]
    public async Task A_proxy_that_does_not_wait_for_the_callback_ends_the_connect_at_once(string hex)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var asked = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<ProxyCredentials?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var proxy = new ScriptedProxy(async session =>
        {
            await session.ExpectAsync(Convert.FromHexString("05020002"));
            await session.SendAsync(Convert.FromHexString("0502"));
            await asked.Task.WaitAsync(token);
            await session.SendAsync(Convert.FromHexString(hex));
        });
        var clock = new ManualClock();
        using var deadline = new RemoteDeadline(TimeSpan.FromSeconds(30), RemotePhase.Connecting, Target, clock, token);
        var via = new RecordingRoute();
        var route = new Socks5Route(proxy.Endpoint)
        {
            Via = via,
            Credentials = (_, cancellationToken) =>
            {
                asked.SetResult(cancellationToken);
                return new ValueTask<ProxyCredentials?>(answer.Task);
            },
        };

        var failure = await Assert.ThrowsAnyAsync<RemoteException>(() =>
            route.OpenAsync(new ConnectionRequest(Target) { Deadline = deadline }, deadline.Token)
        );

        Assert.Equal(proxy.Endpoint, failure.Endpoint);
        if (hex.Length == 0)
        {
            Assert.Equal(RemotePhase.ProxyHandshake, Assert.IsType<RemoteConnectionException>(failure).Phase);
            Assert.True(failure.IsTransient);
        }
        else
        {
            Assert.IsType<RemoteProtocolException>(failure);
        }

        Assert.True((await asked.Task).IsCancellationRequested);
        Assert.False(via.Opened?.CanRead);
        ProxyCredentials late = TestLogin.Create();
        answer.SetResult(late);
        await TestLogin.DisposedAsync(late, token);
        await proxy.Script;
    }

    // Plays the steps and then waits for the route to hang up.
    private static ScriptedProxy Proxy(params (string Heard, string Said)[] steps) =>
        new(async session =>
        {
            foreach ((string heard, string said) in steps)
            {
                await session.ExpectAsync(Convert.FromHexString(heard));
                await session.SendAsync(Convert.FromHexString(said));
            }

            await session.ExpectEndAsync();
        });
}
