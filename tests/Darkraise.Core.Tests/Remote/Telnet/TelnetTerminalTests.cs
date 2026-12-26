using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Telnet;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Telnet;

// TelnetTerminal from its options to its log, over a scripted server: what the options come to on the wire, breaks, sizes and
// commands, what the application learns of the mode, and the limits. What it has in common with TcpTerminal stands in
// TerminalChannelRulesTests.
public sealed class TelnetTerminalTests
{
    private const string Host = "host.test";
    private const string Offers = "DO SGA, WILL SGA, DO ECHO, WILL NAWS, WILL TTYPE, WILL TSPEED";

    private static readonly RemoteEndpoint Endpoint = new(Host, 23);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Options_begin_with_their_defaults()
    {
        var options = new TelnetTerminalOptions(Host);

        Assert.Equal(Host, options.Host);
        Assert.Equal(23, options.Port);
        Assert.Same(ConnectionRoute.Direct, options.Route);
        Assert.Equal(TimeSpan.FromSeconds(30), options.ConnectTimeout);
        Assert.Equal(TimeSpan.FromSeconds(30), options.KeepAliveInterval);
        Assert.Equal("xterm-256color", options.TerminalType);
        Assert.Equal(new TerminalSize(80, 24), options.Size);
        Assert.Empty(options.Environment);
        Assert.True(options.OfferOptions);
        Assert.False(options.RequestBinary);
        Assert.True(options.LineFeedAfterReturn);
        Assert.Same(RemoteLimits.Default, options.Limits);
        Assert.Null(options.Logger);
        Assert.Null(options.Progress);
        Assert.Same(TimeProvider.System, options.Time);

        Assert.Equal("host", Assert.Throws<ArgumentNullException>(() => new TelnetTerminalOptions(null!)).ParamName);
    }

    // The message starts with the property and its value and shows no variable's value, and the route was never asked for
    // anything.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_bad_value_is_named_before_anything_is_opened()
    {
        const string Secret = "hunter2";
        TimeSpan tooLong = TimeSpan.FromMilliseconds(uint.MaxValue);
        string longType = new('x', 41);
        List<(string Start, Action<TelnetTerminalOptions> Spoil)> rows =
        [
            ("Host is null;", options => options.Host = null!),
            ("Host is empty;", options => options.Host = ""),
            ("Host is a\\r\\nb;", options => options.Host = "a\r\nb"),
            ("Port is 0;", options => options.Port = 0),
            ("Port is 65536;", options => options.Port = 65_536),
            ("Route is null;", options => options.Route = null!),
            ("ConnectTimeout is 00:00:00;", options => options.ConnectTimeout = TimeSpan.Zero),
            ("ConnectTimeout is -00:00:01;", options => options.ConnectTimeout = TimeSpan.FromSeconds(-1)),
            ("ConnectTimeout is 49.17:02:47.2950000;", options => options.ConnectTimeout = tooLong),
            ("KeepAliveInterval is -00:00:01;", options => options.KeepAliveInterval = TimeSpan.FromSeconds(-1)),
            ("KeepAliveInterval is 49.17:02:47.2950000;", options => options.KeepAliveInterval = tooLong),
            ("Limits is null;", options => options.Limits = null!),
            ("TerminalType is null;", options => options.TerminalType = null!),
            ("TerminalType is empty;", options => options.TerminalType = ""),
            ($"TerminalType is {longType};", options => options.TerminalType = longType),
            ("TerminalType is vt 100;", options => options.TerminalType = "vt 100"),
            ("TerminalType is vt100\\n;", options => options.TerminalType = "vt100\n"),
            ("TerminalType is vt\u00e9;", options => options.TerminalType = "vt\u00e9"),
            ("Size is -1 x 24, 0 x 0 pixels;", options => options.Size = new TerminalSize(-1, 24)),
            ("Size is 65536 x 24, 0 x 0 pixels;", options => options.Size = new TerminalSize(65_536, 24)),
            ("Size is 80 x -1, 0 x 0 pixels;", options => options.Size = new TerminalSize(80, -1)),
            ("Size is 80 x 65536, 0 x 0 pixels;", options => options.Size = new TerminalSize(80, 65_536)),
            ("Size is 80 x 24, -1 x 0 pixels;", options => options.Size = new TerminalSize(80, 24, -1)),
            ("Size is 80 x 24, 0 x -1 pixels;", options => options.Size = new TerminalSize(80, 24, 0, -1)),
            ("Environment is null;", options => options.Environment = null!),
            ("Environment holds an empty name", options => options.Environment = Variables(("LANG", Secret), ("", Secret))),
            ("Environment[LANG] is null;", options => options.Environment = Variables(("USER", Secret), ("LANG", null!))),
            (
                "RequestBinary is True;",
                options =>
                {
                    options.Environment = Variables(("LANG", Secret));
                    options.RequestBinary = true;
                    options.OfferOptions = false;
                }
            ),
        ];

        var route = new RecordingRoute((_, _) => throw new InvalidOperationException("The route was opened."));
        var wrong = new List<string>();
        foreach ((string start, Action<TelnetTerminalOptions> spoil) in rows)
        {
            var options = new TelnetTerminalOptions(Host) { Route = route };
            spoil(options);
            Exception? error = await Record.ExceptionAsync(() => TelnetTerminal.ConnectAsync(options, Token));
            if (
                error is not ArgumentException refused
                || refused.GetType() != typeof(ArgumentException)
                || !refused.Message.StartsWith(start, StringComparison.Ordinal)
                || refused.Message.Contains(Secret, StringComparison.Ordinal)
            )
            {
                wrong.Add($"{start} gave {error}");
            }
        }

        Assert.Empty(wrong);
        Assert.Null(route.Request);
        await Assert.ThrowsAsync<ArgumentNullException>(() => TelnetTerminal.ConnectAsync(null!, Token));
    }

    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_value_at_its_bound_is_allowed()
    {
        TimeSpan longest = TimeSpan.FromMilliseconds(uint.MaxValue - 1);
        List<Action<TelnetTerminalOptions>> rows =
        [
            options => options.Port = 1,
            options => options.Port = 65_535,
            options => options.ConnectTimeout = TimeSpan.FromTicks(1),
            options => options.ConnectTimeout = longest,
            options => options.ConnectTimeout = Timeout.InfiniteTimeSpan,
            options => options.KeepAliveInterval = TimeSpan.Zero,
            options => options.KeepAliveInterval = TimeSpan.FromTicks(1),
            options => options.KeepAliveInterval = longest,
            options => options.KeepAliveInterval = Timeout.InfiniteTimeSpan,
            options => options.TerminalType = "!",
            options => options.TerminalType = new string('~', 40),
            options => options.Size = new TerminalSize(0, 0),
            options => options.Size = new TerminalSize(65_535, 65_535, int.MaxValue, int.MaxValue),
            options => options.Environment = Variables(("EMPTY", ""), ("ODD NAME=\0", "\u0001\u00ff")),
        ];
        foreach (Action<TelnetTerminalOptions> set in rows)
        {
            await using TelnetTerminal terminal = await ConnectAsync(new TelnetServerPeer(), set);
        }
    }

