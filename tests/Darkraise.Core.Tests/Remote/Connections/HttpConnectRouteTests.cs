using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Connections;

namespace Darkraise.Tests.Remote.Connections;

// The request of an HTTP CONNECT route, byte for byte. ProxyRouteTests holds what it has in common with the SOCKS5 route,
// HttpConnectRouteAnswerTests how it reads the proxy.
public sealed class HttpConnectRouteTests
{
    private static readonly RemoteEndpoint Target = new("host.example", 22);

    [Theory(Timeout = 30_000)]
    [InlineData("example.org", 22, "example.org:22")]
    [InlineData("192.0.2.7", 2222, "192.0.2.7:2222")]
    [InlineData("2001:db8::7", 443, "[2001:db8::7]:443")]
    [InlineData("[2001:db8::7]", 443, "[2001:db8::7]:443")]
    [InlineData("b\u00FCcher.example", 22, "b\u00FCcher.example:22")]
    public async Task The_request_names_the_target_twice(string host, int port, string authority)
    {
        await using ScriptedProxy proxy = Proxy($"CONNECT {authority} HTTP/1.1\r\nHost: {authority}\r\n\r\n");

        Stream stream = await new HttpConnectRoute(proxy.Endpoint).OpenAsync(
            new ConnectionRequest(new RemoteEndpoint(host, port)),
            TestContext.Current.CancellationToken
        );

        await stream.DisposeAsync();
        await proxy.Script;
    }

    // The first two are the examples of RFC 7617.
    [Theory(Timeout = 30_000)]
    [InlineData("Aladdin", "open sesame", "QWxhZGRpbjpvcGVuIHNlc2FtZQ==")]
    [InlineData("test", "123\u00A3", "dGVzdDoxMjPCow==")]
    [InlineData("Zo\u00EB", "123\u00A3", "Wm/DqzoxMjPCow==")]
    [InlineData("", "", "Og==")]
    public async Task A_login_goes_with_the_first_request(string userName, string password, string encoded)
    {
        await using ScriptedProxy proxy = Proxy(
            $"CONNECT host.example:22 HTTP/1.1\r\nHost: host.example:22\r\nProxy-Authorization: Basic {encoded}\r\n\r\n"
        );
        var route = new HttpConnectRoute(proxy.Endpoint)
        {
            Credentials = (_, _) => ValueTask.FromResult<ProxyCredentials?>(TestLogin.Create(userName, password)),
        };

        Stream stream = await route.OpenAsync(new ConnectionRequest(Target), TestContext.Current.CancellationToken);

        await stream.DisposeAsync();
        await proxy.Script;
    }

    // A proxy hangs up on a client that sends nothing for a while, so the user is asked before there is a connection to lose.
    [Fact(Timeout = 30_000)]
    public async Task The_application_is_asked_before_the_proxy_is_reached_and_may_have_no_login()
    {
        await using ScriptedProxy proxy = Proxy("CONNECT host.example:22 HTTP/1.1\r\nHost: host.example:22\r\n\r\n");
        var via = new RecordingRoute();
        bool? reached = null;
        var route = new HttpConnectRoute(proxy.Endpoint)
        {
            Via = via,
            Credentials = (_, _) =>
            {
                reached = via.Request is not null;
                return ValueTask.FromResult<ProxyCredentials?>(null);
            },
        };

        Stream stream = await route.OpenAsync(new ConnectionRequest(Target), TestContext.Current.CancellationToken);

        await stream.DisposeAsync();
        await proxy.Script;
        Assert.False(reached);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_colon_in_the_user_name_is_refused_before_the_proxy_is_reached()
    {
        var proxy = new RemoteEndpoint("proxy.example", 3128);
        ProxyCredentials credentials = TestLogin.Create("domain:user");
        var via = new RecordingRoute();
        var logger = new RecordingLogger();
        var route = new HttpConnectRoute(proxy)
        {
            Via = via,
            Credentials = (_, _) => ValueTask.FromResult<ProxyCredentials?>(credentials),
        };

        var refusal = await Assert.ThrowsAsync<RemoteAuthenticationException>(() =>
            route.OpenAsync(new ConnectionRequest(Target) { Logger = logger }, TestContext.Current.CancellationToken)
        );

        Assert.Equal(proxy, refusal.Endpoint);
        Assert.Contains("colon", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("domain", refusal.Message, StringComparison.Ordinal);
        Assert.Equal([refusal.Message], logger.Lines);
        Assert.Null(via.Request);
        Assert.True(TestLogin.IsDisposed(credentials));
    }

    [Theory(Timeout = 30_000)]
    [InlineData("HTTP/1.1 407 Proxy Authentication Required\r\n\r\n")]
    [InlineData("SSH-2.0-OpenSSH_10.6\r\n")]
    public async Task What_the_answer_reader_throws_leaves_the_route_and_closes_the_stream(string answer)
    {
        await using ScriptedProxy proxy = Proxy("CONNECT host.example:22 HTTP/1.1\r\nHost: host.example:22\r\n\r\n", answer);
        var via = new RecordingRoute();

        Exception? thrown = await Record.ExceptionAsync(() =>
            new HttpConnectRoute(proxy.Endpoint) { Via = via }.OpenAsync(
                new ConnectionRequest(Target),
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(
            answer.StartsWith("HTTP", StringComparison.Ordinal)
                ? typeof(RemoteAuthenticationException)
                : typeof(RemoteProtocolException),
            thrown?.GetType()
        );
        Assert.False(via.Opened?.CanRead);
        await proxy.Script;
    }

    // Hears the request, answers it and then waits for the route to hang up.
    private static ScriptedProxy Proxy(string request, string answer = "HTTP/1.1 200 OK\r\n\r\n") =>
        new(async session =>
        {
            await session.ExpectAsync(Encoding.UTF8.GetBytes(request));
            await session.SendAsync(Encoding.UTF8.GetBytes(answer));
            await session.ExpectEndAsync();
        });
}
