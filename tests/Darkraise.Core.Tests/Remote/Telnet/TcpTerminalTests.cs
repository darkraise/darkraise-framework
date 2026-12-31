using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Telnet;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Telnet;

// The raw TCP terminal from its options to its end, over a wire in memory whose clock stands. TerminalSocketTests has what needs
// a socket, and TerminalChannelRulesTests what both terminals have in common.
public sealed class TcpTerminalTests
{
    private const int Limit = 30_000;
    private const string Host = "host.test";

    private static readonly RemoteEndpoint Endpoint = new(Host, 7_001);
    private static readonly RemoteEndpoint Proxy = new("proxy.test", 1_080);

    // Each option that is a time, and whether zero is one of its values.
    private static readonly (string Name, bool AllowsZero, Action<TcpTerminalOptions, TimeSpan> Set)[] Times =
    [
        ("ConnectTimeout", false, (options, value) => options.ConnectTimeout = value),
        ("KeepAliveInterval", true, (options, value) => options.KeepAliveInterval = value),
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Options_begin_with_their_defaults()
    {
        var options = new TcpTerminalOptions("example.org", 2_001);

        Assert.Equal("example.org", options.Host);
        Assert.Equal(2_001, options.Port);
        Assert.Same(ConnectionRoute.Direct, options.Route);
        Assert.Equal(TimeSpan.FromSeconds(30), options.ConnectTimeout);
        Assert.Equal(TimeSpan.FromSeconds(30), options.KeepAliveInterval);
        Assert.Same(RemoteLimits.Default, options.Limits);
        Assert.Null(options.Logger);
        Assert.Null(options.Progress);
        Assert.Same(TimeProvider.System, options.Time);
        Assert.Equal("host", Assert.Throws<ArgumentNullException>(() => new TcpTerminalOptions(null!, 1)).ParamName);
    }

    // The message starts with the option and its value, and the route was never asked for anything.
    [Fact(Timeout = Limit)]
    public async Task A_bad_value_is_named_before_anything_is_opened()
    {
        List<(string Start, Action<TcpTerminalOptions> Spoil)> rows =
        [
            ("Host is null;", options => options.Host = null!),
            ("Host is empty;", options => options.Host = ""),
            ("Host is a b;", options => options.Host = "a b"),
            ("Host is a\\r\\nb;", options => options.Host = "a\r\nb"),
            ("Host is [::1]:23;", options => options.Host = "[::1]:23"),
            ("Port is 0;", options => options.Port = 0),
            ("Port is -1;", options => options.Port = -1),
            ("Port is 65536;", options => options.Port = 65_536),
            ("Route is null;", options => options.Route = null!),
            ("Limits is null;", options => options.Limits = null!),
        ];
        foreach ((string name, bool allowsZero, Action<TcpTerminalOptions, TimeSpan> set) in Times)
        {
            rows.Add(($"{name} is -00:00:01;", options => set(options, TimeSpan.FromSeconds(-1))));
            rows.Add(($"{name} is 49.17:02:47.2950000;", options => set(options, TimeSpan.FromMilliseconds(uint.MaxValue))));
            if (!allowsZero)
            {
                rows.Add(($"{name} is 00:00:00;", options => set(options, TimeSpan.Zero)));
            }
        }

        var route = new StreamRoute(new MemoryStream());
        var wrong = new List<string>();
        foreach ((string start, Action<TcpTerminalOptions> spoil) in rows)
        {
            TcpTerminalOptions options = OptionsFor(route);
            spoil(options);
            Exception? error = await Record.ExceptionAsync(() => TcpTerminal.ConnectAsync(options, Token));
            if (
                error is not ArgumentException refused
                || refused.GetType() != typeof(ArgumentException)
                || !refused.Message.StartsWith(start, StringComparison.Ordinal)
            )
            {
                wrong.Add($"{start} gave {error}");
            }
        }

        Assert.Empty(wrong);
        Assert.Null(route.Request);
        ArgumentNullException missing = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            TcpTerminal.ConnectAsync(null!, Token)
        );
        Assert.Equal("options", missing.ParamName);
    }

