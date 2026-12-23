using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Telnet;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Telnet;

// What only a socket shows: the options that a terminal sets on it, and how a connection looks that was reset. Everything is on
// loopback and goes by the clock of the system.
public sealed class TerminalSocketTests
{
    private const string Loopback = "127.0.0.1";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // After an interrupt a server sends IAC DM with one of the two bytes as urgent data: the telnetd of BSD and of inetutils the
    // first one, RFC 1123 section 3.2.4 wants the second. A system that takes this byte out of the stream leaves the other one
    // alone in it, and that would be shown or would swallow the b.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_data_mark_with_an_urgent_byte_leaves_nothing_in_the_text(bool isIacUrgent)
    {
        using TcpListener listener = Listen();
        var options = new TelnetTerminalOptions(Loopback) { Port = PortOf(listener), OfferOptions = false };
        await using TelnetTerminal terminal = await TelnetTerminal.ConnectAsync(options, Token);
        using Socket server = await listener.AcceptSocketAsync(Token);
        server.NoDelay = true;

        SocketFlags iac = isIacUrgent ? SocketFlags.OutOfBand : SocketFlags.None;
        SocketFlags mark = isIacUrgent ? SocketFlags.None : SocketFlags.OutOfBand;
        await server.SendAsync("before"u8.ToArray(), Token);
        await server.SendAsync(new[] { TelnetCodes.Iac }, iac, Token);
        await server.SendAsync(new[] { TelnetCodes.Dm }, mark, Token);
        await server.SendAsync("behind"u8.ToArray(), Token);
        server.Shutdown(SocketShutdown.Send);

        Assert.Equal("beforebehind", Encoding.Latin1.GetString(await BothTerminals.ReadToEndAsync(terminal)));
        Assert.Equal(new TerminalExit(), await terminal.Completion.WaitAsync(Token));
    }

    // In whole seconds, rounded up, and no more than Linux takes. 0 stands for a keep-alive that is off.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(30_000, 30)]
    [InlineData(1, 1)]
    [InlineData(1_500, 2)]
    [InlineData(int.MaxValue, 32_767)]
    [InlineData(0, 0)]
    [InlineData(Timeout.Infinite, 0)]
    public async Task The_system_is_told_when_to_ask_a_far_end_that_is_silent(int milliseconds, int seconds)
    {
        using TcpListener listener = Listen();
        var route = new RecordingRoute();
        var options = new TcpTerminalOptions(Loopback, PortOf(listener))
        {
            Route = route,
            KeepAliveInterval = TimeSpan.FromMilliseconds(milliseconds),
        };
        await using TcpTerminal terminal = await TcpTerminal.ConnectAsync(options, Token);

        // What is on reads back as 1 on some systems and as another number on others.
        Socket socket = Assert.IsType<NetworkStream>(route.Opened).Socket;
        Assert.NotEqual(0, Read(SocketOptionLevel.Socket, SocketOptionName.OutOfBandInline));
        Assert.Equal(seconds > 0, Read(SocketOptionLevel.Socket, SocketOptionName.KeepAlive) != 0);
        if (seconds > 0)
        {
            Assert.Equal(seconds, Read(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime));
            Assert.Equal(seconds, Read(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval));
            Assert.Equal(3, Read(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount));
        }

        int Read(SocketOptionLevel level, SocketOptionName name) => (int)socket.GetSocketOption(level, name)!;
    }

    // A server that dies while a paste is on its way. Linux reports the reset once, to the read or to the write, whichever comes
    // first, and a read behind that write returns 0 there, which alone would look like a server that has closed in order.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_reset_under_a_write_never_shows_as_an_orderly_end()
    {
        const int Rounds = 10;
        byte[] paste = new byte[4 * 1024 * 1024];
        using TcpListener listener = Listen();
        for (int round = 0; round < Rounds; round++)
        {
            await using TcpTerminal terminal = await TcpTerminal.ConnectAsync(new(Loopback, PortOf(listener)), Token);
            using Socket server = await listener.AcceptSocketAsync(Token);
            await server.SendAsync("welcome"u8.ToArray(), Token);
            Assert.Equal("welcome", await BothTerminals.ReadTextAsync(terminal, 7));

            Task pasting = terminal.WriteAsync(paste, Token).AsTask();
            server.LingerState = new LingerOption(enable: true, seconds: 0);
            server.Close();

            RemoteConnectionException lost = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
                terminal.ReadAsync(new byte[8], Token).AsTask()
            );
            Assert.True(lost.IsTransient);
            Assert.Same(lost, await Record.ExceptionAsync(() => terminal.Completion.WaitAsync(Token)));

            // Perhaps the system had taken all of the paste before the reset came.
            Exception? stopped = await Record.ExceptionAsync(() => pasting);
            Assert.True(stopped is null or RemoteConnectionException { IsTransient: true }, $"The write ended with {stopped}.");
        }
    }

    // A route of the application's own may lead through such a socket, which has none of TCP's options. The session does without.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_socket_that_refuses_the_options_carries_a_session_all_the_same()
    {
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, "This system has no Unix sockets.");

        // The path of a socket has room for about a hundred bytes.
        DirectoryInfo folder = Directory.CreateTempSubdirectory("dr-telnet-");
        try
        {
            var endPoint = new UnixDomainSocketEndPoint(Path.Combine(folder.FullName, "s"));
            using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(endPoint);
            listener.Listen(1);
            var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await client.ConnectAsync(endPoint, Token);
            await using var server = new NetworkStream(await listener.AcceptAsync(Token), ownsSocket: true);

            var journal = new TerminalJournal(LogLevel.Debug);
            var options = new TelnetTerminalOptions("host.test")
            {
                Route = new StreamRoute(new NetworkStream(client, ownsSocket: true)),
                OfferOptions = false,
                Logger = journal,
            };
            await using TelnetTerminal terminal = await TelnetTerminal.ConnectAsync(options, Token);
            foreach (string name in new[] { "TcpKeepAliveTime", "TcpKeepAliveInterval", "TcpKeepAliveRetryCount" })
            {
                string start = $"The system does not take SocketOptionName.{name} for the connection to host.test:23: ";
                Assert.Contains(journal.At(LogLevel.Debug), line => line.StartsWith(start, StringComparison.Ordinal));
            }

            await server.WriteAsync("login: "u8.ToArray(), Token);
            Assert.Equal("login: ", await BothTerminals.ReadTextAsync(terminal, 7));
            await terminal.WriteAsync("joe\r"u8.ToArray(), Token);
            byte[] received = new byte[5];
            await server.ReadExactlyAsync(received, Token);
            Assert.Equal("joe\r\n"u8, received);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static TcpListener Listen()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return listener;
    }

    private static int PortOf(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;
}
