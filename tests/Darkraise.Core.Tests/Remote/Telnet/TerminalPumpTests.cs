using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Telnet;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Telnet;

// The pump both terminals share, over streams in memory. The clock stands unless a test moves it, so whatever waits for a second
// to pass where it should not hangs here. TerminalChannelRulesTests has what an application sees of it through either terminal.
public sealed class TerminalPumpTests
{
    private const int Limit = 30_000;

    // What the receive loop takes in one read, and how much may be unread before it reads no more.
    private const int Piece = 16 * 1024;
    private const int Mark = 256 * 1024;

    private static readonly RemoteEndpoint Endpoint = new("host.test", 7_001);
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    private readonly ManualClock _clock = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Pieces and buffers of sizes that have nothing in common, and a wire that is full now and then.
    [Theory(Timeout = Limit)]
    [InlineData(1, 300)]
    [InlineData(1_000, 100_000)]
    [InlineData(262_144, 600_000)]
    public async Task Every_byte_goes_through_once_and_in_order_both_ways(int capacity, int length)
    {
        byte[] output = Noise(length, seed: 1);
        byte[] input = Noise(length, seed: 2);
        var wire = new MemoryDuplex(capacity);
        await using TerminalPump pump = Start(wire.First);

        Task sending = wire.Second.WriteAsync(output, Token).AsTask();
        Task writing = WriteInPiecesAsync();
        Task<byte[]> hearing = ReceiveAsync(wire.Second, length);
        Assert.Equal(output, await ReadAsync(pump, length));
        Assert.Equal(input, await hearing);
        await sending;
        await writing;

        async Task WriteInPiecesAsync()
        {
            int[] pieces = [1, 0, 70_000, 7, 5_000];
            for (int start = 0, i = 0; start < length; i++)
            {
                int count = Math.Min(pieces[i % pieces.Length], length - start);
                await pump.WriteAsync(input.AsMemory(start, count), Token);
                start += count;
            }
        }
    }

    [Fact(Timeout = Limit)]
    public async Task What_the_start_writes_goes_out_ahead_of_everything_else()
    {
        var wire = new MemoryDuplex();
        await using TerminalPump pump = Start(wire.First, first: static output => output.WriteBytes("offers "u8));

        await WriteAsync(pump, "key");

        Assert.Equal("offers key", Encoding.Latin1.GetString(await ReceiveAsync(wire.Second, 10)));
    }

    // A stream of the application's own may hold back what it is given, and one that makes a message of each write would make
    // many small ones of what came together.
    [Fact(Timeout = Limit)]
    public async Task What_gathers_during_a_write_leaves_in_one_call_and_is_flushed()
    {
        var stream = new PlayedStream { HoldsWrites = true };
        await using TerminalPump pump = Start(stream);
        await WriteAsync(pump, "a");
        PlayedWrite first = await stream.NextWriteAsync(Token);
        Assert.Equal("a", first.Text);

        await WriteAsync(pump, "b");
        await WriteAsync(pump, "c");
        await pump.PostAsync(static (output, text) => output.WriteBytes(text), "d"u8.ToArray(), Token);
        await WriteAsync(pump, "e");
        Assert.Equal(0, stream.Flushes);
        first.Complete();

        PlayedWrite second = await stream.NextWriteAsync(Token);
        Assert.Equal("bcde", second.Text);
        Assert.Equal(1, stream.Flushes);
        second.Complete();
    }

    // The loops live as long as the session, which may be days: a request or a log scope of the caller is neither seen by them
    // nor kept alive.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_loops_do_not_carry_the_callers_context_along(bool isSuppressed)
    {
        var local = new AsyncLocal<string?> { Value = "the caller's" };
        var seen = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var wire = new MemoryDuplex();
        await using TerminalPump pump = StartHere();

        await wire.Second.WriteAsync("x"u8.ToArray(), Token);

        Assert.Null(await seen.Task.WaitAsync(Token));

        TerminalPump StartHere()
        {
            if (!isSuppressed)
            {
                TerminalPump started = Start(wire.First, decoded: () => seen.TrySetResult(local.Value));
                Assert.False(ExecutionContext.IsFlowSuppressed());
                return started;
            }

            using (ExecutionContext.SuppressFlow())
            {
                TerminalPump started = Start(wire.First, decoded: () => seen.TrySetResult(local.Value));
                Assert.True(ExecutionContext.IsFlowSuppressed());
                return started;
            }
        }
    }

    // While nobody reads, TCP is what stops the far end. Each signal says that one read of the stream was dealt with.
    [Fact(Timeout = Limit)]
    public async Task The_stream_is_not_read_while_256_KiB_are_unread()
    {
        using var dealtWith = new SemaphoreSlim(0);
        var stream = new PlayedStream();
        for (int i = 0; i < 40; i++)
        {
            stream.Say(new byte[Piece]);
        }

        await using TerminalPump pump = Start(stream, decoded: () => dealtWith.Release());
        await WaitForAsync(Mark / Piece);

        // It goes on when half of that is unread, and then for the other half.
        await ReadAsync(pump, (Mark / 2) - 1);
        Assert.Equal(Mark / Piece, stream.Reads);
        await ReadAsync(pump, 1);
        await WaitForAsync(Mark / 2 / Piece);
        Assert.Equal(Mark / Piece * 3 / 2, stream.Reads);

        async Task WaitForAsync(int reads)
        {
            for (int i = 0; i < reads; i++)
            {
                await dealtWith.WaitAsync(Token);
            }
        }
    }

    // A far end that asks and is slow to take the answer still gets its text through.
    [Fact(Timeout = Limit)]
    public async Task The_receive_loop_does_not_wait_for_an_answer_to_leave()
    {
        var stream = new PlayedStream { HoldsWrites = true };
        await using TerminalPump pump = Start(stream, new AskingCodec());
        stream.Say("one?");
        PlayedWrite answer = await stream.NextWriteAsync(Token);
        Assert.Equal("!", answer.Text);

        stream.Say("two?");
        Assert.Equal("onetwo", await ReadTextAsync(pump, 6));
        answer.Complete();
        (await stream.NextWriteAsync(Token)).Complete();
    }

