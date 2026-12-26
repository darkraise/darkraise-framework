using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Telnet;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Telnet;

// What an application can rely on whichever of the two terminals it drives: how reads, writes and the end behave. The text is
// plain, so both protocols carry it as it is, and the clock stands unless a test moves it.
public sealed class TerminalChannelRulesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet)]
    [InlineData(BothTerminals.Tcp)]
    public async Task A_read_returns_what_is_there_and_waits_only_when_nothing_is(string protocol)
    {
        var peer = new TelnetServerPeer();
        await using ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        byte[] buffer = new byte[16];
        Task<int> waiting = terminal.ReadAsync(buffer, Token).AsTask();
        Assert.False(waiting.IsCompleted);

        await peer.SendAsync("'hello'", Token);
        Assert.Equal(5, await waiting);
        Assert.Equal("hello"u8, buffer[..5]);

        // What does not fit stays for the next read, which does not wait for more of it.
        await peer.SendAsync("'abc'", Token);
        Assert.Equal(1, await terminal.ReadAsync(buffer.AsMemory(0, 1), Token));
        ValueTask<int> rest = terminal.ReadAsync(buffer.AsMemory(1), Token);
        Assert.True(rest.IsCompletedSuccessfully);
        Assert.Equal(2, await rest);
        Assert.Equal("abc"u8, buffer[..3]);
    }

    // 0 means the end of the output, which an empty buffer would seem to have met.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet)]
    [InlineData(BothTerminals.Tcp)]
    public async Task An_empty_buffer_and_a_second_reader_are_refused(string protocol)
    {
        var peer = new TelnetServerPeer();
        await using ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        ArgumentException empty = await Assert.ThrowsAsync<ArgumentException>(() =>
            terminal.ReadAsync(Memory<byte>.Empty, Token).AsTask()
        );
        Assert.Equal("buffer", empty.ParamName);

        Task<int> first = terminal.ReadAsync(new byte[8], Token).AsTask();
        await Assert.ThrowsAsync<InvalidOperationException>(() => terminal.ReadAsync(new byte[8], Token).AsTask());

        // The first one goes on.
        await peer.SendAsync("'ok'", Token);
        Assert.Equal(2, await first);
    }

    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet)]
    [InlineData(BothTerminals.Tcp)]
    public async Task An_orderly_end_comes_behind_the_last_output(string protocol)
    {
        var peer = new TelnetServerPeer();
        await using ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        await peer.SendAsync("'good bye'", Token);
        peer.End();

        // The session is over and the connection closed, although nobody has disposed the terminal, and the output can still be
        // read.
        Assert.Equal(new TerminalExit(), await terminal.Completion.WaitAsync(Token));
        Assert.Equal(0, await peer.Wire.Second.ReadAsync(new byte[8], Token));
        Assert.Equal("good bye", await BothTerminals.ReadTextAsync(terminal, 8));
        Assert.Equal(0, await terminal.ReadAsync(new byte[8], Token));
        Assert.Equal(0, await terminal.ReadAsync(new byte[8], Token));

        foreach (Func<Task> call in SendingCalls(terminal))
        {
            RemoteConnectionException ended = await Assert.ThrowsAsync<RemoteConnectionException>(call);
            Assert.False(ended.IsTransient);
            Assert.Equal(BothTerminals.Endpoint, ended.Endpoint);
        }
    }

    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet)]
    [InlineData(BothTerminals.Tcp)]
    public async Task A_link_that_is_lost_shows_behind_the_last_output_and_in_every_call(string protocol)
    {
        var lost = new IOException("The cable was cut.");
        var peer = new TelnetServerPeer();
        await using ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        await peer.SendAsync("'last words'", Token);
        peer.Break(lost);

        RemoteConnectionException cause = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            terminal.Completion.WaitAsync(Token)
        );
        Assert.True(cause.IsTransient);
        Assert.Equal(BothTerminals.Endpoint, cause.Endpoint);
        Assert.Same(lost, cause.InnerException);
        Assert.Equal(0, await peer.Wire.Second.ReadAsync(new byte[8], Token));
        await ExpectEndAsync(terminal, "last words", cause);
    }

    // The one exception is thrown again and again. A program that goes on calling, and logs what it gets, must not log more each
    // time.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet, false)]
    [InlineData(BothTerminals.Telnet, true)]
    [InlineData(BothTerminals.Tcp, false)]
    [InlineData(BothTerminals.Tcp, true)]
    public async Task The_cause_does_not_grow_with_the_calls_that_throw_it(string protocol, bool isOrderly)
    {
        var peer = new TelnetServerPeer();
        await using ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        List<Func<Task>> calls = [.. SendingCalls(terminal)];
        if (isOrderly)
        {
            peer.End();
        }
        else
        {
            peer.Break(new IOException("The cable was cut."));
            calls.Add(() => terminal.ReadAsync(new byte[8], Token).AsTask());
            calls.Add(() => terminal.Completion);
        }

        await Record.ExceptionAsync(() => terminal.Completion.WaitAsync(Token));
        var wrong = new List<string>();
        for (int i = 0; i < calls.Count; i++)
        {
            int few = await TraceAfterAsync(calls[i], times: 10);
            int many = await TraceAfterAsync(calls[i], times: 300);
            if (many != few)
            {
                wrong.Add($"Call {i}: {few} characters, then {many}");
            }
        }

        Assert.Empty(wrong);

        static async Task<int> TraceAfterAsync(Func<Task> call, int times)
        {
            Exception? thrown = null;
            for (int i = 0; i < times; i++)
            {
                thrown = await Record.ExceptionAsync(call);
            }

            return Assert.IsType<RemoteConnectionException>(thrown).StackTrace!.Length;
        }
    }

    // The stream of a jump host says itself what has become of the connection it runs through.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet)]
    [InlineData(BothTerminals.Tcp)]
    public async Task A_failure_of_the_module_comes_out_unchanged(string protocol)
    {
        var lost = new RemoteProtocolException("The jump host broke the protocol.");
        var peer = new TelnetServerPeer();
        await using ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        await peer.SendAsync("'last words'", Token);
        peer.Break(lost);

        Assert.Same(lost, await Record.ExceptionAsync(() => terminal.Completion.WaitAsync(Token)));
        await ExpectEndAsync(terminal, "last words", lost);
    }

    // A program that says all it has to say and leaves. This side learns first that nobody takes its input any more, and the
    // output that has come by then must not go with it.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet)]
    [InlineData(BothTerminals.Tcp)]
    public async Task A_write_that_fails_loses_no_output(string protocol)
    {
        byte[] output = BothTerminals.Text(300_000);
        var peer = new TelnetServerPeer();
        await using ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        await peer.Wire.Second.WriteAsync(output, Token);
        await peer.Wire.Second.DisposeAsync();

        await Assert.ThrowsAsync<RemoteConnectionException>(async () =>
        {
            while (true)
            {
                await terminal.WriteAsync("x"u8.ToArray(), Token);
                await Task.Yield();
            }
        });

        Assert.Equal(output, await BothTerminals.ReadToEndAsync(terminal));
        Assert.Equal(new TerminalExit(), await terminal.Completion.WaitAsync(Token));
    }

    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet)]
    [InlineData(BothTerminals.Tcp)]
    public async Task Writes_leave_whole_and_in_the_order_of_the_calls(string protocol)
    {
        const string Letters = "abcde";
        const int Length = 50_000;
        var peer = new TelnetServerPeer(capacity: 4_096);
        await using ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        List<Task> writes = [];
        foreach (char letter in Letters)
        {
            writes.Add(terminal.WriteAsync(Run(letter, Length), Token).AsTask());
        }

        // The buffer took the first one whole. The last one waits, for the server has read nothing yet; one without a byte does
        // not.
        Assert.True(writes[0].IsCompletedSuccessfully);
        Assert.False(writes[^1].IsCompleted);
        Assert.True(terminal.WriteAsync(ReadOnlyMemory<byte>.Empty, Token).AsTask().IsCompletedSuccessfully);

        byte[] expected = [.. Letters.SelectMany(static letter => Run(letter, Length))];
        Assert.Equal(expected, await ReceiveAsync(peer, expected.Length));
        await Task.WhenAll(writes);
    }

    // Whoever wants to be rid of a paste that a slow server holds up does not stand in line behind it.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet, "BRK")]
    [InlineData(BothTerminals.Tcp, "")]
    public async Task A_break_and_a_size_do_not_wait_for_a_write_that_does(string protocol, string sent)
    {
        byte[] paste = BothTerminals.Text(1_000_000);
        byte[] inserted = TelnetScript.Parse(sent);
        var peer = new TelnetServerPeer(capacity: 16_384);
        await using ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        Task pasting = terminal.WriteAsync(paste, Token).AsTask();

        // A raw TCP session has no break and says so.
        Assert.Equal(inserted.Length > 0, await terminal.SendBreakAsync(TimeSpan.FromMilliseconds(500), Token));
        await terminal.ResizeAsync(new TerminalSize(100, 30), Token);
        Assert.False(pasting.IsCompleted);

        // It stands behind what the buffers had taken by then, about two of 64 KiB, and the paste around it is whole.
        byte[] received = await ReceiveAsync(peer, paste.Length + inserted.Length);
        int start = received.AsSpan().IndexOf(inserted);
        Assert.InRange(start, 0, 150_000);
        byte[] around = [.. received[..start], .. received[(start + inserted.Length)..]];
        Assert.Equal(paste, around);
        await pasting;
    }

    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet)]
    [InlineData(BothTerminals.Tcp)]
    public async Task A_token_that_is_cancelled_before_the_call_does_nothing(string protocol)
    {
        var cancelled = new CancellationToken(canceled: true);
        var peer = new TelnetServerPeer();
        await using ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        await peer.SendAsync("'abc'", Token);
        Assert.Equal("a", await BothTerminals.ReadTextAsync(terminal, 1));

        Func<Task>[] calls =
        [
            () => terminal.ReadAsync(new byte[8], cancelled).AsTask(),
            () => terminal.WriteAsync("no"u8.ToArray(), cancelled).AsTask(),
            () => terminal.ResizeAsync(new TerminalSize(100, 30), cancelled).AsTask(),
            () => terminal.SendBreakAsync(TimeSpan.Zero, cancelled).AsTask(),
        ];
        foreach (Func<Task> call in calls)
        {
            OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(call);
            Assert.Equal(cancelled, error.CancellationToken);
        }

        // The rest of the text was there all the time and still is, and nothing was sent.
        Assert.Equal("bc", await BothTerminals.ReadTextAsync(terminal, 2));
        await terminal.WriteAsync("yes"u8.ToArray(), Token);
        await peer.ExpectAsync("'yes'", Token);
    }

    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet)]
    [InlineData(BothTerminals.Tcp)]
    public async Task A_read_that_is_cancelled_while_it_waits_takes_nothing(string protocol)
    {
        var peer = new TelnetServerPeer();
        await using ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        using var source = new CancellationTokenSource();
        Task<int> read = terminal.ReadAsync(new byte[8], source.Token).AsTask();
        await source.CancelAsync();
        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        Assert.Equal(source.Token, error.CancellationToken);

        await peer.SendAsync("'abc'", Token);
        Assert.Equal("abc", await BothTerminals.ReadTextAsync(terminal, 3));
    }

    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet)]
    [InlineData(BothTerminals.Tcp)]
    public async Task A_write_that_is_cancelled_before_its_turn_sends_nothing_and_holds_nobody_up(string protocol)
    {
        byte[] paste = BothTerminals.Text(300_000);
        var peer = new TelnetServerPeer(capacity: 4_096);
        await using ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        using var source = new CancellationTokenSource();
        Task first = terminal.WriteAsync(paste, Token).AsTask();
        Task second = terminal.WriteAsync("second"u8.ToArray(), source.Token).AsTask();
        Task third = terminal.WriteAsync("THIRD"u8.ToArray(), Token).AsTask();
        await source.CancelAsync();
        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        Assert.Equal(source.Token, error.CancellationToken);
        Assert.False(first.IsCompleted);
        Assert.False(third.IsCompleted);

        byte[] expected = [.. paste, .. "THIRD"u8];
        Assert.Equal(expected, await ReceiveAsync(peer, expected.Length));
        await first;
        await third;
    }

    // What the buffer took by then leaves, and the next write behind it. Telnet sends each 255 twice, and never half of the two.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet, 2)]
    [InlineData(BothTerminals.Tcp, 1)]
    public async Task A_write_that_is_cancelled_on_its_way_is_sent_as_far_as_it_was_taken(string protocol, int bytesForEach)
    {
        byte[] paste = new byte[300_000];
        Array.Fill(paste, (byte)255);
        var peer = new TelnetServerPeer(capacity: 4_095);
        await using ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        using var source = new CancellationTokenSource();
        Task first = terminal.WriteAsync(paste, source.Token).AsTask();
        Task second = terminal.WriteAsync("next"u8.ToArray(), Token).AsTask();
        await source.CancelAsync();
        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Equal(source.Token, error.CancellationToken);

        List<byte> received = [];
        byte[] buffer = new byte[16_384];
        while (!CollectionsMarshal.AsSpan(received).EndsWith("next"u8))
        {
            int read = await peer.Wire.Second.ReadAsync(buffer, Token);
            Assert.NotEqual(0, read);
            received.AddRange(buffer.AsSpan(0, read));
        }

        await second;
        byte[] taken = [.. received[..^4]];
        Assert.InRange(taken.Length, 1, 150_000);
        Assert.False(taken.AsSpan().ContainsAnyExcept((byte)255));
        Assert.Equal(0, taken.Length % bytesForEach);
    }

    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet)]
    [InlineData(BothTerminals.Tcp)]
    public async Task What_was_written_leaves_before_a_disposal_ends_the_session(string protocol)
    {
        byte[] input = BothTerminals.Text(60_000);
        var peer = new TelnetServerPeer();
        ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        await terminal.WriteAsync(input, Token);
        await terminal.DisposeAsync();

        using var received = new MemoryStream();
        await peer.Wire.Second.CopyToAsync(received, Token);
        Assert.Equal(input, received.ToArray());
    }

    // A server that reads nothing gets its second and no more. Whoever waits learns of the disposal, and a call that comes later
    // does too.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet)]
    [InlineData(BothTerminals.Tcp)]
    public async Task A_disposal_gives_what_was_written_a_second_to_leave(string protocol)
    {
        var clock = new ManualClock();
        var peer = new TelnetServerPeer(capacity: 1);
        ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer, clock);
        await terminal.WriteAsync("stuck"u8.ToArray(), Token);
        Task<int> read = terminal.ReadAsync(new byte[8], Token).AsTask();
        Task write = terminal.WriteAsync(BothTerminals.Text(300_000), Token).AsTask();

        Task disposing = terminal.DisposeAsync().AsTask();
        Task again = terminal.DisposeAsync().AsTask();
        await clock.AdvanceWhenArmedAsync(TimeSpan.FromMilliseconds(999));
        Assert.False(disposing.IsCompleted);
        Assert.False(again.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        await disposing.WaitAsync(Token);
        await again.WaitAsync(Token);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => read);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => write);
        await ExpectDisposedAsync(terminal);
        Assert.Equal(new TerminalExit(), await terminal.Completion.WaitAsync(Token));
        await terminal.DisposeAsync();
    }

    // The application keeps a terminal that has failed until it has shown why.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet)]
    [InlineData(BothTerminals.Tcp)]
    public async Task A_disposal_changes_nothing_about_how_the_session_had_ended(string protocol)
    {
        var lost = new RemoteConnectionException("The jump host is gone.", isTransient: true);
        var peer = new TelnetServerPeer();
        ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        peer.Break(lost);
        Assert.Same(lost, await Record.ExceptionAsync(() => terminal.Completion.WaitAsync(Token)));

        await terminal.DisposeAsync();
        await ExpectDisposedAsync(terminal);
        Assert.Same(lost, await Record.ExceptionAsync(() => terminal.Completion));
    }

    // The rest of what the interface promises to who drives it. A break of zero is a break, where there is one.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet, "BRK")]
    [InlineData(BothTerminals.Tcp, "")]
    public async Task What_the_interface_promises_holds(string protocol, string sent)
    {
        byte[] inserted = TelnetScript.Parse(sent);
        var peer = new TelnetServerPeer();
        ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        await Task.WhenAll(
            terminal.WriteAsync("one"u8.ToArray(), Token).AsTask(),
            terminal.WriteAsync("two"u8.ToArray(), Token).AsTask()
        );
        Assert.Equal(inserted.Length > 0, await terminal.SendBreakAsync(TimeSpan.Zero, Token));
        byte[] expected = [.. "onetwo"u8, .. inserted];
        Assert.Equal(expected, await ReceiveAsync(peer, expected.Length));

        Assert.False(terminal.Completion.IsCompleted);
        await terminal.DisposeAsync();
        Assert.Equal(new TerminalExit(), await terminal.Completion.WaitAsync(Token));
    }

    // What an application does behind an await runs on the thread pool and never on a loop of the terminal. Here it blocks its
    // thread until the terminal is disposed, which one whose loop is blocked would never be.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet, "a read")]
    [InlineData(BothTerminals.Telnet, "a write")]
    [InlineData(BothTerminals.Telnet, "the completion")]
    [InlineData(BothTerminals.Tcp, "a read")]
    [InlineData(BothTerminals.Tcp, "a write")]
    [InlineData(BothTerminals.Tcp, "the completion")]
    public async Task An_application_may_block_behind_any_await(string protocol, string awaited)
    {
        byte[] paste = BothTerminals.Text(300_000);
        var peer = new TelnetServerPeer(capacity: 4_096);
        ITerminalChannel terminal = await BothTerminals.ConnectAsync(protocol, peer);
        switch (awaited)
        {
            case "a read":
                Task<int> read = terminal.ReadAsync(new byte[8], Token).AsTask();
                await peer.SendAsync("'x'", Token);
                Assert.Equal(1, await read);
                break;
            case "a write":
                Task write = terminal.WriteAsync(paste, Token).AsTask();
                _ = ReceiveAsync(peer, paste.Length);
                await write;
                break;
            case "the completion":
                Task<TerminalExit> completion = terminal.Completion;
                peer.End();
                Assert.Equal(new TerminalExit(), await completion);
                break;
        }

        // Without an await from here on: this is the thread that the last one went on.
        Assert.True(terminal.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(10)));
    }

    // Many sessions in which everything happens at once. The seed gives what each party does; the threads of the machine give the
    // rest.
    [Theory(Timeout = BothTerminals.Limit)]
    [InlineData(BothTerminals.Telnet)]
    [InlineData(BothTerminals.Tcp)]
    public async Task No_schedule_breaks_a_rule(string protocol)
    {
        const int Seeds = 30;
        var broken = new List<string>();
        for (int seed = 1; seed <= Seeds; seed++)
        {
            // Everything of a session that hangs ends with this, its loops too.
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                await TerminalSchedule.RunAsync(protocol, seed, limit.Token).WaitAsync(limit.Token);
            }
            catch (Exception e)
            {
                broken.Add($"Seed {seed}: {e}");
                if (limit.IsCancellationRequested)
                {
                    // Two more like it, and the test would be over before it could name a seed.
                    break;
                }
            }
        }

        Assert.Empty(broken);
    }

    // What is left of the output, then the failure, in each read and in each call that sends something.
    private static async Task ExpectEndAsync(ITerminalChannel terminal, string output, Exception failure)
    {
        Assert.Equal(output, await BothTerminals.ReadTextAsync(terminal, output.Length));
        for (int time = 0; time < 2; time++)
        {
            Assert.Same(failure, await Record.ExceptionAsync(() => terminal.ReadAsync(new byte[8], Token).AsTask()));
        }

        foreach (Func<Task> call in SendingCalls(terminal))
        {
            Assert.Same(failure, await Record.ExceptionAsync(call));
        }
    }

    private static async Task ExpectDisposedAsync(ITerminalChannel terminal)
    {
        await Assert.ThrowsAsync<ObjectDisposedException>(() => terminal.ReadAsync(new byte[8], Token).AsTask());
        foreach (Func<Task> call in SendingCalls(terminal))
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(call);
        }
    }

    private static IEnumerable<Func<Task>> SendingCalls(ITerminalChannel terminal)
    {
        yield return () => terminal.WriteAsync(new byte[1], Token).AsTask();
        yield return () => terminal.ResizeAsync(new TerminalSize(80, 24), Token).AsTask();
        yield return () => terminal.SendBreakAsync(TimeSpan.Zero, Token).AsTask();
        if (terminal is TelnetTerminal telnet)
        {
            yield return () => telnet.SendCommandAsync(TelnetCommand.AreYouThere, Token).AsTask();
        }
    }

    private static async Task<byte[]> ReceiveAsync(TelnetServerPeer peer, int length)
    {
        byte[] received = new byte[length];
        await peer.Wire.Second.ReadExactlyAsync(received, Token);
        return received;
    }

    private static byte[] Run(char letter, int length)
    {
        byte[] run = new byte[length];
        Array.Fill(run, (byte)letter);
        return run;
    }
}