    // An application may use its options for the next connect while this one is still under way.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task Changing_the_options_changes_nothing_about_a_connect_that_has_begun()
    {
        var peer = new TelnetServerPeer();
        var opened = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var route = new RecordingRoute((_, _) => opened.Task);
        var variables = new Dictionary<string, string> { ["USER"] = "joe" };
        var options = new TelnetTerminalOptions(Host)
        {
            Route = route,
            TerminalType = "vt220",
            Environment = variables,
            OfferOptions = false,
            Time = new ManualClock(),
        };
        Task<TelnetTerminal> connecting = TelnetTerminal.ConnectAsync(options, Token);
        options.Host = "other.test";
        options.TerminalType = "changed";
        options.Size = new TerminalSize(1, 1);
        options.OfferOptions = true;
        variables["USER"] = "changed";
        variables["LANG"] = "changed";
        opened.SetResult(peer.Wire.First);

        await using TelnetTerminal terminal = await connecting;
        Assert.Equal(Endpoint, route.Request!.Target);
        await peer.SendAsync("DO TTYPE, SB TTYPE SEND, DO NAWS, DO NEW-ENVIRON, SB NEW-ENVIRON SEND", Token);
        await peer.ExpectAsync("WILL TTYPE, SB TTYPE IS 'VT220', WILL NAWS, SB NAWS 0 80 0 24", Token);
        await peer.ExpectAsync("WILL NEW-ENVIRON, SB NEW-ENVIRON IS 0 'USER' 1 'joe'", Token);
    }

    [Fact(Timeout = BothTerminals.Limit)]
    public async Task The_route_is_asked_with_what_the_options_say()
    {
        var target = new RemoteEndpoint("::1", 2323);
        var progress = new RecordingProgress();
        var route = new RecordingRoute(new TelnetServerPeer().Route.OpenAsync);
        var options = new TelnetTerminalOptions(target.Host)
        {
            Port = target.Port,
            Route = route,
            Limits = new RemoteLimits { MaxProxyResponseLength = 1_000 },
            Logger = new TerminalJournal(LogLevel.Error),
            Progress = progress,
            Time = new ManualClock(),
        };
        await using TelnetTerminal terminal = await TelnetTerminal.ConnectAsync(options, Token);

        ConnectionRequest request = route.Request!;
        Assert.Equal(target, request.Target);
        Assert.Same(options.Limits, request.Limits);
        Assert.Same(options.Logger, request.Logger);
        Assert.Same(options.Time, request.Time);
        Assert.Equal([new RemoteProgress(RemotePhase.Connecting, target)], progress.Steps);
    }

    // The deadline is the connect's own: the route here looks at no token.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_connect_that_takes_too_long_is_given_up()
    {
        var clock = new ManualClock();
        var route = new HeldRoute();
        var options = new TelnetTerminalOptions(Host)
        {
            Route = route,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            Time = clock,
        };
        Task<TelnetTerminal> connecting = TelnetTerminal.ConnectAsync(options, Token);
        await route.Asked.WaitAsync(Token);
        clock.Advance(TimeSpan.FromSeconds(5));

        RemoteTimeoutException late = await Assert.ThrowsAsync<RemoteTimeoutException>(() => connecting);
        Assert.Equal(RemotePhase.Connecting, late.Phase);
        Assert.Equal(Endpoint, late.Endpoint);

        // A stream that comes after all is closed.
        var peer = new TelnetServerPeer();
        route.Open(peer.Wire.First);
        Assert.Equal(0, await peer.Wire.Second.ReadAsync(new byte[1], Token));
    }