    // The outermost value of every range passes the check, which shows in the route being asked.
    [Fact(Timeout = Limit)]
    public async Task A_value_at_its_bound_is_allowed()
    {
        List<Action<TcpTerminalOptions>> rows =
        [
            options => options.Port = 1,
            options => options.Port = 65_535,
            options => options.Host = "[::1]",
            options => options.KeepAliveInterval = TimeSpan.Zero,
        ];
        foreach ((_, _, Action<TcpTerminalOptions, TimeSpan> set) in Times)
        {
            rows.Add(options => set(options, TimeSpan.FromTicks(1)));
            rows.Add(options => set(options, TimeSpan.FromMilliseconds(uint.MaxValue - 1)));
            rows.Add(options => set(options, Timeout.InfiniteTimeSpan));
        }

        var reached = new InvalidOperationException("The route was asked.");
        var route = new RecordingRoute((_, _) => throw reached);
        for (int i = 0; i < rows.Count; i++)
        {
            TcpTerminalOptions options = OptionsFor(route);
            rows[i](options);
            Exception? error = await Record.ExceptionAsync(() => TcpTerminal.ConnectAsync(options, Token));
            Assert.True(ReferenceEquals(reached, error), $"Row {i} gave {error}");
        }
    }

    [Fact(Timeout = Limit)]
    public async Task The_route_gets_what_the_connect_goes_by_and_its_phases_are_reported()
    {
        var wire = new MemoryDuplex();
        var progress = new RecordingProgress();
        var route = new RecordingRoute(
            (request, _) =>
            {
                request.Enter(RemotePhase.Resolving, Endpoint);
                request.Enter(RemotePhase.Connecting, Endpoint);
                return Task.FromResult<Stream>(wire.First);
            }
        );
        TcpTerminalOptions options = OptionsFor(route);
        options.Limits = new RemoteLimits { MaxProxyResponseLength = 1_000 };
        options.Logger = new TerminalJournal(LogLevel.Trace);
        options.Progress = progress;

        await using TcpTerminal terminal = await TcpTerminal.ConnectAsync(options, Token);

        ConnectionRequest request = route.Request!;
        Assert.Equal(Endpoint, request.Target);
        Assert.Same(options.Limits, request.Limits);
        Assert.Same(options.Logger, request.Logger);
        Assert.Same(options.Time, request.Time);
        Assert.NotNull(request.Deadline);
        Assert.Equal(
            [new RemoteProgress(RemotePhase.Resolving, Endpoint), new RemoteProgress(RemotePhase.Connecting, Endpoint)],
            progress.Steps
        );
    }

    // The connect goes by a copy, so an application may use one object again and again, also while a connect is under way.
    [Fact(Timeout = Limit)]
    public async Task Changing_the_options_changes_nothing_about_a_connect_that_has_begun()
    {
        var wire = new MemoryDuplex();
        var opened = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var route = new RecordingRoute((_, _) => opened.Task);
        var journal = new TerminalJournal(LogLevel.Information);
        TcpTerminalOptions options = OptionsFor(route);
        options.Logger = journal;
        Task<TcpTerminal> connecting = TcpTerminal.ConnectAsync(options, Token);
        options.Host = "other.test";
        options.Port = 1;
        options.Limits = null!;
        options.Logger = null;
        options.Time = null!;
        opened.SetResult(wire.First);

        await using TcpTerminal terminal = await connecting;
        Assert.Equal(Endpoint, route.Request!.Target);
        Assert.Equal([$"Connected to {Endpoint} over raw TCP; the session is not encrypted."], journal.Lines);
    }