    // Once for each read, also for one that brought no text, and when the text of that read is there for whoever is told.
    [Fact(Timeout = Limit)]
    public async Task Whoever_waits_for_a_read_of_the_stream_is_told_when_its_text_can_be_read()
    {
        var told = Channel.CreateUnbounded<string>();
        TerminalPump? pump = null;
        var stream = new PlayedStream();
        pump = Start(
            stream,
            new AskingCodec(),
            decoded: () =>
            {
                byte[] buffer = new byte[16];
                Task<int> read = pump!.ReadAsync(buffer, CancellationToken.None).AsTask();
                told.Writer.TryWrite(
                    read.IsCompletedSuccessfully ? Encoding.Latin1.GetString(buffer, 0, read.Result) : "nothing"
                );
            }
        );
        await using (pump)
        {
            stream.Say("one?");
            Assert.Equal("one", await told.Reader.ReadAsync(Token));
            stream.Say("two");
            Assert.Equal("two", await told.Reader.ReadAsync(Token));
            stream.Say("?");
            Assert.Equal("nothing", await told.Reader.ReadAsync(Token));
        }
    }

    // The session is over and its stream closed without any doing of the application.
    [Fact(Timeout = Limit)]
    public async Task The_end_of_the_stream_ends_the_session_in_order_behind_the_text()
    {
        var stream = new PlayedStream();
        TerminalPump pump = Start(stream);
        stream.Say("bye");
        stream.End();

        Assert.Equal(new TerminalExit(), await pump.Completion.WaitAsync(Token));
        await stream.Closed.WaitAsync(Token);
        Assert.Equal("bye", await ReadTextAsync(pump, 3));
        for (int time = 0; time < 2; time++)
        {
            Assert.Equal(0, await pump.ReadAsync(new byte[1], Token));
            RemoteConnectionException ended = Assert.IsType<RemoteConnectionException>(await SendingFailureAsync(pump));
            Assert.False(ended.IsTransient);
            Assert.Equal(Endpoint, ended.Endpoint);
        }

        await pump.DisposeAsync();
        Assert.Equal((1, 0), (stream.Closings, stream.Disposals));
    }