// What the tests of both terminals have in common.
internal static class BothTerminals
{
    public const string Telnet = "Telnet";
    public const string Tcp = "TCP";

    // Of one test, in milliseconds.
    public const int Limit = 30_000;

    public static RemoteEndpoint Endpoint { get; } = new("host.test", 2323);

    // The Telnet client offers nothing, so that in both protocols the first byte on the wire is the test's. Without a clock of
    // the test's own the time stands still.
    public static async Task<ITerminalChannel> ConnectAsync(string protocol, TelnetServerPeer peer, ManualClock? clock = null)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        clock ??= new ManualClock();
        if (protocol == Telnet)
        {
            var options = new TelnetTerminalOptions(Endpoint.Host)
            {
                Port = Endpoint.Port,
                Route = peer.Route,
                OfferOptions = false,
                Time = clock,
            };
            return await TelnetTerminal.ConnectAsync(options, token);
        }

        Assert.Equal(Tcp, protocol);
        var plain = new TcpTerminalOptions(Endpoint.Host, Endpoint.Port) { Route = peer.Route, Time = clock };
        return await TcpTerminal.ConnectAsync(plain, token);
    }

    // As many bytes as asked for, in as many reads as they come in.
    public static async Task<string> ReadTextAsync(ITerminalChannel terminal, int length)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        byte[] text = new byte[length];
        int filled = 0;
        while (filled < length)
        {
            int read = await terminal.ReadAsync(text.AsMemory(filled), token);
            Assert.True(read > 0, $"The output ended behind \"{Encoding.Latin1.GetString(text, 0, filled)}\".");
            filled += read;
        }

        return Encoding.Latin1.GetString(text);
    }

    public static async Task<byte[]> ReadToEndAsync(ITerminalChannel terminal)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var output = new MemoryStream();
        byte[] buffer = new byte[10_000];
        int read;
        while ((read = await terminal.ReadAsync(buffer, token)) > 0)
        {
            output.Write(buffer, 0, read);
        }

        return output.ToArray();
    }

    // Letters in an order in which a piece that is missing, doubled or in the wrong place shows.
    public static byte[] Text(int length)
    {
        byte[] text = new byte[length];
        for (int i = 0; i < length; i++)
        {
            text[i] = (byte)('a' + (((i * 7) + (i / 251)) % 26));
        }

        return text;
    }
}

