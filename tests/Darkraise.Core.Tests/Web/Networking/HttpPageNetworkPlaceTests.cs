using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Tests.Net;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

// Where a request may go: the internet, this computer, the local network, and through a proxy.
[Trait("Category", "Webview")]
public sealed class HttpPageNetworkPlaceTests
{
    private const string Page = "http://wiki.example/";

    [Theory]
    [InlineData("http://router.example/")]
    [InlineData("http://192.168.0.1/")]
    [InlineData("http://3232235521/")]
    [InlineData("http://0xc0.0xa8.1/")]
    [InlineData("http://[::ffff:192.168.0.1]/")]
    public async Task A_page_of_the_internet_does_not_reach_the_local_network(string address)
    {
        await using var sites = Router();

        using NetworkResponse refused = await sites.GetAsync(address, PageSites.Page(Page));
        Assert.Equal(NetworkFailure.RefusedLocalNetwork, refused.Failure);
        Assert.Empty(sites.Dialed);

        using NetworkResponse ofUser = await sites.GetAsync(address);
        using NetworkResponse ofLocalPage = await sites.GetAsync(address, PageSites.Page("file:///a.html", isLocal: true));
        Assert.Equal((200, true), (ofUser.Status, ofUser.IsLocalNetwork));
        Assert.Equal((200, true), (ofLocalPage.Status, ofLocalPage.IsLocalNetwork));
    }

    [Fact]
    public async Task A_page_that_was_allowed_reaches_the_local_network_and_no_other_page_does()
    {
        await using var sites = Router();
        sites.Network.AllowLocalNetwork(WebOrigin.Of(Page));

        using NetworkResponse allowed = await sites.GetAsync("http://router.example/", PageSites.Page(Page));
        using NetworkResponse other = await sites.GetAsync("http://router.example/", PageSites.Page("http://other.example/"));

        Assert.Equal((200, true), (allowed.Status, allowed.IsLocalNetwork));
        Assert.Equal(NetworkFailure.RefusedLocalNetwork, other.Failure);

        // The user clears what the browser knows.
        sites.Network.Clear();
        using NetworkResponse forgotten = await sites.GetAsync("http://router.example/", PageSites.Page(Page));
        Assert.Equal(NetworkFailure.RefusedLocalNetwork, forgotten.Failure);
    }

    [Fact]
    public async Task A_redirect_of_the_internet_leads_nobody_into_the_local_network()
    {
        await using var sites = Router();
        sites.Serve("wiki.example", _ => PageSites.Reply(302, "", "Location: http://router.example/admin"));

        using NetworkResponse refused = await sites.GetAsync(Page, PageSites.Page(Page));
        using NetworkResponse ofUser = await sites.GetAsync(Page);
        using NetworkResponse ofLocalPage = await sites.GetAsync(Page, PageSites.Page("file:///a.html", isLocal: true));

        Assert.Equal((NetworkFailure.RefusedLocalNetwork, "http://router.example/admin"), (refused.Failure, refused.Address));
        Assert.Equal((NetworkFailure.RefusedLocalNetwork, "http://router.example/admin"), (ofUser.Failure, ofUser.Address));
        Assert.Equal((200, true), (ofLocalPage.Status, ofLocalPage.IsLocalNetwork));

        // "Open anyway" asks for that address itself.
        using NetworkResponse opened = await sites.GetAsync(ofUser.Address);
        Assert.Equal((200, true), (opened.Status, opened.IsLocalNetwork));
    }

