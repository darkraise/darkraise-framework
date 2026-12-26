using System.ComponentModel;
using Darkraise.Remote;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// How a terminal ends: by the loss of its port, or because it is disposed.
public sealed class SerialTerminalEndTests
{
    // What the drivers do was seen by others: some end the read with 995, some answer 5, 22, 31 or 1617. FileStream turns these
    // into three kinds of exceptions.
    public static TheoryData<string, string> Causes =>
        new()
        {
            { "win32 31", " (Windows error 31)" },
            { "io 1617", " (Windows error 1617)" },
            { "access denied", " (Windows error 5)" },
            { "cancelled", " (Windows error 995)" },
            { "none of Windows", "" },
        };

    [Theory]
    [MemberData(nameof(Causes))]
    public async Task A_read_that_fails_is_the_loss_of_the_port(string cause, string number)
    {
        await using var port = new SerialTestPort();
        Exception failure = Failure(cause);

        port.Device.FailRead(failure);
        await port.EndedAsync();

        await AssertLostAsync(port, failure, number);
    }

    [Theory]
    [MemberData(nameof(Causes))]
    public async Task A_write_that_fails_is_the_loss_of_the_port(string cause, string number)
    {
        await using var port = new SerialTestPort();
        port.Device.WriteFailure = Failure(cause);

        RemoteConnectionException loss = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            port.Terminal.WriteAsync(new byte[] { 1 }).AsTask().WaitAsync(SerialTestPort.Limit)
        );
        await port.EndedAsync();