// One session with three writers, whose writes are now and then cancelled and passed by breaks, one reader, a server that echoes
// and then perhaps stalls, ends or breaks off, and two disposals at some moment. The checks are what the application and the
// server may rely on, whoever was faster.
internal sealed class TerminalSchedule
{
    private const int Writers = 3;
    private const int WritesEach = 12;

    // Each write is a run of one byte of its own, from here on, with perhaps one 255 in it. None of them is a CR, whose Telnet
    // form is another one.
    private const byte FirstMark = (byte)'A';

    private const byte Iac = 255;
    private const byte Break = 243;

    private readonly IOException _cut = new("The schedule has cut the line.");
    private readonly string _protocol;
    private readonly CancellationToken _token;
    private readonly ManualClock _clock = new();
    private readonly TelnetServerPeer _peer;
    private readonly Ending _ending;

    // How many bytes the server hears before it does what it is to do.
    private readonly int _dueAfter;

    private readonly byte[]?[] _writes = new byte[Writers * WritesEach][];
    private readonly bool[] _isAccepted = new bool[Writers * WritesEach];
    private int _breaks;

    private readonly List<byte> _heard = [];
    private readonly List<byte> _said = [];

    private readonly List<byte> _read = [];
    private bool _hasReadToEnd;
    private Exception? _readFailure;