    // The code of the system where the exception has one, else its type, because the words of a system are in its own language.
    [Fact(Timeout = Limit)]
    public async Task What_a_read_throws_is_the_cause_and_comes_behind_the_text()
    {
        (Exception Thrown, string Reason)[] rows =
        [
            (Io(SocketError.ConnectionReset), "ConnectionReset"),
            (new SocketException((int)SocketError.TimedOut), "TimedOut"),
            (new IOException("The cable was cut."), "IOException"),
            (new ObjectDisposedException("stream"), "ObjectDisposedException"),
            (new OperationCanceledException("The stream's own."), "OperationCanceledException"),
        ];
        foreach ((Exception thrown, string reason) in rows)
        {
            var stream = new PlayedStream();
            TerminalPump pump = Start(stream);
            stream.Say("last words");
            stream.Break(thrown);

            RemoteConnectionException cause = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
                pump.Completion.WaitAsync(Token)
            );
            Assert.Equal($"The connection to {Endpoint} broke while reading: {reason}.", cause.Message);
            Assert.Same(thrown, cause.InnerException);
            Assert.True(cause.IsTransient);
            Assert.Equal(Endpoint, cause.Endpoint);
            await ExpectFailureAsync(pump, "last words", cause);
            await stream.Closed.WaitAsync(Token);
            await pump.DisposeAsync();
            Assert.Equal((1, 0), (stream.Closings, stream.Disposals));
        }
    }

    // A session through another connection of this module ends with what ended that one.
    [Fact(Timeout = Limit)]
    public async Task A_failure_of_this_module_passes_unchanged()
    {
        var thrown = new RemoteTimeoutException("The jump host is silent.") { Phase = RemotePhase.KeepAlive };
        var stream = new PlayedStream();
        await using TerminalPump pump = Start(stream);
        stream.Say("last words");
        stream.Break(thrown);

        Assert.Same(thrown, await EndAsync(pump));
        await ExpectFailureAsync(pump, "last words", thrown);
    }

    // An application that reads to the end has no need to look at Completion as well.
    [Fact(Timeout = Limit)]
    public async Task A_failure_that_nobody_asks_Completion_for_is_observed() =>
        await LateFailure.IsObservedAsync(async failure =>
        {
            var stream = new PlayedStream();
            TerminalPump pump = Start(stream);
            stream.Break(failure);
            await stream.Closed.WaitAsync(Token);
            await pump.DisposeAsync();
        });

    // The far end says all it has to say and leaves, and this side first learns that nobody takes its input any more. More had
    // come than the receive loop may take while nobody reads, and all of it is still there.
    [Fact(Timeout = Limit)]
    public async Task A_write_that_fails_loses_nothing_of_what_had_come()
    {
        byte[] output = Noise(300_000, seed: 3);
        var wire = new MemoryDuplex();
        await using TerminalPump pump = Start(wire.First);
        await wire.Second.WriteAsync(output, Token);
        await wire.Second.DisposeAsync();

        Assert.IsType<RemoteConnectionException>(await UntilSendingFailsAsync(pump));
        Assert.Equal(output, await ReadAsync(pump, output.Length));
        Assert.Equal(0, await pump.ReadAsync(new byte[1], Token));
        Assert.Null(await EndAsync(pump));
    }

    // Closing the stream behind an orderly end is what ends the write under way here. A write that waits for room learns of the
    // end and of no link that was lost, or the application would connect again behind a user who has logged out. Which thread
    // comes first is up to the machine, hence the rounds.
    [Fact(Timeout = Limit)]
    public async Task A_write_that_waits_at_an_orderly_end_is_told_of_that_end()
    {
        const int Rounds = 100;
        for (int round = 0; round < Rounds; round++)
        {
            var stream = new PlayedStream { HoldsWrites = true, WriteFailureOnClose = Io(SocketError.OperationAborted) };
            TerminalPump pump = Start(stream);
            Task write = pump.WriteAsync(new byte[200_000], Token).AsTask();
            await stream.NextWriteAsync(Token);
            stream.End();

            RemoteConnectionException told = await Assert.ThrowsAsync<RemoteConnectionException>(() => write.WaitAsync(Token));
            Assert.False(told.IsTransient, told.Message);
            Assert.Null(await EndAsync(pump));
            await pump.DisposeAsync();
        }
    }

    // Linux reports a reset once, to whichever call comes first. When that is the write, the read behind it returns 0 as if the
    // far end had closed in order, so how the write failed says what the 0 means. A write to a far end that has really closed
    // fails with Shutdown there, and one that the closing of the stream ends with OperationAborted. The first rows are written
    // before the 0 comes, the others are still under way then.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_end_behind_a_write_that_a_reset_ended_is_no_orderly_end(bool failsBefore)
    {
        (Exception Thrown, bool IsLoss)[] rows =
        [
            (Io(SocketError.ConnectionReset), true),
            (new SocketException((int)SocketError.ConnectionReset), true),
            (Io(SocketError.TimedOut), true),
            (Io(SocketError.Shutdown), false),
            (new SocketException((int)SocketError.Shutdown), false),
            (Io(SocketError.OperationAborted), false),
            (new IOException("The other end is closed."), false),
            (new ObjectDisposedException("stream"), false),
            (Jump(innerException: null), false),
            (Jump(new SocketException((int)SocketError.ConnectionReset)), false),
        ];
        var wrong = new List<string>();
        foreach ((Exception thrown, bool isLoss) in rows)
        {
            var stream = new PlayedStream { HoldsWrites = true, WriteFailureOnClose = failsBefore ? null : thrown };
            await using TerminalPump pump = Start(stream);
            await WriteAsync(pump, "key");
            PlayedWrite write = await stream.NextWriteAsync(Token);
            Exception? told = null;
            if (failsBefore)
            {
                write.Fail(thrown);
                told = await UntilSendingFailsAsync(pump);
            }

            stream.Say("bye");
            stream.End();
            Exception? cause = await EndAsync(pump);
            Assert.Equal("bye", await ReadTextAsync(pump, 3));
            Exception? last = await Record.ExceptionAsync(async () => Assert.Equal(0, await pump.ReadAsync(new byte[1], Token)));
            Exception? behind = await SendingFailureAsync(pump);

            // From the failure on every call that sends something throws it, and when it is the cause it is the same object. When
            // it is not, those behind the end are told of an orderly one.
            bool isRight =
                (told is null || IsMadeOf(told, thrown))
                && (
                    isLoss
                        ? cause is RemoteConnectionException { IsTransient: true }
                            && IsMadeOf(cause, thrown)
                            && ReferenceEquals(cause, last)
                            && ReferenceEquals(cause, behind)
                            && (told is null || ReferenceEquals(cause, told))
                        : cause is null && last is null && behind is RemoteConnectionException { IsTransient: false }
                );
            if (!isRight)
            {
                SocketError? error = (thrown.InnerException as SocketException)?.SocketErrorCode;
                wrong.Add($"{thrown.GetType().Name} {error}: {cause}, {last}, {behind}");
            }
        }

        Assert.Empty(wrong);

        static RemoteConnectionException Jump(Exception? innerException) =>
            new("The jump host is gone.", isTransient: true, innerException: innerException);

        static bool IsMadeOf(Exception told, Exception thrown) =>
            ReferenceEquals(thrown, thrown is RemoteException ? told : told.InnerException);
    }

    // The receive loop meets nothing: a far end that is gone without a word, behind a firewall say.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_write_that_fails_ends_the_session_when_nothing_comes_for_a_second(bool isOurs)
    {
        Exception thrown = isOurs ? new RemoteTimeoutException("The jump host is silent.") : Io(SocketError.TimedOut);
        var stream = new PlayedStream { HoldsWrites = true };
        await using TerminalPump pump = Start(stream);
        Task<int> read = pump.ReadAsync(new byte[1], Token).AsTask();
        await WriteAsync(pump, "key");
        (await stream.NextWriteAsync(Token)).Fail(thrown);

        await _clock.AdvanceWhenArmedAsync(Second - Tick);
        Assert.False(read.IsCompleted);
        Assert.False(pump.Completion.IsCompleted);
        Assert.Equal(0, stream.Closings);
        _clock.Advance(Tick);

        Exception? cause = await EndAsync(pump);
        Assert.Same(cause, await Record.ExceptionAsync(() => read));
        await ExpectFailureAsync(pump, "", cause);
        if (isOurs)
        {
            Assert.Same(thrown, cause);
        }
        else
        {
            RemoteConnectionException lost = Assert.IsType<RemoteConnectionException>(cause);
            Assert.Equal($"The connection to {Endpoint} broke while writing: TimedOut.", lost.Message);
            Assert.Same(thrown, lost.InnerException);
            Assert.True(lost.IsTransient);
        }
    }

    // Nobody reads, and behind a write that failed more came than is kept for a reader, so the receive loop waits for room when
    // the time is up. It asks nothing more of a stream that is being closed.
    [Fact(Timeout = Limit)]
    public async Task The_stream_is_not_read_once_the_session_is_over()
    {
        const int Pieces = 16 * 1024 * 1024 / Piece;
        using var dealtWith = new SemaphoreSlim(0);
        var stream = new PlayedStream { HoldsWrites = true };
        TerminalPump pump = Start(stream, decoded: () => dealtWith.Release());
        await WriteAsync(pump, "key");
        (await stream.NextWriteAsync(Token)).Fail(Io(SocketError.TimedOut));
        byte[] piece = new byte[Piece];
        for (int i = 0; i <= Pieces; i++)
        {
            stream.Say(piece);
        }

        for (int i = 0; i < Pieces; i++)
        {
            await dealtWith.WaitAsync(Token);
        }

        await _clock.AdvanceWhenArmedAsync(Second);
        Assert.IsType<RemoteConnectionException>(await EndAsync(pump));
        await pump.DisposeAsync();
        Assert.Equal(Pieces, stream.Reads);
    }

    // One waits for room and one for its turn, while the write before them does not end.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Writes_that_wait_are_told_of_a_failure_at_once(bool isOfTheWrite)
    {
        var stream = new PlayedStream { HoldsWrites = true, IgnoresClosing = true };
        TerminalPump pump = Start(stream);
        Task first = pump.WriteAsync(new byte[200_000], Token).AsTask();
        Task second = pump.WriteAsync(new byte[1], Token).AsTask();
        PlayedWrite write = await stream.NextWriteAsync(Token);
        Exception thrown = Io(SocketError.ConnectionReset);
        if (isOfTheWrite)
        {
            write.Fail(thrown);
        }
        else
        {
            stream.Break(thrown);
        }

        foreach (Task waiting in new[] { first, second })
        {
            Exception? told = await Record.ExceptionAsync(() => waiting.WaitAsync(Token));
            Assert.Same(thrown, Assert.IsType<RemoteConnectionException>(told).InnerException);
        }

        // What still holds the pump up ends here.
        write.Complete();
        stream.End();
        await pump.DisposeAsync();
    }

    // A write that never ends, although its stream is closed, tells nothing about the end.
    [Fact(Timeout = Limit)]
    public async Task An_orderly_end_waits_a_second_for_the_write_under_way()
    {
        var stream = new PlayedStream { HoldsWrites = true, IgnoresClosing = true };
        TerminalPump pump = Start(stream);
        await WriteAsync(pump, "key");
        PlayedWrite write = await stream.NextWriteAsync(Token);
        stream.End();

        await stream.Closed.WaitAsync(Token);
        await _clock.AdvanceWhenArmedAsync(Second - Tick);
        Assert.False(pump.Completion.IsCompleted);
        _clock.Advance(Tick);
        Assert.Null(await EndAsync(pump));

        write.Complete();
        await pump.DisposeAsync();
    }

    // Nothing can be answered after a write has failed. So the far end's questions are dropped, and that it asks more of them
    // than may wait for an answer is no reason to end the session before its last words were read.
    [Fact(Timeout = Limit)]
    public async Task Behind_a_write_that_failed_nothing_is_answered()
    {
        var stream = new PlayedStream { HoldsWrites = true };
        await using TerminalPump pump = Start(stream, new AskingCodec(), new RemoteLimits { MaxPendingReplies = 2 });
        await WriteAsync(pump, "key");
        (await stream.NextWriteAsync(Token)).Fail(Io(SocketError.Shutdown));
        await UntilSendingFailsAsync(pump);

        stream.Say("one????");
        stream.Say("????two");
        stream.End();

        Assert.Equal("onetwo", await ReadTextAsync(pump, 6));
        Assert.Null(await EndAsync(pump));
    }

    // The text before the breach came first and is read first, that of the same read included. Nothing behind it is looked at.
    [Fact(Timeout = Limit)]
    public async Task A_breach_ends_the_session_behind_the_text_before_it()
    {
        var codec = new AskingCodec();
        var stream = new PlayedStream();
        TerminalPump pump = Start(stream, codec);
        stream.Say("be");
        stream.Say("fore#behind");
        stream.Say("further");

        Exception? breach = await EndAsync(pump);
        Assert.Same(codec.Breach, breach);
        await ExpectFailureAsync(pump, "before", breach);
        await pump.DisposeAsync();
        Assert.False(codec.WasCalledTooLate);
    }

    // Three may wait here. One that is being written waits as well, until the write has ended.
    [Fact(Timeout = Limit)]
    public async Task More_answers_than_the_limit_may_not_wait()
    {
        var journal = new TerminalJournal(LogLevel.Information);
        var stream = new PlayedStream { HoldsWrites = true };
        await using TerminalPump pump = Start(stream, new AskingCodec(), new RemoteLimits { MaxPendingReplies = 3 }, journal);
        stream.Say("a?");
        PlayedWrite write = await stream.NextWriteAsync(Token);
        stream.Say("b??");
        Assert.Equal("ab", await ReadTextAsync(pump, 2));
        write.Complete();
        write = await stream.NextWriteAsync(Token);
        Assert.Equal("!!", write.Text);

        // The first one has left, which makes room for one more and not for two.
        stream.Say("c?");
        Assert.Equal("c", await ReadTextAsync(pump, 1));
        Assert.False(pump.Completion.IsCompleted);
        stream.Say("d?e");

        RemoteProtocolException breach = Assert.IsType<RemoteProtocolException>(await EndAsync(pump));
        Assert.Equal(nameof(RemoteLimits.MaxPendingReplies), breach.Limit);
        Assert.Contains("MaxPendingReplies is 3", breach.Message, StringComparison.Ordinal);
        Assert.Equal(Endpoint, breach.Endpoint);
        await ExpectFailureAsync(pump, "de", breach);
        string warning = Assert.Single(journal.At(LogLevel.Warning));
        Assert.Contains("MaxPendingReplies is 3", warning, StringComparison.Ordinal);
    }

    // Three writes that wait, a break that passes them, and one without a byte, which has nothing to wait for. The codec writes
    // each byte twice, and nothing may come between the two.
    [Fact(Timeout = Limit)]
    public async Task Writes_take_turns_and_a_post_passes_them_without_cutting_a_pair()
    {
        const int Length = 100_000;
        var wire = new MemoryDuplex(capacity: 1_001);
        await using TerminalPump pump = Start(wire.First, new AskingCodec());
        Task[] writes = [.. "abc".Select(letter => pump.WriteAsync(Run(letter, Length), Token).AsTask())];
        await pump.PostAsync(static (output, _) => output.WriteBytes("<>"u8), 0, Token);
        Assert.True(pump.WriteAsync(ReadOnlyMemory<byte>.Empty, Token).AsTask().IsCompletedSuccessfully);
        Assert.All(writes, static write => Assert.False(write.IsCompleted));

        string heard = Encoding.Latin1.GetString(await ReceiveAsync(wire.Second, (6 * Length) + 2));
        await Task.WhenAll(writes);

        // Nothing was heard before the post, so it stands behind what the two buffers of 64 KiB hold at most.
        int post = heard.IndexOf("<>", StringComparison.Ordinal);
        Assert.InRange(post, 0, 2 * 64 * 1024);
        Assert.Equal(0, post % 2);
        Assert.Equal(
            new string('a', 2 * Length) + new string('b', 2 * Length) + new string('c', 2 * Length),
            heard.Remove(post, 2)
        );

        static byte[] Run(char letter, int length) => Encoding.Latin1.GetBytes(new string(letter, length));
    }

    // There is room as soon as the stream has begun to take what had gathered, and what comes next need not wait until it has.
    [Fact(Timeout = Limit)]
    public async Task There_is_room_while_the_stream_takes_what_had_gathered()
    {
        var stream = new PlayedStream { HoldsWrites = true };
        await using TerminalPump pump = Start(stream);
        // What is posted is written under the lock of the pump, so the write waits for room before the loop can make any.
        Task write = Task.CompletedTask;
        await pump.PostAsync((_, _) => write = pump.WriteAsync(new byte[100_000], Token).AsTask(), 0, Token);
        PlayedWrite held = await stream.NextWriteAsync(Token);

        await write.WaitAsync(Token);

        held.Complete();
        (await stream.NextWriteAsync(Token)).Complete();
    }

    // The next write in the queue has the turn as soon as the one before it has ended, though it does not run yet. One that is
    // called just then stands behind it.
    [Fact(Timeout = Limit)]
    public async Task A_write_that_is_called_as_the_turn_passes_on_does_not_go_ahead()
    {
        byte[] sent = Noise(200_000, seed: 5);
        var stream = new PlayedStream { HoldsWrites = true };
        await using TerminalPump pump = Start(stream);
        await pump.WriteAsync(sent.AsMemory(0, 1), Token);
        PlayedWrite held = await stream.NextWriteAsync(Token);
        Task first = pump.WriteAsync(sent.AsMemory(1, 100_000), Token).AsTask();
        Task second = pump.WriteAsync(sent.AsMemory(100_001, 99_998), Token).AsTask();
        held.Complete();
        await first.WaitAsync(Token);
        Task third = pump.WriteAsync(sent.AsMemory(199_999), Token).AsTask();

        string expected = Encoding.Latin1.GetString(sent);
        var received = new StringBuilder(held.Text);
        while (received.Length < expected.Length)
        {
            held = await stream.NextWriteAsync(Token);
            received.Append(held.Text);
            held.Complete();
        }

        await Task.WhenAll(second, third).WaitAsync(Token);
        Assert.Equal(expected, received.ToString());
    }

    // Whoever goes on behind the write that is next in the queue may block its thread. The write before it ends all the same.
    [Fact(Timeout = Limit)]
    public async Task A_write_does_not_wait_for_what_the_caller_of_the_next_one_does()
    {
        using var released = new ManualResetEventSlim();
        var stream = new PlayedStream { HoldsWrites = true };
        await using TerminalPump pump = Start(stream);
        await WriteAsync(pump, "a");
        PlayedWrite held = await stream.NextWriteAsync(Token);
        Task first = pump.WriteAsync(new byte[100_000], Token).AsTask();
        Task<bool> second = GoOnBehindAsync(pump.WriteAsync(new byte[1], Token));
        Assert.False(first.IsCompleted);
        held.Complete();

        held = await stream.NextWriteAsync(Token);
        await first.WaitAsync(Token);
        released.Set();
        bool wasReleased = await second;
        held.Complete();
        (await stream.NextWriteAsync(Token)).Complete();
        Assert.True(wasReleased, "The caller of the second write held up the first.");

        async Task<bool> GoOnBehindAsync(ValueTask write)
        {
            await write.ConfigureAwait(false);
            return released.Wait(TimeSpan.FromSeconds(5), Token);
        }
    }

    // The first is on its way and is sent as far as it was taken. The second waits in the queue, sends nothing and leaves at
    // once, and so does the third, whose token fires first. The fourth gets its turn.
    [Fact(Timeout = Limit)]
    public async Task A_write_that_is_cancelled_holds_nobody_up()
    {
        var wire = new MemoryDuplex(capacity: 1_000);
        await using TerminalPump pump = Start(wire.First);
        using var cancelFirst = new CancellationTokenSource();
        using var cancelSecond = new CancellationTokenSource();
        using var cancelThird = new CancellationTokenSource();
        Task first = pump.WriteAsync(Encoding.Latin1.GetBytes(new string('1', 300_000)), cancelFirst.Token).AsTask();
        Task second = pump.WriteAsync("2"u8.ToArray(), cancelSecond.Token).AsTask();
        Task third = pump.WriteAsync("3"u8.ToArray(), cancelThird.Token).AsTask();
        Task fourth = pump.WriteAsync("4"u8.ToArray(), Token).AsTask();

        await cancelThird.CancelAsync();
        await ExpectCancelledAsync(third, cancelThird.Token);
        await cancelSecond.CancelAsync();
        await ExpectCancelledAsync(second, cancelSecond.Token);
        Assert.False(first.IsCompleted);
        Assert.False(fourth.IsCompleted);
        await cancelFirst.CancelAsync();
        await ExpectCancelledAsync(first, cancelFirst.Token);
        await ExpectCancelledAsync(pump.WriteAsync("5"u8.ToArray(), cancelFirst.Token).AsTask(), cancelFirst.Token);

        var heard = new StringBuilder();
        byte[] buffer = new byte[4_096];
        while (heard.Length == 0 || heard[^1] != '4')
        {
            heard.Append(Encoding.Latin1.GetString(buffer, 0, await wire.Second.ReadAsync(buffer, Token)));
        }

        await fourth;
        string sent = heard.ToString();
        Assert.InRange(sent.Length - 1, 1, 2 * 64 * 1024);
        Assert.Equal(new string('1', sent.Length - 1) + "4", sent);

        static async Task ExpectCancelledAsync(Task write, CancellationToken token)
        {
            OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                write.WaitAsync(Token)
            );
            Assert.Equal(token, cancelled.CancellationToken);
        }
    }

    // The write under way and what has gathered behind it, without the help of the clock.
    [Fact(Timeout = Limit)]
    public async Task What_was_accepted_leaves_before_a_disposal_ends_the_session()
    {
        var stream = new PlayedStream { HoldsWrites = true };
        TerminalPump pump = Start(stream);
        await WriteAsync(pump, "one");
        PlayedWrite write = await stream.NextWriteAsync(Token);
        await WriteAsync(pump, "two");
        await WriteAsync(pump, "three");

        Task disposing = pump.DisposeAsync().AsTask();
        write.Complete();
        write = await stream.NextWriteAsync(Token);
        Assert.Equal("twothree", write.Text);
        Assert.False(disposing.IsCompleted);
        Assert.Equal(0, stream.Closings);
        write.Complete();
        await disposing.WaitAsync(Token);

        Assert.Equal(new TerminalExit(), await pump.Completion);
        Assert.Equal((1, 0), (stream.Closings, stream.Disposals));
    }

    // Every call that waits ends at once, and the disposal itself after two seconds at most, although the stream takes no notice
    // of being closed. What its calls may still use is left to them: the read here has a part of its bytes already, and they
    // stay.
    [Fact(Timeout = Limit)]
    public async Task A_stream_that_ignores_its_closing_holds_a_disposal_up_for_two_seconds()
    {
        int told = 0;
        var codec = new AskingCodec();
        var stream = new PlayedStream { HoldsWrites = true, IgnoresClosing = true };
        TerminalPump pump = Start(stream, codec, decoded: () => Interlocked.Increment(ref told));
        Task<int> read = pump.ReadAsync(new byte[1], Token).AsTask();
        Task first = pump.WriteAsync(new byte[200_000], Token).AsTask();
        Task second = pump.WriteAsync(new byte[1], Token).AsTask();
        PlayedWrite write = await stream.NextWriteAsync(Token);
        await stream.ReadBegun.WaitAsync(Token);
        stream.ReadBuffer.Span.Fill(0xA5);

        Task disposing = pump.DisposeAsync().AsTask();
        Task again = pump.DisposeAsync().AsTask();
        foreach (Task call in new[] { read, first, second })
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(() => call.WaitAsync(Token));
        }

        // The first second is for what was accepted.
        await _clock.AdvanceWhenArmedAsync(Second - Tick);
        Assert.False(pump.Completion.IsCompleted);
        Assert.Equal(0, stream.Closings);
        _clock.Advance(Tick);
        Assert.Null(await EndAsync(pump));
        await stream.Closed.WaitAsync(Token);

        // The other one is for the stream and the loops.
        await _clock.AdvanceWhenArmedAsync(Second - Tick);
        Assert.False(disposing.IsCompleted);
        Assert.False(again.IsCompleted);
        _clock.Advance(Tick);
        await disposing.WaitAsync(Token);
        await again.WaitAsync(Token);

        Assert.Equal((1, 0), (stream.Closings, stream.Disposals));
        Assert.False(stream.ReadBuffer.Span.ContainsAnyExcept((byte)0xA5));
        Assert.Equal(0, codec.Disposals);

        // What the read brings in the end reaches nobody.
        stream.Say("late?");
        write.Complete();
        await stream.IdleAsync(Token);
        Assert.Equal(0, told);
        Assert.Equal(0, codec.Answers);
        Assert.IsType<ObjectDisposedException>(await SendingFailureAsync(pump));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => pump.ReadAsync(new byte[1], Token).AsTask());
    }

    // Both loops have ended, but not the stream's own DisposeAsync, as with a jump host that no longer answers.
    [Fact(Timeout = Limit)]
    public async Task A_closing_that_does_not_end_holds_a_disposal_up_for_a_second()
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new PlayedStream { ClosingEnds = closed.Task };
        TerminalPump pump = Start(stream);
        stream.Break(Io(SocketError.ConnectionReset));
        Assert.NotNull(await EndAsync(pump));

        Task disposing = pump.DisposeAsync().AsTask();
        await _clock.AdvanceWhenArmedAsync(Second - Tick);
        Assert.False(disposing.IsCompleted);
        _clock.Advance(Tick);
        await disposing.WaitAsync(Token);
        closed.SetResult();
    }

    // The stream may be the application's own.
    [Fact(Timeout = Limit)]
    public async Task A_closing_that_blocks_its_thread_holds_no_end_up()
    {
        using var released = new ManualResetEventSlim();
        var stream = new PlayedStream { ClosingBlocks = released };
        TerminalPump pump = Start(stream);
        Task<int> read = pump.ReadAsync(new byte[1], Token).AsTask();
        stream.End();
        try
        {
            Assert.Null(await EndAsync(pump));
            Assert.Equal(0, await read.WaitAsync(Token));
            Assert.False(stream.Closed.IsCompleted, "The end came only when the stream was closed.");
        }
        finally
        {
            released.Set();
        }

        await pump.DisposeAsync();
    }

    // A logger holds the receive loop between a read and the callback for longer than the disposal takes.
    [Fact(Timeout = Limit)]
    public async Task No_callback_comes_once_a_disposal_has_ended()
    {
        int told = 0;
        using var logger = new HoldingLogger("Received 4 bytes");
        var stream = new PlayedStream();
        TerminalPump pump = Start(stream, logger: logger, decoded: () => Interlocked.Increment(ref told));
        stream.Say("text");
        await logger.Held.WaitAsync(Token);

        Task disposing = pump.DisposeAsync().AsTask();
        while (!disposing.IsCompleted)
        {
            _clock.Advance(Second);
            await Task.Delay(1, Token);
        }

        logger.Release();
        await Task.Delay(20, Token);
        Assert.Equal(0, told);
    }

    // What a session shows may be a password, and the pool hands an array on as it is. By now somebody else may have this one, so
    // only that very text counts.
    [Fact(Timeout = Limit)]
    public async Task What_was_received_is_not_left_in_the_pool()
    {
        byte[] secret = Noise(64, seed: 4);
        var stream = new PlayedStream();
        TerminalPump pump = Start(stream);
        stream.Say(secret);
        Assert.Equal(secret, await ReadAsync(pump, secret.Length));
        Memory<byte> array = stream.ReadBuffer;
        Assert.Equal(0, array.Span.IndexOf(secret));

        await pump.DisposeAsync();
        Assert.Equal(-1, array.Span.IndexOf(secret));
    }

    // What was accepted cannot leave any more, so nobody waits for that.
    [Fact(Timeout = Limit)]
    public async Task A_disposal_takes_no_time_once_a_write_has_failed()
    {
        var stream = new PlayedStream { HoldsWrites = true };
        TerminalPump pump = Start(stream);
        await WriteAsync(pump, "one");
        PlayedWrite write = await stream.NextWriteAsync(Token);
        await WriteAsync(pump, "two");
        write.Fail(Io(SocketError.ConnectionReset));

        // The second in which the far end may still say why has begun, and it ends here.
        await _clock.AdvanceWhenArmedAsync(Tick);
        await pump.DisposeAsync().AsTask().WaitAsync(Token);

        Assert.Null(await EndAsync(pump));
        Assert.Equal((1, 0), (stream.Closings, stream.Disposals));
    }

    // A route that made a connection of its own ends that one with its stream, and only DisposeAsync can wait for it. The codec
    // goes when nobody can call it any more, and that does not wait for a disposal: an application may keep a terminal that has
    // ended for as long as it shows its text.
    [Theory(Timeout = Limit)]
    [InlineData("an end")]
    [InlineData("a failure")]
    [InlineData("a disposal")]
    public async Task However_a_session_ends_its_stream_is_closed_once_and_asynchronously(string how)
    {
        var codec = new AskingCodec();
        var stream = new PlayedStream();
        TerminalPump pump = Start(stream, codec);
        switch (how)
        {
            case "an end":
                stream.End();
                Assert.Null(await EndAsync(pump));
                break;
            case "a failure":
                stream.Break(Io(SocketError.ConnectionReset));
                Assert.NotNull(await EndAsync(pump));
                break;
            default:
                await pump.DisposeAsync();
                break;
        }

        await codec.Disposed.WaitAsync(Token);
        await pump.DisposeAsync();
        await pump.DisposeAsync();

        Assert.Equal((1, 0), (stream.Closings, stream.Disposals));
        Assert.Equal(1, codec.Disposals);
        Assert.False(codec.WasCalledTooLate);
        Assert.Equal(how != "a failure", pump.Completion.IsCompletedSuccessfully);
    }

    // The session is over, and that its stream could not be closed changes nothing about how.
    [Fact(Timeout = Limit)]
    public async Task What_a_stream_throws_when_it_is_closed_is_logged_and_nothing_else()
    {
        var journal = new TerminalJournal(LogLevel.Debug);
        var stream = new PlayedStream { CloseFailure = new IOException("The words of the stream.") };
        TerminalPump pump = Start(stream, logger: journal);

        await pump.DisposeAsync();

        Assert.Equal(new TerminalExit(), await pump.Completion);
        Assert.Equal(
            $"The connection to {Endpoint} failed as it was closed: IOException.",
            Assert.Single(journal.At(LogLevel.Debug))
        );
    }

    // An application often waits for the end and then closes, in one method.
    [Fact(Timeout = Limit)]
    public async Task Waiting_for_the_end_and_disposing_behind_it_do_not_wait_for_each_other()
    {
        var wire = new MemoryDuplex();
        TerminalPump pump = Start(wire.First);
        Task closing = CloseBehindTheEndAsync();
        wire.Second.EndWriting();
        await closing.WaitAsync(Token);

        async Task CloseBehindTheEndAsync()
        {
            await pump.Completion;
            await pump.DisposeAsync();
        }
    }

    private TerminalPump Start(
        Stream stream,
        ITerminalCodec? codec = null,
        RemoteLimits? limits = null,
        ISimpleLogger? logger = null,
        Action? decoded = null,
        Action<WireBuffer>? first = null
    )
    {
        var dialer = new TerminalDialer
        {
            Endpoint = Endpoint,
            Protocol = "raw TCP",
            Route = ConnectionRoute.Direct,
            ConnectTimeout = Timeout.InfiniteTimeSpan,
            KeepAliveInterval = TimeSpan.Zero,
            Limits = limits ?? RemoteLimits.Default,
            Time = _clock,
            Logger = logger,
        };
        var pump = new TerminalPump(stream, codec ?? new PlainCodec(), dialer, decoded);
        pump.Start(first);
        return pump;
    }

    private static IOException Io(SocketError code) => new("The words of the system.", new SocketException((int)code));

    // How the session has ended, null for an orderly end.
    private static async Task<Exception?> EndAsync(TerminalPump pump) =>
        await Record.ExceptionAsync(() => pump.Completion.WaitAsync(Token));

    // What every call that sends something throws behind the end. A size and a command are a PostAsync.
    private static async Task<Exception?> SendingFailureAsync(TerminalPump pump)
    {
        Exception? written = await Record.ExceptionAsync(() => WriteAsync(pump, "k"));
        Assert.Same(written, await Record.ExceptionAsync(() => pump.PostAsync(static (_, _) => { }, 0, Token).AsTask()));
        return written;
    }

    // For a write that fails: the send loop finds out on a thread of its own.
    private static async Task<Exception> UntilSendingFailsAsync(TerminalPump pump)
    {
        while (true)
        {
            if (await Record.ExceptionAsync(() => WriteAsync(pump, "k")) is { } failure)
            {
                return failure;
            }

            await Task.Delay(1, Token);
        }
    }

    // What is left of the text, then the failure, in each read and in each call that sends something.
    private static async Task ExpectFailureAsync(TerminalPump pump, string text, Exception? failure)
    {
        Assert.Equal(text, await ReadTextAsync(pump, text.Length));
        for (int time = 0; time < 2; time++)
        {
            Assert.Same(failure, await Record.ExceptionAsync(() => pump.ReadAsync(new byte[1], Token).AsTask()));
            Assert.Same(failure, await SendingFailureAsync(pump));
        }
    }

    private static Task WriteAsync(TerminalPump pump, string text) =>
        pump.WriteAsync(Encoding.Latin1.GetBytes(text), Token).AsTask();

    private static async Task<string> ReadTextAsync(TerminalPump pump, int length) =>
        Encoding.Latin1.GetString(await ReadAsync(pump, length));

    private static async Task<byte[]> ReadAsync(TerminalPump pump, int length)
    {
        byte[] received = new byte[length];
        for (int filled = 0; filled < length; )
        {
            int read = await pump.ReadAsync(received.AsMemory(filled), Token);
            Assert.True(read > 0, $"The output ended after {filled} of {length} bytes.");
            filled += read;
        }

        return received;
    }

    private static async Task<byte[]> ReceiveAsync(Stream stream, int length)
    {
        byte[] received = new byte[length];
        await stream.ReadExactlyAsync(received, Token);
        return received;
    }

    private static byte[] Noise(int length, int seed)
    {
        byte[] bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    // A protocol of the tests' own. The far end asks with `?`, which is answered with `!`, and `#` it may not send; everything
    // else is text. What this side sends is written twice, byte by byte, as a pair that belongs together.
    private sealed class AskingCodec : ITerminalCodec
    {
        private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _disposals;

        public RemoteProtocolException? Breach { get; private set; }

        public long Answers { get; private set; }

        public int Disposals => Volatile.Read(ref _disposals);

        public Task Disposed => _disposed.Task;

        // Behind a breach or its disposal.
        public bool WasCalledTooLate { get; private set; }

        public int Decode(Span<byte> data, WireBuffer output)
        {
            WasCalledTooLate |= Breach is not null || Disposals != 0;
            int length = 0;
            foreach (byte next in data.ToArray())
            {
                if (next == (byte)'#')
                {
                    Breach = new RemoteProtocolException("The far end sent what it may not send.", Endpoint);
                    break;
                }

                if (next == (byte)'?')
                {
                    output.WriteByte((byte)'!');
                    Answers++;
                }
                else
                {
                    data[length++] = next;
                }
            }

            return length;
        }

        public int Encode(ReadOnlySpan<byte> data, WireBuffer output, int limit)
        {
            WasCalledTooLate |= Disposals != 0;
            int taken = 0;
            while (taken < data.Length && output.Length < limit)
            {
                output.WriteByte(data[taken]);
                output.WriteByte(data[taken]);
                taken++;
            }

            return taken;
        }

        public void Dispose()
        {
            Interlocked.Increment(ref _disposals);
            _disposed.TrySetResult();
        }
    }
}