    // In this order: RFC 1123 section 3.3.4 wants the client to be able to begin, and leaves the rest to it. The key that is
    // typed next shows that nothing else was sent.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(false, false, "")]
    [InlineData(true, false, ", WILL NEW-ENVIRON")]
    [InlineData(false, true, ", WILL BINARY, DO BINARY")]
    [InlineData(true, true, ", WILL NEW-ENVIRON, WILL BINARY, DO BINARY")]
    public async Task The_offers_go_out_ahead_of_everything_else(bool hasVariable, bool requestsBinary, string further)
    {
        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(
            peer,
            options =>
            {
                options.OfferOptions = true;
                options.RequestBinary = requestsBinary;
                options.Environment = hasVariable ? Variables(("USER", "joe")) : Variables();
            }
        );
        await terminal.WriteAsync("x"u8.ToArray(), Token);
        await peer.ExpectAsync($"{Offers}{further}, 'x'", Token);
    }

    [Fact(Timeout = BothTerminals.Limit)]
    public async Task Without_offers_nothing_is_sent_before_the_server_asks()
    {
        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(peer);
        await peer.SendAsync("DO 99, WILL 99", Token);
        await peer.ExpectAsync("WONT 99, DONT 99", Token);
    }

    [Fact(Timeout = BothTerminals.Limit)]
    public async Task The_server_is_told_what_the_options_say()
    {
        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(
            peer,
            options =>
            {
                options.TerminalType = "vt220";
                options.Size = new TerminalSize(132, 255, 1056, 688);
                options.Environment = Variables(("LANG", "C.UTF-8"), ("USER", "joe"));
                options.LineFeedAfterReturn = false;
            }
        );
        await peer.SendAsync("DO TTYPE, SB TTYPE SEND, DO NAWS, DO NEW-ENVIRON, SB NEW-ENVIRON SEND", Token);
        await peer.ExpectAsync("WILL TTYPE, SB TTYPE IS 'VT220', WILL NAWS, SB NAWS 0 132 0 255, WILL NEW-ENVIRON", Token);
        // Those that RFC 1572 names come before the others.
        await peer.ExpectAsync("SB NEW-ENVIRON IS 0 'USER' 1 'joe' 3 'LANG' 1 'C.UTF-8'", Token);

        await terminal.WriteAsync("ls\r"u8.ToArray(), Token);
        await peer.ExpectAsync(@"'ls\r\0'", Token);
    }

    // Binary holds in each direction from the moment the server agrees, and the application waits for that before it sends a line
    // of its own.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task Binary_begins_when_the_mode_says_so()
    {
        var modes = new Modes();
        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(
            peer,
            options =>
            {
                options.OfferOptions = true;
                options.RequestBinary = true;
            }
        );
        terminal.ModeChanged += modes.Add;
        await terminal.WriteAsync("a\r"u8.ToArray(), Token);
        await peer.ExpectAsync(Offers + @", WILL BINARY, DO BINARY, 'a\r\n'", Token);

        await peer.SendAsync(@"'\r\0', DO BINARY", Token);
        Assert.Equal(new TelnetMode { BinaryToServer = true }, await modes.NextAsync(Token));
        await terminal.WriteAsync("b\r"u8.ToArray(), Token);
        await peer.ExpectAsync(@"'b\r'", Token);

        await peer.SendAsync(@"'\r\0', WILL BINARY", Token);
        Assert.Equal(new TelnetMode { BinaryToServer = true, BinaryToClient = true }, await modes.NextAsync(Token));
        await peer.SendAsync(@"'\r\0'", Token);
        peer.End();
        Assert.Equal("\r\r\r\0", Encoding.ASCII.GetString(await BothTerminals.ReadToEndAsync(terminal)));
    }