    private TerminalSchedule(string protocol, Random random, CancellationToken token)
    {
        _protocol = protocol;
        _token = token;
        _peer = new TelnetServerPeer(capacity: 1 << random.Next(10, 19));
        _ending = random.Next(5) switch
        {
            0 => Ending.Stall,
            1 => Ending.End,
            2 => Ending.Break,
            _ => Ending.None,
        };
        _dueAfter = random.Next(1, 60_000);
    }

    private enum Ending
    {
        // It echoes until the client leaves.
        None,

        // It reads nothing any more, and says nothing.
        Stall,
        End,
        Break,
    }

    public static Task RunAsync(string protocol, int seed, CancellationToken token)
    {
        var random = new Random(seed);
        return new TerminalSchedule(protocol, random, token).RunAsync(random);
    }

    private async Task RunAsync(Random random)
    {
        ITerminalChannel terminal = await BothTerminals.ConnectAsync(_protocol, _peer, _clock);
        int disposesAfter = random.Next(3) == 0 ? random.Next(300) : -1;
        int readerSeed = random.Next();
        Task serving = Task.Run(ServeAsync, _token);
        Task reading = Task.Run(() => ReadAsync(terminal, new Random(readerSeed)), _token);
        Task[] writers = new Task[Writers];
        for (int i = 0; i < Writers; i++)
        {
            (int writer, int seed) = (i, random.Next());
            writers[i] = Task.Run(() => WriteAsync(terminal, writer, new Random(seed)), _token);
        }

        Task writing = Task.WhenAll(writers);
        if (disposesAfter >= 0)
        {
            await PauseAsync(disposesAfter);
        }
        else
        {
            // Behind a server that has stalled a write may wait for good.
            await (_ending == Ending.Stall ? Task.WhenAny(writing, serving) : writing);
            if (terminal.Completion.IsCompleted)
            {
                await reading;
            }
        }

        Task disposing = Task.WhenAll(terminal.DisposeAsync().AsTask(), terminal.DisposeAsync().AsTask());
        while (!disposing.IsCompleted)
        {
            _token.ThrowIfCancellationRequested();

            // A server that goes on reading gets all that was accepted without the help of the clock.
            if (_ending != Ending.None)
            {
                _clock.Advance(TimeSpan.FromSeconds(1));
            }

            await Task.Yield();
        }

        await writing;
        await reading;
        await serving;
        await CheckEndAsync(terminal);
        CheckOutput();
        CheckInput();
    }

