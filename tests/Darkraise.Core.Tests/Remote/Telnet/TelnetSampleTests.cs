using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Telnet;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Telnet;

// The two samples of the README's section "Telnet and raw TCP". Each is the body between its two markers, line for line, run
// here against a scripted server.
public sealed class TelnetSampleTests
{
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_Telnet_session()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        var peer = new TelnetServerPeer();
        ConnectionRoute route = peer.Route;
        var screen = new Screen();

        // README:telnet-session
        var options = new TelnetTerminalOptions("switch.example.org") { Route = route, Size = new TerminalSize(120, 40) };
        await using TelnetTerminal terminal = await TelnetTerminal.ConnectAsync(options, cancellationToken);

        // The server may have changed the mode before the handler was there, so it is also read once.
        terminal.ModeChanged += (_, _) => screen.Post(ShowMode);
        screen.Post(ShowMode);
        void ShowMode() => screen.ShowTyping(!terminal.Mode.ServerEchoes);

        // The return goes out as a line end, CR LF.
        await terminal.WriteAsync("show version\r"u8.ToArray(), cancellationToken);

        // The user has made the window wider.
        await terminal.ResizeAsync(new TerminalSize(132, 40), cancellationToken);
        // README:end

        await peer.ExpectAsync("DO SGA, WILL SGA, DO ECHO, WILL NAWS, WILL TTYPE, WILL TSPEED", cancellationToken);
        await peer.ExpectAsync(@"'show version\r\n'", cancellationToken);
        await peer.SendAsync("WILL ECHO, DO NAWS", cancellationToken);
        await peer.ExpectAsync("SB NAWS 0 132 0 40", cancellationToken);

        // The terminal has told of the mode when it has read what came behind it.
        await peer.SendAsync("'Version 15.2'", cancellationToken);
        Assert.Equal("Version 15.2", await BothTerminals.ReadTextAsync(terminal, 12));
        Assert.False(screen.ShowsTyping);
    }

    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_raw_TCP_session()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        var peer = new TelnetServerPeer();
        ConnectionRoute route = peer.Route;
        Task serving = AnswerAsync(peer, cancellationToken);
        using var answer = new MemoryStream();

        // README:tcp-session
        var options = new TcpTerminalOptions("whois.example.org", 43) { Route = route };
        await using TcpTerminal terminal = await TcpTerminal.ConnectAsync(options, cancellationToken);

        // Every byte goes out as it is, so the line brings its own line end.
        await terminal.WriteAsync("example.org\r\n"u8.ToArray(), cancellationToken);

        byte[] buffer = new byte[4096];
        int read;
        while ((read = await terminal.ReadAsync(buffer, cancellationToken)) > 0)
        {
            answer.Write(buffer, 0, read);
        }
        // README:end

        await serving;
        Assert.Equal("Domain: EXAMPLE.ORG\r\nStatus: active\r\n", Encoding.ASCII.GetString(answer.ToArray()));
    }

    private static async Task AnswerAsync(TelnetServerPeer peer, CancellationToken cancellationToken)
    {
        await peer.ExpectAsync(@"'example.org\r\n'", cancellationToken);
        await peer.SendAsync(@"'Domain: EXAMPLE.ORG\r\n'", cancellationToken);
        await peer.SendAsync(@"'Status: active\r\n'", cancellationToken);
        peer.End();
    }

    // What an emulator has, as far as the sample needs it: whether it shows itself what the user types.
    // Its thread is whichever calls, one at a time.
    private sealed class Screen
    {
        private readonly Lock _turn = new();

        public bool ShowsTyping { get; private set; } = true;

        public void Post(Action call)
        {
            lock (_turn)
            {
                call();
            }
        }

        public void ShowTyping(bool isShown) => ShowsTyping = isShown;
    }
}
