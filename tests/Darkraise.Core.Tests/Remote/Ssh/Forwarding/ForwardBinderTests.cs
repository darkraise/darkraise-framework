using System.Net;
using System.Net.Sockets;
using Darkraise.Remote.Ssh.Forwarding;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// What a forward listens with on this machine. An address of the block 192.0.2.0/24 belongs to no machine (RFC 5737).
// Some of them need a port again that a forward has just closed, so they run alone, as `ForwardPortTests` says.
[Collection(nameof(ForwardPortTests))]
public sealed class ForwardBinderTests : IDisposable
{
    private const int Limit = ForwardFace.Limit;

    private static readonly IPAddress Nobodys = IPAddress.Parse("192.0.2.1");
    private static readonly IPAddress[] BothLoopbacks = [IPAddress.Loopback, IPAddress.IPv6Loopback];

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("drf-");
    private readonly List<Socket> _sockets = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _sockets.ForEach(static socket => socket.Dispose());
        _folder.Delete(recursive: true);
    }

    [Theory(Timeout = Limit)]
    [InlineData("localhost", "127.0.0.1 ::1")]
    [InlineData("*", "0.0.0.0 ::")]
    [InlineData("10.1.2.3", "10.1.2.3")]
    [InlineData("0.0.0.0", "0.0.0.0")]
    [InlineData("fd00::1", "fd00::1")]
    [InlineData("::ffff:10.1.2.3", "10.1.2.3")]
    public async Task A_host_that_is_no_name_is_not_looked_up(string host, string expected)
    {
        IPAddress[] addresses = await ForwardBinder.ResolveAsync(
            host,
            static (name, _) => throw new InvalidOperationException($"{name} was looked up."),
            Token
        );

        Assert.Equal(expected, string.Join(' ', addresses.AsEnumerable()));
    }

    [Fact(Timeout = Limit)]
    public async Task A_name_stands_for_every_address_it_has()
    {
        string? asked = null;
        IPAddress[] addresses = await ForwardBinder.ResolveAsync(
            "app.internal",
            (name, token) =>
            {
                asked = name;
                Assert.Equal(Token, token);
                string[] found = ["10.0.0.1", "fd00::1", "::ffff:10.0.0.1", "10.0.0.2", "10.0.0.1"];
                return Task.FromResult<IPAddress[]>([.. found.Select(static text => IPAddress.Parse(text))]);
            },
            Token
        );

        Assert.Equal("app.internal", asked);
        Assert.Equal("10.0.0.1 fd00::1 10.0.0.2", string.Join(' ', addresses.AsEnumerable()));
    }

    [Fact]
    public void Every_address_gets_the_same_port()
    {
        RequireIpv6();

        IPEndPoint[] ends = [.. Listen(BothLoopbacks, 0).Select(static socket => (IPEndPoint)socket.LocalEndPoint!)];

        Assert.Equal(BothLoopbacks, ends.Select(static end => end.Address));
        Assert.NotEqual(0, ends[0].Port);
        Assert.Equal(ends[0].Port, ends[1].Port);
    }

    [Fact]
    public void An_address_that_this_machine_lacks_is_left_out()
    {
        Socket only = Assert.Single(Listen([Nobodys, IPAddress.Loopback], 0));

        Assert.Equal(IPAddress.Loopback, ((IPEndPoint)only.LocalEndPoint!).Address);
    }

    [Fact]
    public void Nothing_listens_when_this_machine_has_none_of_the_addresses()
    {
        foreach (IPAddress[] addresses in new IPAddress[][] { [Nobodys], [] })
        {
            SocketException error = Assert.Throws<SocketException>(() => Listen(addresses, 0));
            Assert.Equal(SocketError.AddressNotAvailable, error.SocketErrorCode);
        }
    }

    // A program that tries the other family first would get to whoever has the port there.
    [Fact]
    public void A_port_that_is_in_use_on_one_address_is_used_on_none()
    {
        RequireIpv6();
        List<Socket> first = Listen(BothLoopbacks, 0);
        int port = ForwardBinder.PortOf(first[0]);
        first[0].Dispose();

        SocketException error = Assert.Throws<SocketException>(() => Listen(BothLoopbacks, port));

        Assert.Equal(SocketError.AddressAlreadyInUse, error.SocketErrorCode);
        Assert.Single(Listen([IPAddress.Loopback], port));
    }

    // On Windows another program could take over a port of which its owner has not said that it is his alone.
    [Fact]
    public void A_port_belongs_to_the_forward_alone()
    {
        int port = ForwardBinder.PortOf(Listen([IPAddress.Loopback], 0)[0]);
        using var thief = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        if (OperatingSystem.IsWindows())
        {
            thief.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        }

        Assert.Throws<SocketException>(() => thief.Bind(new IPEndPoint(IPAddress.Loopback, port)));
    }

    [Fact(Timeout = Limit)]
    public async Task A_socket_is_for_its_user_alone_and_takes_its_file_with_it()
    {
        RequireUnixSockets();
        string path = PathOf("s");
        Socket listener = Keep(ForwardBinder.Listen(path, replacesFile: false));

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }

        Keep(await ForwardFace.DialAsync(new UnixDomainSocketEndPoint(path)));
        Assert.Null(ForwardSockets.OriginatorOf(Keep(await listener.AcceptAsync(Token))));

        listener.Dispose();
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void A_file_at_the_path_is_deleted_only_when_that_was_asked_for()
    {
        RequireUnixSockets();
        string path = PathOf("s");
        File.WriteAllText(path, "kept");

        SocketException error = Assert.Throws<SocketException>(() => ForwardBinder.Listen(path, replacesFile: false));
        Assert.Equal(SocketError.AddressAlreadyInUse, error.SocketErrorCode);
        Assert.Equal("kept", File.ReadAllText(path));

        Keep(ForwardBinder.Listen(path, replacesFile: true));

        // And where there is none, that is no error.
        Keep(ForwardBinder.Listen(PathOf("t"), replacesFile: true));
    }

    // It fails before the file at that path is deleted.
    [Fact]
    public void A_path_that_no_socket_can_have_is_refused()
    {
        RequireUnixSockets();
        string path = PathOf(new string('a', 120));
        File.WriteAllText(path, "kept");

        Assert.Throws<ArgumentOutOfRangeException>(() => ForwardBinder.Listen(path, replacesFile: true));

        Assert.True(File.Exists(path));
    }

    private static void RequireIpv6()
    {
        bool hasIpv6 = false;
        try
        {
            using var probe = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp);
            probe.Bind(new IPEndPoint(IPAddress.IPv6Loopback, 0));
            hasIpv6 = true;
        }
        catch (SocketException) { }

        Assert.SkipUnless(hasIpv6, "This machine has no ::1.");
    }

    private static void RequireUnixSockets() =>
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, "This system has no Unix sockets.");

    private string PathOf(string name) => Path.Combine(_folder.FullName, name);

    private Socket Keep(Socket socket)
    {
        _sockets.Add(socket);
        return socket;
    }

    private List<Socket> Listen(IPAddress[] addresses, int port)
    {
        List<Socket> listeners = ForwardBinder.Listen(addresses, port);
        _sockets.AddRange(listeners);
        return listeners;
    }
}