    private async Task ServeAsync()
    {
        byte[] buffer = new byte[5_000];
        bool echoes = true;
        int read;
        while ((read = await _peer.Wire.Second.ReadAsync(buffer, _token)) > 0)
        {
            _heard.AddRange(buffer.AsSpan(0, read));
            bool isDue = _heard.Count > _dueAfter;
            if (isDue && _ending == Ending.Stall)
            {
                return;
            }

            if (echoes)
            {
                _said.AddRange(buffer.AsSpan(0, read));
                try
                {
                    await _peer.Wire.Second.WriteAsync(buffer.AsMemory(0, read), _token);
                }
                catch (IOException)
                {
                    // The client has left. What it sent before is still to be heard.
                    echoes = false;
                }
            }

            if (isDue && _ending == Ending.End)
            {
                _peer.End();
                return;
            }

            if (isDue && _ending == Ending.Break)
            {
                _peer.Break(_cut);
                return;
            }
        }
    }

    private async Task WriteAsync(ITerminalChannel terminal, int writer, Random random)
    {
        for (int i = 0; i < WritesEach; i++)
        {
            int number = (writer * WritesEach) + i;
            byte[] data = new byte[random.Next(5) == 0 ? random.Next(1, 70_000) : random.Next(1, 400)];
            Array.Fill(data, (byte)(FirstMark + number));
            if (data.Length > 1 && random.Next(3) == 0)
            {
                data[random.Next(1, data.Length)] = Iac;
            }

            _writes[number] = data;
            using var cancel = new CancellationTokenSource();
            try
            {
                if (random.Next(5) == 0 && await terminal.SendBreakAsync(TimeSpan.Zero, _token))
                {
                    Interlocked.Increment(ref _breaks);
                }

                Task write = terminal.WriteAsync(data, cancel.Token).AsTask();
                if (random.Next(4) == 0)
                {
                    await PauseAsync(random.Next(4));
                    await cancel.CancelAsync();
                }

                await write;
                _isAccepted[number] = true;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                // Perhaps a part of it was sent. The writer goes on with the next one.
            }
            catch (Exception e) when (e is RemoteException or ObjectDisposedException)
            {
                return;
            }
        }
    }