// A stream whose far end the test plays. Each read waits for the next thing that the test lets happen. A write ends at once or,
// when the test holds them, as the test says. Closing it ends the calls that are under way, as with a socket, unless it is told
// to ignore that.
internal sealed class PlayedStream : Stream
{
    private readonly Lock _gate = new();
    private readonly Channel<object> _incoming = Channel.CreateUnbounded<object>();
    private readonly Channel<PlayedWrite> _writes = Channel.CreateUnbounded<PlayedWrite>();
    private readonly TaskCompletionSource _readBegun = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private PlayedWrite? _lastWrite;
    private bool _isClosed;
    private bool _isClosingAsynchronously;
    private int _callsUnderWay;
    private int _reads;
    private int _flushes;
    private int _closings;
    private int _disposals;

    public bool HoldsWrites { get; init; }

    public bool IgnoresClosing { get; init; }

    // What a write that is held then ends with, else with an ObjectDisposedException.
    public Exception? WriteFailureOnClose { get; init; }

    // What closing it throws.
    public Exception? CloseFailure { get; init; }

    // Until then DisposeAsync does not end, or blocks the thread that called it. The calls that are under way end all the same.
    public Task ClosingEnds { get; init; } = Task.CompletedTask;

    public ManualResetEventSlim? ClosingBlocks { get; init; }