    // The route here looks at no token, as one of the application's own may.
    [Fact(Timeout = Limit)]
    public async Task A_connect_that_takes_too_long_is_a_timeout_in_the_phase_the_route_was_in()
    {
        var clock = new ManualClock();
        var route = new HeldRoute();
        TcpTerminalOptions options = OptionsFor(route);
        options.Time = clock;
        options.ConnectTimeout = TimeSpan.FromSeconds(5);
        Task<TcpTerminal> connecting = TcpTerminal.ConnectAsync(options, Token);
        ConnectionRequest request = await route.Asked.WaitAsync(Token);
        request.Progress!.Report(new RemoteProgress(RemotePhase.ProxyHandshake, Proxy));
        clock.Advance(TimeSpan.FromMilliseconds(4_999));
        Assert.False(connecting.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));

        RemoteTimeoutException late = await Assert.ThrowsAsync<RemoteTimeoutException>(() => connecting.WaitAsync(Token));
        Assert.Equal(RemotePhase.ProxyHandshake, late.Phase);
        Assert.Equal(Proxy, late.Endpoint);

        // A stream that comes when nobody waits any more is closed.
        var wire = new MemoryDuplex();
        route.Open(wire.First);
        Assert.Equal(0, await wire.Second.ReadAsync(new byte[1], Token));
    }

    [Fact(Timeout = Limit)]
    public async Task A_connect_can_be_cancelled_and_a_route_may_fail()
    {
        using var source = new CancellationTokenSource();
        var route = new HeldRoute();
        Task<TcpTerminal> connecting = TcpTerminal.ConnectAsync(OptionsFor(route), source.Token);
        await route.Asked.WaitAsync(Token);
        await source.CancelAsync();
        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            connecting.WaitAsync(Token)
        );
        Assert.Equal(source.Token, cancelled.CancellationToken);

        var refused = new RemoteConnectionException("The proxy refused.", isTransient: false, Proxy);
        var failing = new RecordingRoute((_, _) => Task.FromException<Stream>(refused));
        Assert.Same(refused, await Record.ExceptionAsync(() => TcpTerminal.ConnectAsync(OptionsFor(failing), Token)));
    }

    // All 256 of them: there is no protocol whose commands or line ends could change one.
    [Fact(Timeout = Limit)]
    public async Task Every_byte_goes_through_as_it_is()
    {
        byte[] bytes = [.. Enumerable.Range(0, 256).Select(static value => (byte)value), .. "\r\n\r\0\r"u8, 255, 255, 240];
        var wire = new MemoryDuplex();
        await using TcpTerminal terminal = await TcpTerminal.ConnectAsync(OptionsFor(new StreamRoute(wire.First)), Token);

        await terminal.WriteAsync(bytes, Token);
        byte[] heard = new byte[bytes.Length];
        await wire.Second.ReadExactlyAsync(heard, Token);
        Assert.Equal(bytes, heard);

        await wire.Second.WriteAsync(bytes, Token);
        wire.Second.EndWriting();
        Assert.Equal(bytes, await ReadToEndAsync(terminal));
    }

    // Nothing is on the wire that the application did not write, not even at the start.
    [Fact(Timeout = Limit)]
    public async Task A_size_and_a_break_send_nothing()
    {
        var wire = new MemoryDuplex();
        await using TcpTerminal terminal = await TcpTerminal.ConnectAsync(OptionsFor(new StreamRoute(wire.First)), Token);

        await terminal.ResizeAsync(new TerminalSize(120, 40), Token);
        await terminal.ResizeAsync(new TerminalSize(65_535, 0, 1, 0), Token);
        Assert.False(await terminal.SendBreakAsync(TimeSpan.FromMilliseconds(500), Token));
        Assert.False(await terminal.SendBreakAsync(TimeSpan.Zero, Token));
        await terminal.WriteAsync("x"u8.ToArray(), Token);

        byte[] heard = new byte[16];
        Assert.Equal(1, await wire.Second.ReadAsync(heard, Token));
        Assert.Equal((byte)'x', heard[0]);
    }

    [Fact(Timeout = Limit)]
    public async Task A_size_or_a_length_that_there_cannot_be_is_refused()
    {
        var wire = new MemoryDuplex();
        await using TcpTerminal terminal = await TcpTerminal.ConnectAsync(OptionsFor(new StreamRoute(wire.First)), Token);
        TerminalSize[] sizes = [new(-1, 24), new(65_536, 24), new(80, -1), new(80, 65_536), new(80, 24, -1), new(80, 24, 0, -1)];
        foreach (TerminalSize size in sizes)
        {
            ArgumentOutOfRangeException refused = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                terminal.ResizeAsync(size, Token).AsTask()
            );
            Assert.Equal("size", refused.ParamName);
        }

        ArgumentOutOfRangeException negative = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            terminal.SendBreakAsync(TimeSpan.FromTicks(-1), Token).AsTask()
        );
        Assert.Equal("duration", negative.ParamName);
    }

    // A size and a break do nothing here, and still they fail as they do with every other terminal once the session has ended: an
    // emulator learns of it in the same way, whatever it drives. Nothing is thrown at one that does not await them.
    [Theory(Timeout = Limit)]
    [InlineData("the far end closes")]
    [InlineData("the connection fails")]
    [InlineData("the application closes")]
    public async Task Once_the_session_has_ended_every_call_says_so(string how)
    {
        var failure = new RemoteConnectionException("The jump host is gone.", isTransient: true);
        var wire = new MemoryDuplex();
        TcpTerminal terminal = await TcpTerminal.ConnectAsync(OptionsFor(new StreamRoute(wire.First)), Token);
        switch (how)
        {
            case "the far end closes":
                wire.Second.EndWriting();
                break;
            case "the connection fails":
                wire.Second.BreakWriting(failure);
                break;
            default:
                await terminal.DisposeAsync();
                break;
        }

        await Record.ExceptionAsync(() => terminal.Completion.WaitAsync(Token));

        Task[] calls =
        [
            terminal.WriteAsync("x"u8.ToArray(), Token).AsTask(),
            terminal.WriteAsync(ReadOnlyMemory<byte>.Empty, Token).AsTask(),
            terminal.ResizeAsync(new TerminalSize(80, 24), Token).AsTask(),
            terminal.SendBreakAsync(TimeSpan.Zero, Token).AsTask(),
        ];
        foreach (Task call in calls)
        {
            Exception? thrown = await Record.ExceptionAsync(() => call);
            switch (how)
            {
                case "the far end closes":
                    RemoteConnectionException ended = Assert.IsType<RemoteConnectionException>(thrown);
                    Assert.False(ended.IsTransient);
                    Assert.Equal(Endpoint, ended.Endpoint);
                    Assert.Contains("closed", ended.Message, StringComparison.Ordinal);
                    break;
                case "the connection fails":
                    Assert.Same(failure, thrown);
                    break;
                default:
                    Assert.IsType<ObjectDisposedException>(thrown);
                    break;
            }
        }

        // A token that was cancelled before the call comes first, here as in a session that is open.
        var cancelled = new CancellationToken(canceled: true);
        Assert.True(terminal.ResizeAsync(new TerminalSize(80, 24), cancelled).AsTask().IsCanceled);
        Assert.True(terminal.SendBreakAsync(TimeSpan.Zero, cancelled).AsTask().IsCanceled);
        await terminal.DisposeAsync();
    }

    // What an operator reads at Information is where the session led to, that nothing in it was encrypted, and how it ended.
    [Theory(Timeout = Limit)]
    [InlineData("the far end closes", "The far end closed it.")]
    [InlineData("the connection fails", "The connection to host.test:7001 broke while reading: IOException.")]
    [InlineData("the application closes", "This side closed it.")]
    public async Task The_log_says_that_a_session_was_connected_and_how_it_ended(string how, string reason)
    {
        var journal = new TerminalJournal(LogLevel.Debug);
        var wire = new MemoryDuplex();
        TcpTerminalOptions options = OptionsFor(new StreamRoute(wire.First));
        options.Logger = journal;
        TcpTerminal terminal = await TcpTerminal.ConnectAsync(options, Token);
        switch (how)
        {
            case "the far end closes":
                wire.Second.EndWriting();
                break;
            case "the connection fails":
                wire.Second.BreakWriting(new IOException("The words of the stream."));
                break;
            default:
                await terminal.DisposeAsync();
                break;
        }

        await Record.ExceptionAsync(() => terminal.Completion.WaitAsync(Token));
        await terminal.DisposeAsync();

        string[] expected =
        [
            $"Connected to {Endpoint} over raw TCP; the session is not encrypted.",
            $"The raw TCP session with {Endpoint} has ended. {reason}",
        ];
        Assert.Equal(expected, journal.At(LogLevel.Information));
        Assert.Equal(expected, journal.Lines);
    }

    // Trace is the level that somebody turns on for a support case and sends around.
    [Fact(Timeout = Limit)]
    public async Task At_trace_the_log_has_the_length_of_what_goes_through_and_nothing_of_it()
    {
        var journal = new TerminalJournal(LogLevel.Trace);
        var wire = new MemoryDuplex();
        TcpTerminalOptions options = OptionsFor(new StreamRoute(wire.First));
        options.Logger = journal;
        await using (TcpTerminal terminal = await TcpTerminal.ConnectAsync(options, Token))
        {
            await terminal.WriteAsync("secret1"u8.ToArray(), Token);
            await wire.Second.ReadExactlyAsync(new byte[7], Token);
            await wire.Second.WriteAsync("secret number 2"u8.ToArray(), Token);
            await terminal.ReadAsync(new byte[1], Token);
        }

        string[] trace = journal.At(LogLevel.Trace);
        Assert.Contains($"Sent 7 bytes to {Endpoint}.", trace);
        Assert.Contains($"Received 15 bytes from {Endpoint}.", trace);
        Assert.Equal(2, trace.Length);
        Assert.DoesNotContain(journal.Lines, static line => line.Contains("secret", StringComparison.Ordinal));
    }

    // A sink with a full disk ends no session, whichever of its loops writes the line.
    [Fact(Timeout = Limit)]
    public async Task A_logger_that_throws_ends_nothing()
    {
        var wire = new MemoryDuplex();
        TcpTerminalOptions options = OptionsFor(new StreamRoute(wire.First));
        options.Logger = new FullDisk();
        await using TcpTerminal terminal = await TcpTerminal.ConnectAsync(options, Token);

        await terminal.WriteAsync("in"u8.ToArray(), Token);
        await wire.Second.ReadExactlyAsync(new byte[2], Token);
        await wire.Second.WriteAsync("out"u8.ToArray(), Token);
        wire.Second.EndWriting();

        byte[] output = await ReadToEndAsync(terminal);
        Assert.Equal("out"u8, output);
        Assert.Equal(new TerminalExit(), await terminal.Completion.WaitAsync(Token));
    }

    // The clock stands, so that nothing which should happen at once may wait for it.
    private static TcpTerminalOptions OptionsFor(ConnectionRoute route) =>
        new(Host, Endpoint.Port) { Route = route, Time = new ManualClock() };

    private static async Task<byte[]> ReadToEndAsync(TcpTerminal terminal)
    {
        using var output = new MemoryStream();
        byte[] buffer = new byte[100];
        int read;
        while ((read = await terminal.ReadAsync(buffer, Token)) > 0)
        {
            output.Write(buffer, 0, read);
        }

        return output.ToArray();
    }

    private sealed class FullDisk : ISimpleLogger
    {
        public string CategoryName => "Remote.Test";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null) =>
            throw new IOException("The disk is full.");

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => throw new IOException("The disk is full.");

        public void Log(LogEvent logEvent) => throw new IOException("The disk is full.");
    }
}