    private async Task ReadAsync(ITerminalChannel terminal, Random random)
    {
        byte[] buffer = new byte[random.Next(16, 40_000)];
        await PauseAsync(random.Next(3) == 0 ? random.Next(200) : 0);
        try
        {
            while (true)
            {
                using var cancel = new CancellationTokenSource();
                Task<int> pending = terminal.ReadAsync(buffer, cancel.Token).AsTask();
                if (random.Next(8) == 0)
                {
                    await PauseAsync(1);
                    await cancel.CancelAsync();
                }

                int read;
                try
                {
                    read = await pending;
                }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested)
                {
                    continue;
                }

                if (read == 0)
                {
                    _hasReadToEnd = true;
                    return;
                }

                _read.AddRange(buffer.AsSpan(0, read));
            }
        }
        catch (RemoteException e)
        {
            _readFailure = e;
        }
        catch (ObjectDisposedException)
        {
            // The disposal came first.
        }
    }

    // Completion agrees with the reader, and nothing works any more.
    private async Task CheckEndAsync(ITerminalChannel terminal)
    {
        Assert.True(terminal.Completion.IsCompleted, "The session has no end after its disposal.");
        if (_hasReadToEnd)
        {
            Assert.Equal(Ending.End, _ending);
            Assert.True(terminal.Completion.IsCompletedSuccessfully, "A read returned 0 although the session failed.");
        }
        else if (_readFailure is not null)
        {
            Assert.Equal(Ending.Break, _ending);
            Assert.Same(_cut, _readFailure.InnerException);
            Assert.Same(_readFailure, await Record.ExceptionAsync(() => terminal.Completion));
        }
        else if (_ending != Ending.Break)
        {
            Assert.True(terminal.Completion.IsCompletedSuccessfully, "The session failed although nobody broke it.");
        }

        await Assert.ThrowsAsync<ObjectDisposedException>(() => terminal.ReadAsync(new byte[1], _token).AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => terminal.WriteAsync(new byte[1], _token).AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => terminal.SendBreakAsync(TimeSpan.Zero, _token).AsTask());
    }

    // The reader got what the server said, in its order and without a gap, and all of it when it read to the end.
    private void CheckOutput()
    {
        (byte[] said, _) = Decode(_said);
        Assert.True(said.AsSpan().StartsWith(CollectionsMarshal.AsSpan(_read)), "What was read is not what the server said.");
        if (_hasReadToEnd || _readFailure is not null)
        {
            Assert.Equal(said.Length, _read.Count);
        }
    }

    // The server heard each write in one piece and those of each writer in their order. One is cut only where it was cancelled or
    // the session ended, and a server that heard everything heard every write and every break that was accepted.
    private void CheckInput()
    {
        (byte[] text, int breaks) = Decode(_heard);
        int[] arrived = new int[_writes.Length];
        int[] last = [-1, -1, -1];
        ReadOnlySpan<byte> rest = text;
        while (!rest.IsEmpty)
        {
            int number = rest[0] - FirstMark;
            byte[]? write = number >= 0 && number < _writes.Length ? _writes[number] : null;
            Assert.True(write is not null, $"The server heard {rest[0]} where a write begins, and nobody wrote that.");
            (int writer, int index) = Math.DivRem(number, WritesEach);
            Assert.True(
                index > last[writer],
                $"Write {index} of writer {writer} came behind write {last[writer]}, or in two pieces."
            );
            last[writer] = index;

            int length = rest.CommonPrefixLength(write);
            bool isWhole = length == write.Length || length == rest.Length;
            Assert.True(isWhole || !_isAccepted[number], $"Write {index} of writer {writer} was accepted and cut.");
            arrived[number] = length;
            rest = rest[length..];
        }

        if (_ending != Ending.None)
        {
            return;
        }

        for (int number = 0; number < _writes.Length; number++)
        {
            Assert.True(
                !_isAccepted[number] || arrived[number] == _writes[number]!.Length,
                $"Write {number} was accepted and lost."
            );
        }

        Assert.Equal(_breaks, breaks);
    }

    // The text on the wire, and the breaks between it. In Telnet a 255 stands twice, and one that the end of the stream cut off
    // counts for nothing.
    private (byte[] Text, int Breaks) Decode(List<byte> stream)
    {
        ReadOnlySpan<byte> wire = CollectionsMarshal.AsSpan(stream);
        if (_protocol == BothTerminals.Tcp)
        {
            return (wire.ToArray(), 0);
        }

        int breaks = 0;
        var text = new List<byte>(wire.Length);
        for (int i = 0; i < wire.Length; i++)
        {
            if (wire[i] != Iac)
            {
                text.Add(wire[i]);
                continue;
            }

            i++;
            if (i == wire.Length)
            {
                break;
            }

            Assert.True(wire[i] is Iac or Break, $"An IAC stood before {wire[i]}, so something was cut in two.");
            if (wire[i] == Iac)
            {
                text.Add(Iac);
            }
            else
            {
                breaks++;
            }
        }

        return ([.. text], breaks);
    }

    private static async Task PauseAsync(int turns)
    {
        for (int i = 0; i < turns; i++)
        {
            await Task.Yield();
        }
    }
}
