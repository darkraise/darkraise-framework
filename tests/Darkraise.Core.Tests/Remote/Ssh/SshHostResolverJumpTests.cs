using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Configuration;
using static Darkraise.Tests.Remote.Ssh.ResolverFace;

namespace Darkraise.Tests.Remote.Ssh;

// ProxyJump: which hosts a connection goes through, and what each of them takes from the files.
public sealed class SshHostResolverJumpTests : IDisposable
{
    private const int Limit = 60_000;

    private readonly ConfigurationFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task The_hosts_of_a_list_are_dialled_in_its_order_each_with_its_own_lines()
    {
        (string Lines, string Expected)[] rows =
        [
            ("ProxyJump none", "alice@web:22"),
            ("ProxyJump none\nProxyJump a", "alice@web:22"),
            ("ProxyJump a", "alice@a:22 > alice@web:22"),
            ("ProxyJump a,b,c", "alice@a:22 > alice@b:22 > alice@c:22 > alice@web:22"),
            ("ProxyJump bob@a:2222 , ssh://carol@b:2200", "bob@a:2222 > carol@b:2200 > alice@web:22"),
            ("ProxyJump bob@a,carol@a,a:2222", "bob@a:22 > carol@a:22 > alice@a:2222 > alice@web:22"),
            // A name of the list is one of the files, and what the list says of it wins.
            ("ProxyJump a\nHost a\nHostname a.example.net\nUser bob\nPort 2222", "bob@a.example.net:2222 > alice@web:22"),
            ("ProxyJump carol@a:2200\nHost a\nUser bob\nPort 2222", "carol@a:2200 > alice@web:22"),
            ("ProxyJump a\nMatch sessiontype none\nUser hopper", "hopper@a:22 > alice@web:22"),
            // The first host of a list goes the way that its own lines say, and the others go through those before them.
            ("ProxyJump a,b\nHost a\nProxyJump c", "alice@c:22 > alice@a:22 > alice@b:22 > alice@web:22"),
            ("ProxyJump a\nHost a\nProxyJump b\nHost b\nProxyJump c", "alice@c:22 > alice@b:22 > alice@a:22 > alice@web:22"),
            ("ProxyJump a,b\nHost b\nProxyJump c", "alice@a:22 > alice@b:22 > alice@web:22"),
            ("ProxyJump a,b\nHost b\nProxyJump none", "alice@a:22 > alice@b:22 > alice@web:22"),
            ("ProxyJump a,b\nHost b\nProxyCommand nc %h %p", "alice@a:22 > alice@b:22 > alice@web:22"),
            // A `%` that a list has at last is one, and no token for the hosts behind it.
            ("ProxyJump [fe80::1%%7],h%%h@b,c", "alice@fe80::1%7:22 > h%h@b:22 > alice@c:22 > alice@web:22"),
        ];
        List<string> wrong = [];
        foreach ((string lines, string expected) in rows)
        {
            SshResolvedHost host = await new FakeMachine($"Host web\n{lines}").ResolveAsync();
            string way = ShowWay(host);
            if (way != expected || host.NotApplied.Count > 0)
            {
                wrong.Add($"{lines}: {way} without {string.Join(", ", ShowLines(host.NotApplied))}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task What_is_asked_about_the_host_is_not_asked_about_those_in_front_of_it()
    {
        var query = new SshConfigurationQuery("web") { UserName = "bob", Port = 2222 };

        SshResolvedHost host = await new FakeMachine("Host web\nProxyJump a").MakeResolver().ResolveAsync(query, Token);

        Assert.Equal("alice@a:22 > bob@web:2222", ShowWay(host));
    }

    [Theory]
    [InlineData("ProxyJump web", 1)]
    [InlineData("ProxyJump a|Host a|Hostname WEB", 1)]
    [InlineData("Host *|ProxyJump a", 2)]
    [InlineData("ProxyJump a,b,a", 1)]
    [InlineData("Host web|ProxyJump a|Host a|ProxyJump web", 4)]
    [InlineData("Host web|ProxyJump a|Host a|ProxyJump b|Host b|ProxyJump a", 6)]
    public async Task A_way_that_comes_by_a_host_twice_is_refused(string lines, int line)
    {
        SshConfigurationException error = await new FakeMachine(lines.Replace('|', '\n')).StopAsync();

        Assert.StartsWith($"{FakeMachine.UserFile} line {line}: ", error.Message, StringComparison.Ordinal);
        Assert.Contains("in a circle", error.Message, StringComparison.Ordinal);
        Assert.Contains("port 22 ", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ProxyJump a,b", true)]
    [InlineData("ProxyJump a,b,c", false)]
    [InlineData("ProxyJump a|Host a|ProxyJump b", true)]
    [InlineData("ProxyJump a|Host a|ProxyJump b|Host b|ProxyJump c", false)]
    [InlineData("ProxyJump a,b|Host a|ProxyJump c", false)]
    public async Task A_way_has_no_more_jump_hosts_than_the_limit(string lines, bool isAllowed)
    {
        var machine = new FakeMachine($"Host web\n{lines.Replace('|', '\n')}") { Limits = new RemoteLimits { MaxJumpHosts = 2 } };
        if (isAllowed)
        {
            SshResolvedHost host = await machine.ResolveAsync();
            Assert.Equal(2, host.JumpHosts.Count);
            host.Options.Validate();
        }
        else
        {
            Assert.Contains("MaxJumpHosts is 2", (await machine.StopAsync()).Message, StringComparison.Ordinal);
        }
    }

    // Each host names the next one, and none comes twice.
    [Fact]
    public async Task A_way_that_never_ends_stops_at_the_limit()
    {
        SshConfigurationException error = await new FakeMachine("ProxyJump x%h\n").StopAsync();

        Assert.Contains("MaxJumpHosts is 16", error.Message, StringComparison.Ordinal);
    }

    // Nothing runs on a jump host and nothing listens for it, so what its lines say of that is no loss to anybody.
    [Fact]
    public async Task A_jump_host_has_no_forwards_and_no_shell()
    {
        var machine = new FakeMachine(
            """
            Host web
              ProxyJump a
            Host a
              LocalForward 8080 db:80
              RemoteForward 1080
              DynamicForward 1080
              RemoteCommand top
              RequestTTY no
              ForwardAgent $UNSET
              SetEnv A=1
            """
        );

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.Empty(host.Forwards);
        Assert.Empty(host.ShellOptions.Environment);
        Assert.Null(host.ShellOptions.ForwardAgent);
        Assert.Empty(host.CommandOptions.Environment);
        Assert.Null(host.CommandOptions.ForwardAgent);
        Assert.Null(host.RemoteCommand);
        Assert.Empty(host.NotApplied);
    }

    // They are only held to the rules, as ssh holds them.
    [Theory]
    [InlineData("LocalForward 8080 db:0")]
    [InlineData("RequestTTY perhaps")]
    [InlineData("ConnectTimeout soon")]
    public async Task A_malformed_line_of_a_jump_host_is_refused(string line)
    {
        SshConfigurationException error = await new FakeMachine($"Host web\nProxyJump a\nHost a\n{line}\n").StopAsync();

        Assert.StartsWith($"{FakeMachine.UserFile} line 4: ", error.Message, StringComparison.Ordinal);
        Assert.Empty(error.NotApplied);
    }

    [Fact]
    public async Task Each_line_that_is_not_applied_names_its_host()
    {
        var machine = new FakeMachine("Host web\nProxyJump a,b\nHost *\nCompression yes\n");

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.Equal(["a Compression yes", "b Compression yes", "web Compression yes"], ShowLines(host.NotApplied));
    }

    [Fact]
    public async Task A_line_of_a_jump_host_stops_the_resolver_as_one_of_the_host_does()
    {
        var machine = new FakeMachine("Host web\nProxyJump a\nRevokedHostKeys /k\nHost a\nProxyCommand nc %h %p\n");

        SshConfigurationException error = await machine.StopAsync();

        Assert.Equal(["!a ProxyCommand nc %h %p", "!web RevokedHostKeys /k"], ShowLines(error.NotApplied));
    }

    // The jump host looks up the name of the next one and connects to it.
    [Fact]
    public async Task Only_the_first_host_is_dialled_from_an_address_of_this_machine()
    {
        var machine = new FakeMachine(
            """
            Host web
              ProxyJump a,b
            Host a
              BindAddress 10.1.2.3
            Host *
              AddressFamily inet
              BindInterface eth0
              BindAddress desk.example.net
            """
        );

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.Equal("alice@a:22 > alice@b:22 > alice@web:22", ShowWay(host));
        DirectRoute first = Assert.IsType<DirectRoute>(host.JumpHosts[0].Route);
        Assert.Equal(AddressFamily.InterNetwork, first.AddressFamily);
        Assert.Equal(IPAddress.Parse("10.1.2.3"), first.LocalAddress);
        Assert.Empty(host.NotApplied);
    }

    [Fact(Timeout = Limit)]
    public async Task A_host_is_reached_through_the_hosts_of_its_list()
    {
        var targets = new ConcurrentQueue<string>();
        await using var web = new SshServerPeer();
        await using SshServerPeer second = MakeJumpHost(web, "carol", targets);
        await using SshServerPeer first = MakeJumpHost(second, "user", targets);
        _folder.Write(
            $"""
            {NoAgent}User user
            Host web
              Hostname web.internal
              Port 2222
              ProxyJump one,carol@two
            Host two
              Hostname two.internal
            """,
            ".ssh",
            "config"
        );
        SshResolvedHost host = await _folder.MakeResolver(AcceptOnceAsync, PasswordAsync).ResolveAsync("web", Token);
        host.JumpHosts[0].Route = first.Route;

        await using SshConnection connection = await SshConnection.ConnectAsync(host.Options, Token);

        Assert.Equal(["two.internal:22", "web.internal:2222"], targets.ToArray());
        await AssertLivesAsync(connection);
    }

    [Fact(Timeout = Limit)]
    public async Task Two_hosts_behind_one_new_jump_host_ask_about_its_key_once()
    {
        var asked = new ConcurrentQueue<string>();
        await using var web = new SshServerPeer();
        await using var db = new SshServerPeer();
        await using SshServerPeer toWeb = MakeJumpHost(web, "user");
        await using SshServerPeer toDb = MakeJumpHost(db, "user");

        // The person does not answer before both servers have been asked for their key.
        Task bothShown = Task.WhenAll(
            toWeb.ReceivedAsync(SshMessage.KexFirst, Token),
            toDb.ReceivedAsync(SshMessage.KexFirst, Token)
        );
        _folder.Write($"{NoAgent}User user\nHost web db\nProxyJump bastion\n", ".ssh", "config");
        SshHostResolver resolver = _folder.MakeResolver(ConfirmAsync, PasswordAsync);
        SshResolvedHost[] hosts = await Task.WhenAll(resolver.ResolveAsync("web", Token), resolver.ResolveAsync("db", Token));
        Assert.Same(hosts[0].JumpHosts[0].HostKeyVerifier, hosts[1].JumpHosts[0].HostKeyVerifier);
        hosts[0].JumpHosts[0].Route = toWeb.Route;
        hosts[1].JumpHosts[0].Route = toDb.Route;

        SshConnection[] connections = await Task.WhenAll(
            hosts.Select(static host => SshConnection.ConnectAsync(host.Options, Token))
        );
        await using SshConnection first = connections[0];
        await using SshConnection second = connections[1];

        Assert.Equal(["bastion", "db", "web"], asked.Order(StringComparer.Ordinal).ToArray());
        await AssertLivesAsync(first);
        await AssertLivesAsync(second);

        async ValueTask<HostKeyAnswer> ConfirmAsync(HostKeyPrompt prompt, CancellationToken cancellationToken)
        {
            asked.Enqueue(prompt.Context.Endpoint.Host);
            await bothShown.WaitAsync(cancellationToken);
            return HostKeyAnswer.AcceptAndRemember;
        }
    }

    // The hosts in the order they are dialled. Each but the first is reached through the one before it.
    private static string ShowWay(SshResolvedHost host)
    {
        SshConnectionOptions[] way = [.. host.JumpHosts, host.Options];
        Assert.IsNotType<SshJumpRoute>(way[0].Route);
        for (int i = 1; i < way.Length; i++)
        {
            Assert.Same(way[i - 1], Assert.IsType<SshJumpRoute>(way[i].Route).JumpHost);
        }

        return string.Join(" > ", way.Select(static one => $"{one.UserName}@{one.Host}:{one.Port}"));
    }

    // A server that leads its tunnels to the next one, and writes down where they were to go.
    private static SshServerPeer MakeJumpHost(SshServerPeer next, string userName, ConcurrentQueue<string>? targets = null) =>
        new(
            new SshServerPeerOptions
            {
                HostKeys = [PeerKeys.OtherEd25519Host],
                UserName = userName,
                Program = session =>
                {
                    targets?.Enqueue($"{session.Target}");
                    return SshJumpRouteTests.LeadAsync(session, next);
                },
            }
        );

    private static async Task AssertLivesAsync(SshConnection connection)
    {
        SshCommandResult result = await connection.RunCommandAsync("true", cancellationToken: Token);
        Assert.Equal(0, result.Exit.ExitCode);
    }
}