    // How many reads were begun, and where the last one wants its bytes.
    public int Reads => Volatile.Read(ref _reads);

    public Memory<byte> ReadBuffer { get; private set; }

    public Task ReadBegun => _readBegun.Task;

    public int Flushes => Volatile.Read(ref _flushes);

    // How often it was closed, with DisposeAsync and with Dispose alone.
    public int Closings => Volatile.Read(ref _closings);

    public int Disposals => Volatile.Read(ref _disposals);

    public Task Closed => _closed.Task;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    // One read brings all of it, so it is no longer than a read of the pump.
    public void Say(string text) => Say(Encoding.Latin1.GetBytes(text));

    public void Say(byte[] bytes) => _incoming.Writer.TryWrite(bytes);

    public void End() => Say(Array.Empty<byte>());

    public void Break(Exception error) => _incoming.Writer.TryWrite(error);

    // Each write once, in their order.
    public async Task<PlayedWrite> NextWriteAsync(CancellationToken cancellationToken) =>
        await _writes.Reader.ReadAsync(cancellationToken);

    // Returns when no call is under way, and whoever made the last ones has had the time to go on.
    public async Task IdleAsync(CancellationToken cancellationToken)
    {
        while (Volatile.Read(ref _callsUnderWay) != 0)
        {
            await Task.Delay(1, cancellationToken);
        }

        await Task.Delay(5, cancellationToken);
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _callsUnderWay);
        try
        {
            Interlocked.Increment(ref _reads);
            ReadBuffer = buffer;
            _readBegun.TrySetResult();
            object next = await _incoming.Reader.ReadAsync(CancellationToken.None);
            if (next is Exception error)
            {
                throw error;
            }

            byte[] bytes = (byte[])next;
            bytes.CopyTo(buffer);
            return bytes.Length;
        }
        finally
        {
            Interlocked.Decrement(ref _callsUnderWay);
        }
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _callsUnderWay);
        try
        {
            var write = new PlayedWrite(buffer.ToArray());
            bool isClosed;
            lock (_gate)
            {
                _lastWrite = write;
                isClosed = _isClosed;
            }

            if (isClosed)
            {
                write.Fail(new ObjectDisposedException(nameof(PlayedStream)));
            }
            else if (!HoldsWrites)
            {
                write.Complete();
            }

            _writes.Writer.TryWrite(write);
            await write.Ended;
        }
        finally
        {
            Interlocked.Decrement(ref _callsUnderWay);
        }
    }

    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _flushes);
        return Task.CompletedTask;
    }

    public override void Flush() => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override async ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref _closings);

        // The method of the base calls Dispose.
        _isClosingAsynchronously = true;
        await base.DisposeAsync();
        ClosingBlocks?.Wait(TimeSpan.FromSeconds(10), CancellationToken.None);
        await ClosingEnds;
        _closed.TrySetResult();
        if (CloseFailure is not null)
        {
            throw CloseFailure;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (!_isClosingAsynchronously)
        {
            Interlocked.Increment(ref _disposals);
        }

        if (!IgnoresClosing)
        {
            PlayedWrite? write;
            lock (_gate)
            {
                _isClosed = true;
                write = _lastWrite;
            }

            write?.Fail(WriteFailureOnClose ?? new ObjectDisposedException(nameof(PlayedStream)));
            _incoming.Writer.TryWrite(new ObjectDisposedException(nameof(PlayedStream)));
        }

        base.Dispose(disposing);
    }
}