    [Fact]
    public async Task A_local_address_that_the_user_opened_may_sign_in_on_the_internet_and_come_back()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "router.example",
            asked =>
                asked.Target.StartsWith("/start", StringComparison.Ordinal)
                    ? PageSites.Reply(302, "", "Location: http://wiki.example/" + asked.Target[6..])
                : asked.Target == "/near" ? PageSites.Reply(302, "", "Location: http://nas.example/")
                : PageSites.Reply(200),
            address: "192.168.0.1"
        );
        sites.Serve("nas.example", _ => PageSites.Reply(200), address: "192.168.0.2");
        sites.Serve(
            "wiki.example",
            asked =>
                PageSites.Reply(
                    302,
                    "",
                    asked.Target == "/?back" ? "Location: http://router.example/in" : "Location: http://nas.example/"
                )
        );

        using NetworkResponse back = await sites.GetAsync("http://router.example/start?back");
        using NetworkResponse near = await sites.GetAsync("http://router.example/near");
        using NetworkResponse other = await sites.GetAsync("http://router.example/start?other");

        Assert.Equal((200, "http://router.example/in"), (back.Status, back.Address));
        Assert.Equal((200, "http://nas.example/"), (near.Status, near.Address));
        Assert.Equal(NetworkFailure.RefusedLocalNetwork, other.Failure);
    }

    [Fact]
    public async Task A_name_that_moves_into_the_local_network_between_two_steps_is_not_followed()
    {
        await using var sites = Router();
        IPAddress[] atHome = sites.Names["router.example"];
        sites.Serve(
            "wiki.example",
            _ =>
            {
                sites.Names["wiki.example"] = atHome;
                return PageSites.Reply(302, "", "Location: http://wiki.example:8080/admin", "Connection: close");
            }
        );

        using NetworkResponse refused = await sites.GetAsync(Page);
        Assert.NotEqual(200, refused.Status);
        Assert.NotEqual(NetworkFailure.None, refused.Failure);
    }

    [Fact]
    public async Task A_connection_that_was_opened_into_the_local_network_serves_no_page_of_the_internet()
    {
        await using var sites = Router();

        using NetworkResponse first = await sites.GetAsync("http://router.example/");
        await first.ReadAsync(100);
        using NetworkResponse again = await sites.GetAsync("http://router.example/");
        await again.ReadAsync(100);
        Assert.Single(sites.Dialed);
        using NetworkResponse refused = await sites.GetAsync("http://router.example/", PageSites.Page(Page));

        Assert.Equal(NetworkFailure.RefusedLocalNetwork, refused.Failure);
        Assert.Equal(2, sites.Asked.Count);
    }

    [Fact]
    public async Task A_name_that_changes_its_address_does_not_make_a_page_of_the_internet_a_local_one()
    {
        await using var sites = Router();
        sites.Serve("wiki.example", _ => PageSites.Reply(200));
        IPAddress[] atHome = sites.Names["router.example"];

        using NetworkResponse local = await sites.GetAsync("http://router.example/");
        sites.Names["router.example"] = sites.Names["wiki.example"];
        using NetworkResponse internet = await sites.GetAsync("http://router.example/");
        sites.Names["router.example"] = atHome;
        using NetworkResponse ofPage = await sites.GetAsync("http://router.example/", PageSites.Page(Page));

        Assert.Equal((true, false), (local.IsLocalNetwork, internet.IsLocalNetwork));
        // By the connection to the internet that is still open, or not at all.
        Assert.False(ofPage.IsLocalNetwork);
    }

    [Fact]
    public async Task Of_a_name_on_both_sides_a_page_of_the_internet_gets_the_internet_alone()
    {
        await using var sites = Router();
        sites.Serve("wiki.example", _ => PageSites.Reply(200));
        IPAddress router = sites.Names["router.example"][0];
        sites.Names["both.example"] = [router, sites.Names["wiki.example"][0]];
        sites.Names["dead.example"] = [router, IPAddress.Parse("198.51.100.1")];

        using NetworkResponse both = await sites.GetAsync("http://both.example/", PageSites.Page(Page));
        using NetworkResponse dead = await sites.GetAsync("http://dead.example/", PageSites.Page(Page));
        Assert.Equal((200, false), (both.Status, both.IsLocalNetwork));
        Assert.Equal(NetworkFailure.ConnectionFailed, dead.Failure);
        Assert.DoesNotContain(sites.Dialed, server => server.Address.Equals(router));

        using NetworkResponse ofUser = await sites.GetAsync("http://dead.example/");
        Assert.Equal((200, true), (ofUser.Status, ofUser.IsLocalNetwork));
    }

    [Fact]
    public async Task The_next_address_is_tried_at_once_after_one_that_refuses_and_soon_after_one_that_is_silent()
    {
        var clock = new ManualClock();
        await using var sites = new PageSites { Time = clock };
        sites.Serve("wiki.example", _ => PageSites.Reply(200));
        IPAddress there = sites.Names["wiki.example"][0];
        IPAddress refusing = IPAddress.Parse("2606::1");
        IPAddress silent = IPAddress.Parse("2606::2");
        sites.Silent.Add(silent);
        sites.Names["refusing.example"] = [refusing, there];
        sites.Names["silent.example"] = [silent, IPAddress.Parse("2606::3"), there];

        using NetworkResponse first = await sites.GetAsync("http://refusing.example/");
        Assert.Equal((200, TimeSpan.Zero), (first.Status, clock.Elapsed));

        Task<NetworkResponse> second = sites.GetAsync("http://silent.example/");
        while (!second.IsCompleted)
        {
            clock.Advance(TimeSpan.FromMilliseconds(10));
            await Task.Delay(1);
        }
        using NetworkResponse answer = await second;
        Assert.Equal(200, answer.Status);
        // The other family's turn comes before the second address of the first one.
        Assert.Equal([refusing, there, silent, there], sites.Dialed.Select(server => server.Address));
    }

    [Fact]
    public async Task A_server_that_is_not_there_says_which()
    {
        await using var sites = new PageSites();
        sites.Names["empty.example"] = [];
        sites.Names["dead.example"] = [IPAddress.Parse("198.51.100.1")];

        using NetworkResponse unknown = await sites.GetAsync("http://unknown.example/");
        using NetworkResponse empty = await sites.GetAsync("http://empty.example/");
        using NetworkResponse dead = await sites.GetAsync("http://dead.example/");
        Assert.Equal(
            (NetworkFailure.HostNotFound, "The server unknown.example was not found."),
            (unknown.Failure, unknown.Reason)
        );
        Assert.Equal(NetworkFailure.HostNotFound, empty.Failure);
        Assert.Equal((NetworkFailure.ConnectionFailed, "dead.example cannot be reached."), (dead.Failure, dead.Reason));

        sites.IsOnline = false;
        using NetworkResponse offline = await sites.GetAsync("http://unknown.example/");
        using NetworkResponse offlineToo = await sites.GetAsync("http://dead.example/");
        using NetworkResponse here = await sites.GetAsync("http://127.0.0.1/");
        Assert.Equal(
            (NetworkFailure.Offline, NetworkFailure.Offline, NetworkFailure.ConnectionFailed),
            (offline.Failure, offlineToo.Failure, here.Failure)
        );
    }

    [Theory]
    [InlineData("10.0.0.1", true, true)]
    [InlineData("[fd00::1]", true, true)]
    [InlineData("intranet", true, true)]
    [InlineData("intranet.", true, true)]
    [InlineData("printer.local", true, true)]
    [InlineData("router.lan.", true, true)]
    [InlineData("nas.home.arpa", true, true)]
    [InlineData("x.internal", true, true)]
    // The proxy may find another server under the name, whose pages must not pass for local ones.
    [InlineData("router.example", true, false)]
    [InlineData("known.example", false, false)]
    [InlineData("empty.example", false, false)]
    [InlineData("unknown.example", false, false)]
    [InlineData("local.example", false, false)]
    public async Task Behind_a_proxy_the_name_says_whether_a_server_is_local(string host, bool isRefused, bool isLocal)
    {
        // The proxy itself may be anywhere, and most are on this computer or in the local network.
        await using var sites = new PageSites { Proxy = new WebProxy("http://proxy.example:3128") };
        sites.Serve("proxy.example", _ => PageSites.Reply(200), address: "10.1.1.1");
        sites.Names["router.example"] = [IPAddress.Parse("192.168.0.1")];
        sites.Names["known.example"] = [IPAddress.Parse("203.0.113.99")];
        sites.Names["empty.example"] = [];

        using NetworkResponse ofPage = await sites.GetAsync($"http://{host}/a", PageSites.Page(Page));
        using NetworkResponse ofUser = await sites.GetAsync($"http://{host}/a");

        NetworkFailure failure = isRefused ? NetworkFailure.RefusedLocalNetwork : NetworkFailure.None;
        Assert.Equal((failure, isLocal), (ofPage.Failure, ofUser.IsLocalNetwork));
        Assert.Equal($"GET http://{host}/a", sites.Asked.Last().Line);
        Assert.Equal(isRefused ? 1 : 2, sites.Asked.Count);
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("app.localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("127.1.2.3")]
    [InlineData("[::1]")]
    [InlineData("169.254.1.1")]
    [InlineData("[fe80::1]")]
    public async Task This_computer_is_not_looked_for_behind_a_proxy(string host)
    {
        await using var sites = new PageSites { Proxy = new WebProxy("http://proxy.example:3128") };
        sites.Serve("proxy.example", _ => PageSites.Reply(502), address: "10.1.1.1");
        string address = host.Trim('[', ']');
        sites.Serve(
            "here",
            _ => PageSites.Reply(200),
            address: address.EndsWith("localhost", StringComparison.Ordinal) ? "127.0.0.1" : address
        );

        using NetworkResponse ofUser = await sites.GetAsync($"http://{host}/");
        using NetworkResponse ofPage = await sites.GetAsync($"http://{host}/", PageSites.Page(Page));

        Assert.Equal((200, true), (ofUser.Status, ofUser.IsLocalNetwork));
        Assert.Equal(NetworkFailure.RefusedLocalNetwork, ofPage.Failure);
    }

    [Theory]
    [InlineData("2001:db9:1:2::80", "2001:db9:1:2::80", true)]
    [InlineData("2001:db9:1:2::80", "2001:db9:1:2::81", true)]
    [InlineData("2001:db9:1:2::80", "2001:db9:1:3::80", false)]
    [InlineData("198.51.100.7", "198.51.100.7", true)]
    [InlineData("198.51.100.7", "198.51.100.8", false)]
    public async Task An_address_of_the_internet_that_this_computer_has_is_local(string own, string asked, bool isLocal)
    {
        await using var sites = new PageSites();
        sites.OwnAddresses.Add(IPAddress.Parse(own));
        sites.Serve("me.example", _ => PageSites.Reply(200), address: asked);

        using NetworkResponse ofPage = await sites.GetAsync("http://me.example:8080/", PageSites.Page(Page));
        using NetworkResponse ofUser = await sites.GetAsync("http://me.example:8080/");

        Assert.Equal(isLocal ? NetworkFailure.RefusedLocalNetwork : NetworkFailure.None, ofPage.Failure);
        Assert.Equal((200, isLocal), (ofUser.Status, ofUser.IsLocalNetwork));
    }

    // Which side it is on is not known then: it may lead to itself, as most do from http to https, and to no other local name.
    [Fact]
    public async Task Behind_a_proxy_a_server_that_may_be_local_leads_on_to_itself_alone()
    {
        await using var sites = new PageSites { Proxy = new WebProxy("http://proxy.example:3128") };
        sites.Serve(
            "proxy.example",
            asked =>
                asked.Target.EndsWith("/itself", StringComparison.Ordinal) ? PageSites.Reply(302, "", "Location: /done")
                : asked.Target.EndsWith("/other", StringComparison.Ordinal)
                    ? PageSites.Reply(302, "", "Location: http://nas.example/done")
                : PageSites.Reply(200),
            address: "10.1.1.1"
        );
        sites.Names["wiki.corp.example"] = [IPAddress.Parse("10.0.0.5")];
        sites.Names["nas.example"] = [IPAddress.Parse("10.0.0.6")];

        using NetworkResponse itself = await sites.GetAsync("http://wiki.corp.example/itself");
        using NetworkResponse other = await sites.GetAsync("http://wiki.corp.example/other");

        Assert.Equal((200, "http://wiki.corp.example/done"), (itself.Status, itself.Address));
        Assert.Equal(NetworkFailure.RefusedLocalNetwork, other.Failure);
    }

    [Theory]
    [InlineData("8.8.4.4", NetworkFailure.RefusedLocalNetwork)]
    [InlineData("10.0.0.5", NetworkFailure.None)]
    public async Task Behind_a_proxy_only_what_may_be_local_from_the_start_leads_on_to_itself(
        string first,
        NetworkFailure failure
    )
    {
        var time = new ManualClock();
        await using var sites = new PageSites { Proxy = new WebProxy("http://proxy.example:3128"), Time = time };
        sites.Names["turns.example"] = [IPAddress.Parse(first)];
        sites.Serve(
            "proxy.example",
            asked =>
            {
                // Longer than a name is known for, in steps that no time limit ends.
                if (asked.Target.EndsWith("/a////", StringComparison.Ordinal))
                    return PageSites.Reply(200);
                sites.Names["turns.example"] = [IPAddress.Parse("10.0.0.5")];
                time.Advance(TimeSpan.FromSeconds(25));
                return PageSites.Reply(302, "", $"Location: {asked.Target}/");
            },
            address: "10.1.1.1"
        );

        using NetworkResponse answer = await sites.GetAsync("http://turns.example/a");

        Assert.Equal(failure, answer.Failure);
    }

    [Fact]
    public async Task A_server_the_proxy_is_not_used_for_is_checked_by_its_address()
    {
        await using var sites = new PageSites
        {
            Proxy = new WebProxy("http://proxy.example:3128") { BypassList = ["router\\.example"] },
        };
        sites.Serve("router.example", _ => PageSites.Reply(200), address: "192.168.0.1");

        using NetworkResponse answer = await sites.GetAsync("http://router.example/", PageSites.Page(Page));

        Assert.Equal(NetworkFailure.RefusedLocalNetwork, answer.Failure);
        Assert.Empty(sites.Dialed);
    }

    [Fact]
    public async Task A_proxy_that_gives_no_tunnel_to_a_secure_server_is_named_as_the_cause()
    {
        await using var sites = new PageSites { Proxy = new WebProxy("http://proxy.example:3128") };
        sites.Serve("proxy.example", _ => PageSites.Reply(403), address: "10.1.1.1");

        using NetworkResponse answer = await sites.GetAsync("https://wiki.example/", PageSites.Page(Page));

        Assert.Equal("CONNECT wiki.example:443", sites.Asked.Single().Line);
        Assert.Equal(
            (NetworkFailure.ConnectionFailed, "The proxy server gave no connection to wiki.example."),
            (answer.Failure, answer.Reason)
        );
    }

    [Theory]
    [InlineData("http", "https")]
    [InlineData("socks5", "https")]
    [InlineData("socks5", "http")]
    [InlineData("socks4a", "http")]
    [InlineData("socks4a", "https")]
    public async Task A_tunnel_through_a_proxy_leads_to_the_server_that_was_named(string kind, string scheme)
    {
        await using var sites = new PageSites { Proxy = new WebProxy($"{kind}://proxy.example:3128") };
        LoopbackServer wiki = sites.Serve("wiki.example", _ => PageSites.Reply(200, "text"), tls: scheme == "https");
        var named = new ConcurrentQueue<string>();
        sites.Serve(
            "proxy.example",
            async connection =>
            {
                named.Enqueue(
                    kind == "http" ? await OpenTunnelAsync(connection)
                    : kind == "socks5" ? await OpenSocksAsync(connection.Stream)
                    : await OpenSocks4Async(connection.Stream)
                );
                using var server = new TcpClient();
                await server.ConnectAsync(IPAddress.Loopback, wiki.Port);
                await using NetworkStream there = server.GetStream();
                await Task.WhenAny(connection.Stream.CopyToAsync(there), there.CopyToAsync(connection.Stream));
            },
            address: "10.1.1.1"
        );
        sites.Names["router.example"] = [IPAddress.Parse("192.168.0.1")];

        using NetworkResponse answer = await sites.GetAsync($"{scheme}://wiki.example/a", PageSites.Page(Page));
        using NetworkResponse local = await sites.GetAsync($"{scheme}://router.example/", PageSites.Page(Page));

        Assert.Equal((200, false), (answer.Status, answer.IsLocalNetwork));
        Assert.Equal("text", Encoding.UTF8.GetString((await answer.ReadAsync(100)).Bytes.Span));
        // A server that does not speak HTTP/2 may get a second connection.
        Assert.Equal([scheme == "https" ? "wiki.example:443" : "wiki.example:80"], named.Distinct());
        Assert.Equal("GET /a", sites.Asked.Single().Line);
        Assert.Equal(NetworkFailure.RefusedLocalNetwork, local.Failure);
    }

    private static async Task<string> OpenTunnelAsync(LoopbackConnection connection)
    {
        string head = (await connection.ReadRequestHeadAsync())!;
        await connection.SendAsync("HTTP/1.1 200 OK\r\n\r\n");
        return head.Split(' ')[1];
    }

    // RFC 1928: a greeting with the ways to sign in, of which none is taken, and then the name and the port.
    private static async Task<string> OpenSocksAsync(Stream stream)
    {
        byte[] bytes = new byte[256];
        await stream.ReadExactlyAsync(bytes.AsMemory(0, 2));
        await stream.ReadExactlyAsync(bytes.AsMemory(0, bytes[1]));
        await stream.WriteAsync(new byte[] { 5, 0 });
        await stream.ReadExactlyAsync(bytes.AsMemory(0, 5));
        int length = bytes[4];
        await stream.ReadExactlyAsync(bytes.AsMemory(0, length + 2));
        await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 });
        return $"{Encoding.ASCII.GetString(bytes, 0, length)}:{bytes[length] << 8 | bytes[length + 1]}";
    }

    // SOCKS 4A: the port, an address that is none, a user and the name, the last two ended by a zero.
    private static async Task<string> OpenSocks4Async(Stream stream)
    {
        byte[] head = new byte[8];
        await stream.ReadExactlyAsync(head);
        Assert.Equal([4, 1, 0, 0, 0], (byte[])[head[0], head[1], .. head[4..7]]);
        await ReadTextAsync();
        string name = await ReadTextAsync();
        await stream.WriteAsync(new byte[] { 0, 90, 0, 0, 0, 0, 0, 0 });
        return $"{name}:{head[2] << 8 | head[3]}";

        async Task<string> ReadTextAsync()
        {
            var text = new StringBuilder();
            byte[] one = new byte[1];
            while (true)
            {
                await stream.ReadExactlyAsync(one);
                if (one[0] == 0)
                    return text.ToString();
                text.Append((char)one[0]);
            }
        }
    }

    private static PageSites Router()
    {
        var sites = new PageSites();
        sites.Serve("router.example", _ => PageSites.Reply(200), address: "192.168.0.1");
        return sites;
    }
}