    // IAC and 243 (RFC 854). The protocol has no place for the length.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_break_is_sent_whatever_its_length()
    {
        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(peer);
        foreach (TimeSpan duration in new[] { TimeSpan.Zero, TimeSpan.FromMilliseconds(500), TimeSpan.MaxValue })
        {
            Assert.True(await terminal.SendBreakAsync(duration, Token));
            await peer.ExpectAsync("#FFF3", Token);
        }

        ArgumentOutOfRangeException refused = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            terminal.SendBreakAsync(TimeSpan.FromTicks(-1), Token).AsTask()
        );
        Assert.Equal("duration", refused.ParamName);
        await terminal.WriteAsync("x"u8.ToArray(), Token);
        await peer.ExpectAsync("'x'", Token);
    }

    // The numbers of RFC 854, and nothing behind any of them. After an interrupt or an abort RFC 1123 advises a data mark as
    // urgent data, which this client leaves out.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task Each_command_is_sent_by_its_number_and_alone()
    {
        (TelnetCommand Command, string Sent)[] rows =
        [
            (TelnetCommand.NoOperation, "#FFF1"),
            (TelnetCommand.InterruptProcess, "#FFF4"),
            (TelnetCommand.AbortOutput, "#FFF5"),
            (TelnetCommand.AreYouThere, "#FFF6"),
            (TelnetCommand.EraseCharacter, "#FFF7"),
            (TelnetCommand.EraseLine, "#FFF8"),
        ];
        Assert.Equal(Enum.GetValues<TelnetCommand>(), rows.Select(static row => row.Command));
        Assert.Equal(default(TelnetCommand), TelnetCommand.NoOperation);

        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(peer);
        foreach ((TelnetCommand command, string sent) in rows)
        {
            await terminal.SendCommandAsync(command, Token);
            await terminal.WriteAsync("x"u8.ToArray(), Token);
            await peer.ExpectAsync($"{sent}, 'x'", Token);
        }

        foreach (int number in new[] { -1, rows.Length })
        {
            ArgumentOutOfRangeException refused = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                terminal.SendCommandAsync((TelnetCommand)number, Token).AsTask()
            );
            Assert.Equal("command", refused.ParamName);
        }

        var cancelled = new CancellationToken(canceled: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            terminal.SendCommandAsync(TelnetCommand.AreYouThere, cancelled).AsTask()
        );
        await terminal.WriteAsync("y"u8.ToArray(), Token);
        await peer.ExpectAsync("'y'", Token);
    }

    // RFC 1073: only a server that has asked gets a size, and at first the one that holds then.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_size_is_sent_once_the_server_wants_it_and_at_each_change()
    {
        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(peer);
        await terminal.ResizeAsync(new TerminalSize(100, 30), Token);
        await terminal.WriteAsync("x"u8.ToArray(), Token);
        await peer.SendAsync("DO NAWS", Token);
        await peer.ExpectAsync("'x', WILL NAWS, SB NAWS 0 100 0 30", Token);

        await terminal.ResizeAsync(new TerminalSize(65_535, 0, 7, 7), Token);
        await peer.ExpectAsync("SB NAWS 255 255 0 0", Token);

        TerminalSize[] bad = [new(-1, 24), new(65_536, 24), new(80, -1), new(80, 65_536), new(80, 24, -1), new(80, 24, 0, -1)];
        foreach (TerminalSize size in bad)
        {
            ArgumentOutOfRangeException refused = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                terminal.ResizeAsync(size, Token).AsTask()
            );
            Assert.Equal("size", refused.ParamName);
        }

        await peer.SendAsync("DONT NAWS", Token);
        await peer.ExpectAsync("WONT NAWS", Token);
        await terminal.ResizeAsync(new TerminalSize(120, 40), Token);
        await peer.SendAsync("DO NAWS", Token);
        await peer.ExpectAsync("WILL NAWS, SB NAWS 0 120 0 40", Token);
    }

    // While a slow server holds up a paste the user turns the window, interrupts and breaks. Each of these stands whole between
    // two pieces of the paste, behind no more than the buffers had taken by then, and in the order of the calls.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task Sizes_and_commands_do_not_wait_for_a_write_that_does()
    {
        byte[] paste = BothTerminals.Text(1_000_000);
        byte[][] passed = [.. new[] { "SB NAWS 0 100 0 30", "IP", "BRK" }.Select(TelnetScript.Parse)];
        var peer = new TelnetServerPeer(capacity: 16_384);
        await using TelnetTerminal terminal = await ConnectAsync(peer);
        await peer.SendAsync("DO NAWS", Token);
        await peer.ExpectAsync("WILL NAWS, SB NAWS 0 80 0 24", Token);

        Task pasting = terminal.WriteAsync(paste, Token).AsTask();
        await terminal.ResizeAsync(new TerminalSize(100, 30), Token);
        await terminal.SendCommandAsync(TelnetCommand.InterruptProcess, Token);
        await terminal.SendBreakAsync(TimeSpan.Zero, Token);
        Assert.False(pasting.IsCompleted);

        byte[] received = new byte[paste.Length + passed.Sum(static command => command.Length)];
        await peer.Wire.Second.ReadExactlyAsync(received, Token);
        await pasting;
        List<byte> rest = [.. received];
        int last = 0;
        foreach (byte[] command in passed)
        {
            int start = CollectionsMarshal.AsSpan(rest).IndexOf(command);
            Assert.InRange(start, last, 150_000);
            rest.RemoveRange(start, command.Length);
            last = start;
        }

        Assert.Equal(paste, rest.ToArray());
    }

    // One call for all that came together, none for what was taken back at once, and the text of the same read is there. The
    // answer to each part shows that it was read before the next one is sent.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_new_mode_is_told_of_once_a_read()
    {
        var modes = new Modes();
        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(peer);
        terminal.ModeChanged += modes.Add;
        Assert.Equal(new TelnetMode(), terminal.Mode);

        await peer.SendAsync("WILL ECHO, WILL SGA", Token);
        await peer.ExpectAsync("DO ECHO, DO SGA", Token);
        await peer.SendAsync("WONT ECHO, WILL ECHO, DO BINARY, DONT BINARY", Token);
        await peer.ExpectAsync("DONT ECHO, DO ECHO, WILL BINARY, WONT BINARY", Token);
        await peer.SendAsync("DO TTYPE", Token);
        await peer.ExpectAsync("WILL TTYPE", Token);
        await peer.SendAsync("WONT ECHO", Token);
        await peer.ExpectAsync("DONT ECHO", Token);

        // The loop has done with all of them when it has read this one.
        await peer.SendAsync("'.'", Token);
        Assert.Equal(".", await BothTerminals.ReadTextAsync(terminal, 1));
        TelnetMode[] expected = [new() { ServerEchoes = true, CharacterAtATime = true }, new() { CharacterAtATime = true }];
        Assert.Equal(expected, modes.Told);

        // It says so as long as somebody holds the terminal.
        await terminal.DisposeAsync();
        Assert.Equal(expected[1], terminal.Mode);
        Assert.Equal(expected, modes.Told);
    }

    [Fact(Timeout = BothTerminals.Limit)]
    public async Task When_a_new_mode_is_told_of_it_holds_and_its_text_can_be_read()
    {
        CancellationToken token = Token;
        var seen = new TaskCompletionSource<(TelnetMode Told, TelnetMode Current, string Text)>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(peer);
        terminal.ModeChanged += (sender, change) =>
        {
            byte[] buffer = new byte[32];
            var told = (TelnetTerminal)sender!;
            Task<int> read = told.ReadAsync(buffer, token).AsTask();
            string text = read.IsCompletedSuccessfully ? Encoding.ASCII.GetString(buffer, 0, read.Result) : "nothing yet";
            seen.TrySetResult((change.Mode, told.Mode, text));
        };
        await peer.SendAsync("'Password: ', WILL ECHO", Token);
        var echo = new TelnetMode { ServerEchoes = true };
        Assert.Equal((echo, echo, "Password: "), await seen.Task.WaitAsync(Token));
    }

    // A logger holds the receive loop at one of the lines about the read that brought the new mode, for longer than the disposal
    // waits.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData("Received from host.test:23: WILL ECHO")]
    [InlineData("The mode of the session with host.test:23")]
    public async Task No_new_mode_is_told_of_once_a_disposal_has_ended(string line)
    {
        var clock = new ManualClock();
        var modes = new Modes();
        using var logger = new HoldingLogger(line);
        var peer = new TelnetServerPeer();
        TelnetTerminal terminal = await ConnectAsync(
            peer,
            options =>
            {
                options.Logger = logger;
                options.Time = clock;
            }
        );
        terminal.ModeChanged += modes.Add;
        await peer.SendAsync("WILL ECHO", Token);
        await logger.Held.WaitAsync(Token);

        Task disposing = terminal.DisposeAsync().AsTask();
        while (!disposing.IsCompleted)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(1, Token);
        }

        TelnetMode[] told = modes.Told;
        logger.Release();
        await Task.Delay(20, Token);
        Assert.Equal(told, modes.Told);
    }

    // The first handler holds the receive loop for longer than the disposal waits, and the second one has not begun by then.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task No_handler_begins_once_a_disposal_has_ended()
    {
        var clock = new ManualClock();
        var modes = new Modes();
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var journal = new TerminalJournal(LogLevel.Debug);
        using var release = new ManualResetEventSlim();
        var peer = new TelnetServerPeer();
        TelnetTerminal terminal = await ConnectAsync(
            peer,
            options =>
            {
                options.Logger = journal;
                options.Time = clock;
            }
        );
        terminal.ModeChanged += (_, _) =>
        {
            held.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(20));
        };
        terminal.ModeChanged += modes.Add;
        await peer.SendAsync("WILL ECHO", Token);
        await held.Task.WaitAsync(Token);

        Task disposing = terminal.DisposeAsync().AsTask();
        while (!disposing.IsCompleted)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(1, Token);
        }

        // The line about the new mode comes behind the handlers.
        release.Set();
        while (
            !journal.At(LogLevel.Debug).Any(static line => line.StartsWith("The mode of the session", StringComparison.Ordinal))
        )
        {
            await Task.Delay(1, Token);
        }

        Assert.Empty(modes.Told);
    }

    // One profile in two tabs. The one whose server asks for a password hides what is typed, and the other one hears nothing.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task Two_sessions_of_one_options_object_hear_their_own_mode_alone()
    {
        var peers = new Queue<TelnetServerPeer>([new TelnetServerPeer(), new TelnetServerPeer()]);
        TelnetServerPeer[] servers = [.. peers];
        var options = new TelnetTerminalOptions(Host) { OfferOptions = false, Time = new ManualClock() };
        options.Route = peers.Dequeue().Route;
        await using TelnetTerminal first = await TelnetTerminal.ConnectAsync(options, Token);
        options.Route = peers.Dequeue().Route;
        await using TelnetTerminal second = await TelnetTerminal.ConnectAsync(options, Token);
        Modes[] modes = [new(), new()];
        first.ModeChanged += modes[0].Add;
        second.ModeChanged += modes[1].Add;

        await servers[0].SendAsync("WILL ECHO, '.'", Token);
        await servers[1].SendAsync("WILL SGA, '.'", Token);
        Assert.Equal(new TelnetMode { ServerEchoes = true }, await modes[0].NextAsync(Token));
        Assert.Equal(new TelnetMode { CharacterAtATime = true }, await modes[1].NextAsync(Token));
        Assert.Equal(".", await BothTerminals.ReadTextAsync(first, 1));
        Assert.Equal(".", await BothTerminals.ReadTextAsync(second, 1));
        Assert.Single(modes[0].Told);
        Assert.Single(modes[1].Told);
    }

    // The loop has done with the change before anybody listens. It is not told again, and Mode has it.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_mode_from_before_the_handler_is_read_and_not_told()
    {
        var modes = new Modes();
        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(peer);
        await peer.SendAsync("WILL ECHO", Token);
        await peer.ExpectAsync("DO ECHO", Token);
        await peer.SendAsync("'.'", Token);
        Assert.Equal(".", await BothTerminals.ReadTextAsync(terminal, 1));

        terminal.ModeChanged += modes.Add;
        Assert.Equal(new TelnetMode { ServerEchoes = true }, terminal.Mode);
        await peer.SendAsync("DO TTYPE, '.'", Token);
        await peer.ExpectAsync("WILL TTYPE", Token);
        Assert.Equal(".", await BothTerminals.ReadTextAsync(terminal, 1));
        await terminal.DisposeAsync();
        Assert.Empty(modes.Told);
    }

    // The server spoke before the connect was over, so the change may come before the handler or behind it. Who adds the handler
    // first and reads the mode then has it in either case. What is read may stand between the two options, and the event for the
    // whole comes then.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task No_new_mode_is_missed_while_the_connect_returns()
    {
        var modes = new Modes();
        var peer = new TelnetServerPeer();
        await peer.SendAsync("WILL ECHO, WILL SGA", Token);
        await using TelnetTerminal terminal = await ConnectAsync(peer);
        terminal.ModeChanged += modes.Add;
        var agreed = new TelnetMode { ServerEchoes = true, CharacterAtATime = true };
        TelnetMode mode = terminal.Mode;
        while (mode != agreed)
        {
            mode = await modes.NextAsync(Token);
        }

        Assert.Equal(agreed, mode);
    }

    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_callback_that_throws_is_logged_and_the_session_goes_on()
    {
        var modes = new Modes();
        var journal = new TerminalJournal(LogLevel.Warning);
        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(peer, options => options.Logger = journal);
        terminal.ModeChanged += static (_, _) => throw new InvalidOperationException("The screen is gone.");
        terminal.ModeChanged += modes.Add;
        await peer.SendAsync("WILL ECHO, 'one'", Token);
        await peer.ExpectAsync("DO ECHO", Token);
        await peer.SendAsync("WONT ECHO, 'two'", Token);
        await peer.ExpectAsync("DONT ECHO", Token);

        // The loop has done with both of them when it has read the last one.
        await peer.SendAsync("'.'", Token);
        Assert.Equal("onetwo.", await BothTerminals.ReadTextAsync(terminal, 7));
        Assert.Equal([new TelnetMode { ServerEchoes = true }, new TelnetMode()], modes.Told);
        string[] lines = journal.At(LogLevel.Warning);
        Assert.Equal(2, lines.Length);
        Assert.All(
            lines,
            static line =>
                Assert.StartsWith(
                    "A handler of ModeChanged for the session with host.test:23 has thrown. The session goes on."
                        + " System.InvalidOperationException: The screen is gone.",
                    line,
                    StringComparison.Ordinal
                )
        );
    }

    // On the loop that the disposal waits for, so it only must not wait for the disposal.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_callback_may_dispose_the_terminal()
    {
        var disposing = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        var peer = new TelnetServerPeer();
        TelnetTerminal terminal = await ConnectAsync(peer);
        terminal.ModeChanged += (_, _) => disposing.TrySetResult(terminal.DisposeAsync().AsTask());
        await peer.SendAsync("WILL ECHO", Token);
        await (await disposing.Task.WaitAsync(Token)).WaitAsync(Token);
        Assert.Equal(new TerminalExit(), await terminal.Completion);
    }

    // The option's byte counts, so 63 bytes behind it are the most here. The text before the breach came in the same read.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_sub_negotiation_over_the_limit_ends_the_session_behind_the_text_before_it()
    {
        var journal = new TerminalJournal(LogLevel.Warning);
        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(
            peer,
            options =>
            {
                options.Limits = new RemoteLimits { MaxSubnegotiationLength = 64 };
                options.Logger = journal;
            }
        );
        string most = new('x', 63);
        await peer.SendAsync($"SB 99 '{most}', 'before', SB 99 '{most}x', 'behind'", Token);

        Assert.Equal("before", await BothTerminals.ReadTextAsync(terminal, 6));
        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() =>
            terminal.ReadAsync(new byte[8], Token).AsTask()
        );
        Assert.Equal(nameof(RemoteLimits.MaxSubnegotiationLength), breach.Limit);
        Assert.Contains("MaxSubnegotiationLength is 64", breach.Message, StringComparison.Ordinal);
        Assert.Equal(Endpoint, breach.Endpoint);
        Assert.False(breach.IsTransient);
        Assert.Same(breach, await Record.ExceptionAsync(() => terminal.Completion.WaitAsync(Token)));
        Assert.Same(breach, await Record.ExceptionAsync(() => terminal.WriteAsync(new byte[1], Token).AsTask()));
        Assert.Contains("MaxSubnegotiationLength is 64", Assert.Single(journal.Lines), StringComparison.Ordinal);
    }

    // It asks 1,100 times and reads nothing. The duplex takes the first five answers, and all the others wait here.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_server_that_asks_and_does_not_read_is_cut_off()
    {
        var peer = new TelnetServerPeer(capacity: 16);
        await using TelnetTerminal terminal = await ConnectAsync(peer);
        Task asking = peer.SendAsync(Repeated("DO 99", 1_100), Token);

        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() =>
            terminal.Completion.WaitAsync(Token)
        );
        Assert.Equal(nameof(RemoteLimits.MaxPendingReplies), breach.Limit);
        Assert.Contains("MaxPendingReplies is 1024", breach.Message, StringComparison.Ordinal);
        Assert.Equal(Endpoint, breach.Endpoint);
        await asking.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    // Only what waits counts. This one asks ten times as often as the limit is and reads what it gets: no more than the answers
    // of two rounds are ever here, those whose write is just ending included.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_server_that_reads_its_answers_may_ask_without_end()
    {
        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(
            peer,
            options => options.Limits = new RemoteLimits { MaxPendingReplies = 100 }
        );
        for (int round = 0; round < 20; round++)
        {
            await peer.SendAsync(Repeated("DO 99", 50), Token);
            await peer.ExpectAsync(Repeated("WONT 99", 50), Token);
        }
    }

    // A connection may end at any byte, also inside a command, of which nothing is shown then.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData("#FF")]
    [InlineData("#FFFD")]
    [InlineData("#FFFA1801")]
    [InlineData("#FFFA1801FF")]
    public async Task A_command_that_the_end_cut_off_is_dropped(string cut)
    {
        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(peer);
        await peer.SendAsync($"'bye', {cut}", Token);
        peer.End();
        Assert.Equal("bye", Encoding.ASCII.GetString(await BothTerminals.ReadToEndAsync(terminal)));
        Assert.Equal(new TerminalExit(), await terminal.Completion.WaitAsync(Token));
    }

    // What the two sides negotiate, at the level of a phase and in the order in which it happened. A sub-negotiation shows by its
    // length alone.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task The_negotiation_the_mode_and_the_sizes_are_logged()
    {
        var journal = new TerminalJournal(LogLevel.Trace);
        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(
            peer,
            options =>
            {
                options.OfferOptions = true;
                options.Logger = journal;
            }
        );
        await peer.ExpectAsync(Offers, Token);
        await peer.SendAsync("WILL ECHO, DO NAWS, DO 99, GA, #FF0D, SB TTYPE SEND", Token);
        await peer.ExpectAsync("SB NAWS 0 80 0 24, WONT 99, SB TTYPE IS 'XTERM-256COLOR'", Token);
        await peer.SendAsync("'.'", Token);
        await BothTerminals.ReadTextAsync(terminal, 1);
        await terminal.ResizeAsync(new TerminalSize(1_000, 30), Token);
        await terminal.SendBreakAsync(TimeSpan.Zero, Token);
        await terminal.SendCommandAsync(TelnetCommand.AreYouThere, Token);

        string[] negotiated =
        [
            "Sent to host.test:23: DO SGA.",
            "Sent to host.test:23: WILL SGA.",
            "Sent to host.test:23: DO ECHO.",
            "Sent to host.test:23: WILL NAWS.",
            "Sent to host.test:23: WILL TTYPE.",
            "Sent to host.test:23: WILL TSPEED.",
            "Received from host.test:23: WILL ECHO.",
            "Received from host.test:23: DO NAWS.",
            "Sent to host.test:23: SB NAWS of length 4.",
            "Received from host.test:23: DO 99.",
            "Sent to host.test:23: WONT 99.",
            "Received from host.test:23: SB TTYPE of length 1.",
            "Sent to host.test:23: SB TTYPE of length 15.",
            "The mode of the session with host.test:23 is now: the server echoes, a line at a time, text to the server,"
                + " text to the client.",
            "The terminal of the session with host.test:23 is now 1000 x 30.",
        ];
        Assert.Equal(negotiated, journal.At(LogLevel.Debug));

        // The others are among the lengths of the reads and writes, in whatever order the threads made of them.
        string[] traced = journal.At(LogLevel.Trace);
        Assert.Contains("Received from host.test:23: GA.", traced);
        Assert.Contains("Received from host.test:23: 13.", traced);
        Assert.Contains("Sent to host.test:23: BRK.", traced);
        Assert.Contains("Sent to host.test:23: AYT.", traced);
        Assert.Contains("Connected to host.test:23 over Telnet; the session is not encrypted.", journal.At(LogLevel.Information));
    }

    // Trace is the level that somebody turns on for a support case and sends around.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task No_line_of_the_log_holds_anything_of_the_session()
    {
        var journal = new TerminalJournal(LogLevel.Trace);
        var peer = new TelnetServerPeer();
        TelnetTerminal terminal = await ConnectAsync(
            peer,
            options =>
            {
                options.Environment = Variables(("VARNAME", "varvalue"));
                options.TerminalType = "termtype";
                options.Logger = journal;
            }
        );
        await peer.SendAsync("DO NEW-ENVIRON, SB NEW-ENVIRON SEND 3 'askedname', DO TTYPE, SB TTYPE SEND", Token);
        await peer.ExpectAsync("WILL NEW-ENVIRON, SB NEW-ENVIRON IS 3 'askedname', WILL TTYPE, SB TTYPE IS 'TERMTYPE'", Token);
        await peer.SendAsync("SB NEW-ENVIRON SEND, SB 99 'contents', 'shown'", Token);
        await peer.ExpectAsync("SB NEW-ENVIRON IS 3 'VARNAME' 1 'varvalue'", Token);
        await terminal.WriteAsync("typed\r"u8.ToArray(), Token);
        await peer.ExpectAsync(@"'typed\r\n'", Token);
        Assert.Equal("shown", await BothTerminals.ReadTextAsync(terminal, 5));
        peer.End();
        await terminal.Completion.WaitAsync(Token);
        await terminal.DisposeAsync();

        string log = string.Join('\n', journal.Lines);
        string[] secrets = ["VARNAME", "varvalue", "askedname", "termtype", "contents", "shown", "typed"];
        Assert.Empty(secrets.Where(secret => log.Contains(secret, StringComparison.OrdinalIgnoreCase)));
        Assert.NotEmpty(journal.At(LogLevel.Trace));
    }

    // What nobody will read is not written down either.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task A_logger_gets_no_line_below_its_level()
    {
        var journal = new TerminalJournal(LogLevel.Information);
        var peer = new TelnetServerPeer();
        TelnetTerminal terminal = await ConnectAsync(
            peer,
            options =>
            {
                options.OfferOptions = true;
                options.Logger = journal;
            }
        );
        await peer.SendAsync("WILL ECHO, GA, DO 99", Token);
        await peer.ExpectAsync($"{Offers}, WONT 99", Token);
        await terminal.ResizeAsync(new TerminalSize(100, 30), Token);
        await terminal.SendBreakAsync(TimeSpan.Zero, Token);
        await terminal.DisposeAsync();

        // That it was connected, and that it has ended.
        Assert.Equal(2, journal.Lines.Length);
        Assert.Equal(journal.Lines, journal.At(LogLevel.Information));
    }

    // An application may change the level of its logger while a session runs. What nobody wanted to know meanwhile is not kept
    // for later, or a server could fill the memory with it.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task What_was_exchanged_below_the_level_is_forgotten()
    {
        var journal = new TerminalJournal(LogLevel.Debug);
        var peer = new TelnetServerPeer();
        await using TelnetTerminal terminal = await ConnectAsync(peer, options => options.Logger = journal);
        journal.Lowest = LogLevel.Information;
        await ExchangeAsync(98);
        journal.Lowest = LogLevel.Debug;
        await ExchangeAsync(99);

        Assert.Equal(["Received from host.test:23: DO 99.", "Sent to host.test:23: WONT 99."], journal.At(LogLevel.Debug));

        // The loop has done with the command when the text of the next read is there.
        async Task ExchangeAsync(int option)
        {
            await peer.SendAsync($"DO {option}", Token);
            await peer.ExpectAsync($"WONT {option}", Token);
            await peer.SendAsync("'.'", Token);
            Assert.Equal(".", await BothTerminals.ReadTextAsync(terminal, 1));
        }
    }

    // Without offers and with a clock that stands, unless the test says something else.
    private static Task<TelnetTerminal> ConnectAsync(TelnetServerPeer peer, Action<TelnetTerminalOptions>? set = null)
    {
        var options = new TelnetTerminalOptions(Host)
        {
            Route = peer.Route,
            OfferOptions = false,
            Time = new ManualClock(),
        };
        set?.Invoke(options);
        return TelnetTerminal.ConnectAsync(options, Token);
    }

    private static Dictionary<string, string> Variables(params (string Name, string Value)[] variables) =>
        variables.ToDictionary(static variable => variable.Name, static variable => variable.Value);

    private static string Repeated(string item, int count) => string.Join(", ", Enumerable.Repeat(item, count));

    // What ModeChanged was told, in its order.
    private sealed class Modes
    {
        private readonly ConcurrentQueue<TelnetMode> _told = new();
        private readonly Channel<TelnetMode> _news = Channel.CreateUnbounded<TelnetMode>();

        public TelnetMode[] Told => [.. _told];

        public void Add(object? sender, TelnetModeEventArgs change)
        {
            _told.Enqueue(change.Mode);
            _news.Writer.TryWrite(change.Mode);
        }

        // Each of them once, waiting for one that has not come yet.
        public ValueTask<TelnetMode> NextAsync(CancellationToken cancellationToken) => _news.Reader.ReadAsync(cancellationToken);
    }
}