// One write to a PlayedStream. The first of Complete and Fail counts.
internal sealed class PlayedWrite(byte[] bytes)
{
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Text => Encoding.Latin1.GetString(bytes);

    public Task Ended => _ended.Task;

    public void Complete() => _ended.TrySetResult();

    public void Fail(Exception error) => _ended.TrySetException(error);
}

// Blocks whoever logs a line that begins so, until the test lets it go on.
internal sealed class HoldingLogger(string start) : ISimpleLogger, IDisposable
{
    private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ManualResetEventSlim _released = new();

    public string CategoryName => "Remote.Test";

    public Task Held => _held.Task;

    public bool IsEnabled(LogLevel level) => true;

    public void Release() => _released.Set();

    public void Log(LogLevel level, string message, Exception? exception = null)
    {
        if (message.StartsWith(start, StringComparison.Ordinal))
        {
            _held.TrySetResult();
            _released.Wait(TimeSpan.FromSeconds(10), CancellationToken.None);
        }
    }

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        Log(level, message, exception);

    public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage);

    public void Dispose() => _released.Dispose();
}

// Keeps the lines of a session at a level or above it, which the test may change. The session's loops log beside one another.
internal sealed class TerminalJournal(LogLevel lowest) : ISimpleLogger
{
    private readonly ConcurrentQueue<(LogLevel Level, string Message)> _lines = new();

    public string CategoryName => "Remote.Test";

    public LogLevel Lowest { get; set; } = lowest;

    public string[] Lines => [.. _lines.Select(static line => line.Message)];

    public string[] At(LogLevel level) => [.. _lines.Where(line => line.Level == level).Select(static line => line.Message)];

    public bool IsEnabled(LogLevel level) => level >= Lowest;

    public void Log(LogLevel level, string message, Exception? exception = null) =>
        _lines.Enqueue((level, exception is null ? message : $"{message} {exception}"));

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        Log(level, message, exception);

    public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage);
}