        Assert.Same(loss, await AssertLostAsync(port, port.Device.WriteFailure, number));
    }

    // Windows' own driver for USB leaves the read waiting.
    [Fact]
    public async Task A_probe_finds_a_loss_that_neither_a_read_nor_a_write_shows()
    {
        await using var port = new SerialTestPort();
        port.Clock.Advance(SerialTestPort.ProbeInterval);
        await SerialTestPort.EventuallyAsync(() => port.Device.Probes == 1);
        Assert.False(port.Terminal.Completion.IsCompleted);

        port.Device.ProbeError = 22;
        port.Clock.Advance(SerialTestPort.ProbeInterval - TimeSpan.FromMilliseconds(1));
        await Task.Delay(20);
        Assert.Equal(1, port.Device.Probes);
        port.Clock.Advance(TimeSpan.FromMilliseconds(1));
        await port.EndedAsync();

        await AssertLostAsync(port, null, " (Windows error 22)");
    }

    // Whichever comes first is the loss, and the other one changes nothing.
    [Theory]
    [InlineData("the read first", 31, 31)]
    [InlineData("the probe first", 22, 22)]
    [InlineData("together", 22, 31)]
    public async Task A_read_and_a_probe_that_fail_are_one_loss(string order, int oneError, int otherError)
    {
        await using var port = new SerialTestPort();
        port.Device.HangingRead = 2;
        port.Device.Receive(1);
        await SerialTestPort.EventuallyAsync(() => port.Device.Reads == 2);
        port.Device.HangingCall = "probe";
        port.Device.ProbeError = 22;
        // The probe runs, and hangs, on the thread that lets the time pass.
        Task probing = Task.Run(() => port.Clock.Advance(SerialTestPort.ProbeInterval));
        await SerialTestPort.EventuallyAsync(() => port.Device.Probes == 1);

        // The clock stands, so the end waits for both.
        switch (order)
        {
            case "the read first":
                await port.Device.FailHangingReadAsync(new Win32Exception(31));
                await AssertIsLosingAsync();
                port.Device.Resume();
                break;
            case "the probe first":
                port.Device.Resume();
                await AssertIsLosingAsync();
                await port.Device.FailHangingReadAsync(new Win32Exception(31));
                break;
            default:
                Task failing = port.Device.FailHangingReadAsync(new Win32Exception(31));
                port.Device.Resume();
                await failing;
                break;
        }

        await probing;
        await SerialTestPort.EventuallyAsync(() => port.Terminal.Completion.IsCompleted);

        RemoteConnectionException loss = await Assert.ThrowsAsync<RemoteConnectionException>(() => port.Terminal.Completion);
        int error = Assert.IsType<Win32Exception>(loss.InnerException).NativeErrorCode;
        Assert.Contains(error, new[] { oneError, otherError });
        Assert.Equal($"The serial port COM3 was lost (Windows error {error}).", loss.Message);
        Assert.Equal(1, await port.Terminal.ReadAsync(new byte[8]).AsTask().WaitAsync(SerialTestPort.Limit));
        foreach (Func<Task> call in EveryCall(port.Terminal))
        {
            Assert.Same(loss, await Record.ExceptionAsync(() => call().WaitAsync(SerialTestPort.Limit)));
        }

        Assert.Equal(new[] { "close" }, port.Device.Calls.ToArray());

        async Task AssertIsLosingAsync()
        {
            await SerialTestPort.EventuallyAsync(() => port.Terminal.ResizeAsync(new TerminalSize(80, 24)).AsTask().IsFaulted);
            Assert.False(port.Terminal.Completion.IsCompleted);
        }
    }

    [Fact]
    public async Task A_loss_wakes_every_call_that_waits()
    {
        await using var port = new SerialTestPort();
        port.Device.HoldsWrites = true;
        Task<int> reading = port.Terminal.ReadAsync(new byte[8]).AsTask();
        Task writing = port.Terminal.WriteAsync(new byte[] { 1 }).AsTask();
        Task waiting = port.Terminal.WriteAsync(new byte[] { 2 }).AsTask();
        Task breaking = port.Terminal.SendBreakAsync(TimeSpan.FromSeconds(9)).AsTask();
        await port.CalledAsync("write");
        await port.CalledAsync("break on");

        port.Device.FailRead(new Win32Exception(31));

        Task[] calls = [reading, writing, waiting, breaking];
        Exception? loss = null;
        foreach (Task call in calls)
        {
            Exception? thrown = await Record.ExceptionAsync(() => call.WaitAsync(SerialTestPort.Limit));
            Assert.IsType<RemoteConnectionException>(thrown);
            loss ??= thrown;
            Assert.Same(loss, thrown);
        }

        Assert.Empty(port.Device.Sent);
    }

    [Fact]
    public async Task After_a_loss_every_call_throws_the_same_exception()
    {
        await using var port = new SerialTestPort(options => options.FlowControl = SerialFlowControl.DsrDtr);
        await port.LoseAsync(31);

        Exception? loss = await Record.ExceptionAsync(() => port.Terminal.Completion);
        Assert.IsType<RemoteConnectionException>(loss);
        foreach (Func<Task> call in EveryCall(port.Terminal))
        {
            Assert.Same(loss, await Record.ExceptionAsync(() => call().WaitAsync(SerialTestPort.Limit)));
        }
    }

    // An application may drop a terminal whose port is gone and never ask what became of it.
    [Fact]
    public async Task A_loss_that_nobody_asks_for_leaves_no_unobserved_exception()
    {
        var cause = new Win32Exception(31);
        int seen = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, unobserved) =>
        {
            // Those of other tests come here too.
            if (unobserved.Exception.Flatten().InnerExceptions.Any(thrown => thrown.InnerException == cause))
            {
                Interlocked.Increment(ref seen);
            }
        };
        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            WeakReference terminal = await AbandonAsync(cause);
            // The finalizer of a task that holds an exception reports it, so the terminal has to be gone first.
            await SerialTestPort.EventuallyAsync(() =>
            {
                GC.Collect();
                return !terminal.IsAlive;
            });
            GC.WaitForPendingFinalizers();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
        }

        Assert.Equal(0, seen);

        // On its own, so that nothing here still holds the terminal.
        static async Task<WeakReference> AbandonAsync(Exception cause)
        {
            var port = new SerialTestPort();
            port.Device.FailRead(cause);
            await SerialTestPort.EventuallyAsync(() => port.Terminal.Completion.IsCompleted);
            return new WeakReference(port.Terminal);
        }
    }

    // The one exception is thrown again and again. A program that goes on calling, and logs what it gets, must not log more each
    // time.
    [Fact]
    public async Task The_trace_of_the_loss_does_not_grow_with_the_calls()
    {
        await using var port = new SerialTestPort();
        await port.LoseAsync(31);
        Func<Task>[] calls = [.. EveryCall(port.Terminal), () => port.Terminal.Completion];

        var wrong = new List<string>();
        for (int i = 0; i < calls.Length; i++)
        {
            int few = await TraceAfterAsync(calls[i], times: 10);
            int many = await TraceAfterAsync(calls[i], times: 300);
            if (many != few)
            {
                wrong.Add($"Call {i}: {few} characters, then {many}");
            }
        }

        Assert.Empty(wrong);
    }

    [Fact]
    public async Task To_dispose_a_terminal_frees_its_port()
    {
        await using var port = new SerialTestPort();

        await port.Terminal.DisposeAsync().AsTask().WaitAsync(SerialTestPort.Limit);

        Assert.Equal(new[] { "close" }, port.Device.Calls.ToArray());
        Assert.True(port.Terminal.Completion.IsCompletedSuccessfully);
        Assert.Equal(new TerminalExit(), await port.Terminal.Completion);
        foreach (Func<Task> call in EveryCall(port.Terminal))
        {
            Assert.IsType<ObjectDisposedException>(await Record.ExceptionAsync(() => call().WaitAsync(SerialTestPort.Limit)));
        }

        await port.Terminal.DisposeAsync().AsTask().WaitAsync(SerialTestPort.Limit);
        Assert.Equal(new[] { "close" }, port.Device.Calls.ToArray());
    }

    [Fact]
    public async Task Two_that_dispose_it_at_once_wait_for_the_same_end()
    {
        await using var port = new SerialTestPort();
        port.Device.HangingCall = "close";

        Task first = port.Terminal.DisposeAsync().AsTask();
        Task second = port.Terminal.DisposeAsync().AsTask();
        await port.CalledAsync("close");
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);

        port.Device.Resume();
        await Task.WhenAll(first, second).WaitAsync(SerialTestPort.Limit);
        Assert.True(port.Terminal.Completion.IsCompletedSuccessfully);
        Assert.Equal(new[] { "close" }, port.Device.Calls.ToArray());
    }

    // No read waits then, but the loop that receives does.
    [Fact]
    public async Task To_dispose_a_terminal_with_1_MiB_unread_wakes_every_call_and_takes_no_time()
    {
        await using var port = new SerialTestPort();
        port.Device.HoldsWrites = true;
        await port.FillAsync();
        Task writing = port.Terminal.WriteAsync(new byte[] { 1 }).AsTask();
        Task waiting = port.Terminal.WriteAsync(new byte[] { 2 }).AsTask();
        Task breaking = port.Terminal.SendBreakAsync(TimeSpan.FromSeconds(9)).AsTask();
        await port.CalledAsync("write");
        await port.CalledAsync("break on");

        // The clock stands.
        await port.Terminal.DisposeAsync().AsTask().WaitAsync(SerialTestPort.Limit);

        Task[] calls = [writing, waiting, breaking, port.Terminal.ReadAsync(new byte[8]).AsTask()];
        foreach (Task call in calls)
        {
            Assert.IsType<ObjectDisposedException>(await Record.ExceptionAsync(() => call.WaitAsync(SerialTestPort.Limit)));
        }

        Assert.Empty(port.Device.Sent);
    }

    [Fact]
    public async Task To_dispose_a_terminal_wakes_every_call_that_waits()
    {
        await using var port = new SerialTestPort();
        port.Device.HoldsWrites = true;
        port.Device.HangingCall = "DTR on";
        Task<int> reading = port.Terminal.ReadAsync(new byte[8]).AsTask();
        Task writing = port.Terminal.WriteAsync(new byte[] { 1 }).AsTask();
        Task waiting = port.Terminal.WriteAsync(new byte[] { 2 }).AsTask();
        Task breaking = port.Terminal.SendBreakAsync(TimeSpan.FromSeconds(9)).AsTask();
        Task setting = port.Terminal.SetDtrAsync(true).AsTask();
        await port.CalledAsync("write");
        await port.CalledAsync("break on");
        await port.CalledAsync("DTR on");

        Task disposing = port.Terminal.DisposeAsync().AsTask();

        // The clock stands still, and the driver hangs: nobody waits for either.
        Task[] calls = [reading, writing, waiting, breaking, setting];
        foreach (Task call in calls)
        {
            Assert.IsType<ObjectDisposedException>(await Record.ExceptionAsync(() => call.WaitAsync(SerialTestPort.Limit)));
        }

        port.Device.Resume();
        await port.Clock.RunUntilAsync(disposing);
        Assert.Empty(port.Device.Sent);
    }

    [Fact]
    public async Task A_break_is_ended_before_the_port_is_closed()
    {
        await using var port = new SerialTestPort();
        Task breaking = port.Terminal.SendBreakAsync(TimeSpan.FromSeconds(9)).AsTask();
        await port.CalledAsync("break on");

        await port.Terminal.DisposeAsync().AsTask().WaitAsync(SerialTestPort.Limit);

        Assert.Equal(new[] { "break on", "break off", "close" }, port.Device.Calls.ToArray());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => breaking.WaitAsync(SerialTestPort.Limit));
    }

    [Fact]
    public async Task A_terminal_that_is_disposed_after_a_loss_is_disposed_and_stays_lost()
    {
        await using var port = new SerialTestPort();
        port.Device.Receive(1);
        await SerialTestPort.EventuallyAsync(() => port.Device.Reads == 2);
        await port.LoseAsync(31);

        await port.Terminal.DisposeAsync().AsTask().WaitAsync(SerialTestPort.Limit);

        Assert.IsType<RemoteConnectionException>(await Record.ExceptionAsync(() => port.Terminal.Completion));
        foreach (Func<Task> call in EveryCall(port.Terminal))
        {
            Assert.IsType<ObjectDisposedException>(await Record.ExceptionAsync(() => call().WaitAsync(SerialTestPort.Limit)));
        }
    }

    [Fact]
    public async Task What_a_driver_throws_at_the_close_ends_nothing_else()
    {
        await using var port = new SerialTestPort();
        port.Device.CloseFailure = new IOException("no");

        await port.Terminal.DisposeAsync().AsTask().WaitAsync(SerialTestPort.Limit);

        Assert.True(port.Terminal.Completion.IsCompletedSuccessfully);
    }

    // The read and the write do not end when they are cancelled, and the close does not come back.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_driver_that_hangs_costs_two_seconds(bool isLost)
    {
        await using var port = new SerialTestPort();
        port.Device.IgnoresTokens = true;
        port.Device.HoldsWrites = true;
        port.Device.HangingCall = "close";
        await SerialTestPort.EventuallyAsync(() => port.Device.Reads == 1);
        port.Device.Receive(1);
        await SerialTestPort.EventuallyAsync(() => port.Device.Reads == 2);
        Task writing = port.Terminal.WriteAsync(new byte[] { 1 }).AsTask();
        await port.CalledAsync("write");

        if (isLost)
        {
            port.Device.ProbeError = 31;
            port.Clock.Advance(SerialTestPort.ProbeInterval);
        }

        DateTimeOffset start = port.Clock.GetUtcNow();
        Task disposing = isLost ? port.Terminal.Completion : port.Terminal.DisposeAsync().AsTask();
        await Assert.ThrowsAnyAsync<Exception>(() => writing.WaitAsync(SerialTestPort.Limit));
        Assert.False(disposing.IsCompleted);
        Assert.Equal(start, port.Clock.GetUtcNow());

        await port.Clock.PassAsync(TimeSpan.FromSeconds(1));
        await port.CalledAsync("close");
        // Who sees it settled may open the port again.
        Assert.False(port.Terminal.Completion.IsCompleted);
        await port.Clock.PassAsync(TimeSpan.FromSeconds(1));

        await SerialTestPort.EventuallyAsync(() => disposing.IsCompleted);
        Assert.Equal(TimeSpan.FromSeconds(2), port.Clock.GetUtcNow() - start);
        Assert.Equal(isLost, port.Terminal.Completion.IsFaulted);
    }

    // The driver does not come back from the question whether the port is there, or from the call that starts a read.
    [Theory]
    [InlineData("probe")]
    [InlineData("read")]
    public async Task A_call_that_blocks_in_the_driver_holds_no_write_and_costs_two_seconds(string call)
    {
        await using var port = new SerialTestPort();
        port.Clock.FiresOnPool = true;
        port.Device.HangingCall = call;
        port.Device.Receive(1);
        port.Clock.Advance(SerialTestPort.ProbeInterval);
        await SerialTestPort.EventuallyAsync(() => port.Device.IsHanging);
        port.Device.HangingCall = "close";

        await port.Terminal.WriteAsync(new byte[] { 1, 2 }).AsTask().WaitAsync(SerialTestPort.Limit);
        Assert.Equal(new byte[] { 1, 2 }, port.Device.Sent);
        Assert.True(port.Device.IsHanging);

        DateTimeOffset start = port.Clock.GetUtcNow();
        Task disposing = port.Terminal.DisposeAsync().AsTask();
        await port.Clock.PassAsync(TimeSpan.FromSeconds(1));
        await port.CalledAsync("close");
        Assert.False(port.Terminal.Completion.IsCompleted);
        await port.Clock.PassAsync(TimeSpan.FromSeconds(1));

        await disposing.WaitAsync(SerialTestPort.Limit);
        Assert.Equal(TimeSpan.FromSeconds(2), port.Clock.GetUtcNow() - start);
        Assert.True(port.Terminal.Completion.IsCompletedSuccessfully);
    }

    // The end waits for the loops and for the calls of the driver. The clock stands still, so it would never come if one of
    // these ran what an application has put behind its call.
    [Theory]
    [InlineData("read")]
    [InlineData("write")]
    [InlineData("break")]
    [InlineData("completion")]
    public async Task What_stands_behind_a_call_may_block_until_the_end(string what)
    {
        await using var port = new SerialTestPort();
        port.Device.HoldsWrites = true;
        Task call = what switch
        {
            "read" => port.Terminal.ReadAsync(new byte[8]).AsTask(),
            "write" => port.Terminal.WriteAsync(new byte[] { 1 }).AsTask(),
            "break" => port.Terminal.SendBreakAsync(TimeSpan.FromSeconds(9)).AsTask(),
            "completion" => port.Terminal.Completion,
            _ => throw new ArgumentOutOfRangeException(nameof(what)),
        };
        Task<bool> hasEnded = BlockUntilTheEndAsync(call, port.Terminal);
        Assert.False(call.IsCompleted);

        switch (what)
        {
            case "read":
                port.Device.Receive(1);
                break;
            case "write":
                port.Device.FinishWrite();
                break;
            case "break":
                await port.Clock.PassAsync(TimeSpan.FromSeconds(9));
                break;
            default:
                port.Device.FailRead(new Win32Exception(31));
                break;
        }

        // One limit for the call and one for the end behind it.
        Assert.True(await hasEnded.WaitAsync(2 * SerialTestPort.Limit));
    }

    private static Exception Failure(string cause) =>
        cause switch
        {
            "win32 31" => new Win32Exception(31),
            "io 1617" => new IOException("The device was removed.", unchecked((int)0x80070651)),
            "access denied" => new UnauthorizedAccessException(),
            "cancelled" => new OperationCanceledException(),
            "none of Windows" => new InvalidOperationException(),
            _ => throw new ArgumentOutOfRangeException(nameof(cause)),
        };

    private static async Task<RemoteConnectionException> AssertLostAsync(SerialTestPort port, Exception? cause, string number)
    {
        RemoteConnectionException loss = await Assert.ThrowsAsync<RemoteConnectionException>(() => port.Terminal.Completion);
        Assert.Equal($"The serial port COM3 was lost{number}.", loss.Message);
        Assert.True(loss.IsTransient);
        Assert.Null(loss.Phase);
        Assert.Null(loss.Endpoint);
        if (cause is not null)
        {
            Assert.Same(cause, loss.InnerException);
        }

        Assert.Same(
            loss,
            await Record.ExceptionAsync(() => port.Terminal.ReadAsync(new byte[8]).AsTask().WaitAsync(SerialTestPort.Limit))
        );
        return loss;
    }

    // On the thread that ends the call, if that lets it.
    private static Task<bool> BlockUntilTheEndAsync(Task call, SerialTerminal terminal) =>
        call.ContinueWith(
            _ => terminal.DisposeAsync().AsTask().Wait(SerialTestPort.Limit),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );

    private static Func<Task>[] EveryCall(SerialTerminal terminal) =>
        [
            async () => await terminal.ReadAsync(new byte[8]),
            async () => await terminal.WriteAsync(new byte[] { 1 }),
            async () => await terminal.WriteAsync(ReadOnlyMemory<byte>.Empty),
            async () => await terminal.ResizeAsync(new TerminalSize(80, 24)),
            async () => await terminal.SendBreakAsync(TimeSpan.Zero),
            async () => await terminal.SetDtrAsync(true),
            async () => await terminal.SetRtsAsync(true),
        ];

    private static async Task<int> TraceAfterAsync(Func<Task> call, int times)
    {
        Exception? thrown = null;
        for (int i = 0; i < times; i++)
        {
            thrown = await Record.ExceptionAsync(call);
        }

        return Assert.IsType<RemoteConnectionException>(thrown).StackTrace!.Length;
    }
}
