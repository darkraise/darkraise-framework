using System.ComponentModel;
using Darkraise.Remote;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// Breaks and the lines DTR and RTS, which a device may lack.
public sealed class SerialTerminalBreakTests
{
    private static readonly TimeSpan Length = TimeSpan.FromMilliseconds(250);

    [Fact]
    public async Task A_break_holds_the_line_for_its_time()
    {
        await using var port = new SerialTestPort();

        Task<bool> breaking = port.Terminal.SendBreakAsync(Length).AsTask();
        await port.CalledAsync("break on");
        Assert.False(breaking.IsCompleted);
        Assert.Equal(new[] { "break on" }, port.Device.Calls.ToArray());
        await port.Clock.PassAsync(Length);

        Assert.True(await breaking.WaitAsync(SerialTestPort.Limit));
        Assert.Equal(new[] { "break on", "break off" }, port.Device.Calls.ToArray());
    }

    [Theory]
    [InlineData(0, 400)]
    [InlineData(1, 1)]
    [InlineData(60_000, 60_000)]
    public async Task No_time_is_400_ms_and_60_s_are_the_most(int asked, int expected)
    {
        await using var port = new SerialTestPort();

        Task<bool> breaking = port.Terminal.SendBreakAsync(TimeSpan.FromMilliseconds(asked)).AsTask();
        await port.Clock.PassAsync(TimeSpan.FromMilliseconds(expected));

        Assert.True(await breaking.WaitAsync(SerialTestPort.Limit));
    }

    [Fact]
    public async Task A_time_below_zero_or_above_60_s_is_refused()
    {
        await using var port = new SerialTestPort();
        TimeSpan[] lengths =
        [
            TimeSpan.FromTicks(-1),
            Timeout.InfiniteTimeSpan,
            TimeSpan.MinValue,
            TimeSpan.FromSeconds(60) + TimeSpan.FromTicks(1),
            TimeSpan.MaxValue,
        ];

        foreach (TimeSpan length in lengths)
        {
            ArgumentOutOfRangeException refusal = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                port.Terminal.SendBreakAsync(length).AsTask().WaitAsync(SerialTestPort.Limit)
            );
            Assert.Equal("duration", refusal.ParamName);
        }

        Assert.Empty(port.Device.Calls);
    }

    [Fact]
    public async Task A_device_without_a_break_gives_false_and_goes_on()
    {
        await using var port = new SerialTestPort();
        port.Device.BreakError = 31;

        Assert.False(await port.Terminal.SendBreakAsync(Length).AsTask().WaitAsync(SerialTestPort.Limit));
        Assert.Equal(1, port.Device.Probes);
        await port.Terminal.WriteAsync(new byte[] { 1 }).AsTask().WaitAsync(SerialTestPort.Limit);

        Assert.Equal(new byte[] { 1 }, port.Device.Sent);
        Assert.Equal(new[] { "break on", "write" }, port.Device.Calls.ToArray());
        Assert.Contains("Debug: The serial port COM3 has no break (Windows error 31).", port.Log.Lines);
    }

    [Theory]
    [InlineData("break")]
    [InlineData("DTR")]
    [InlineData("RTS")]
    public async Task A_refusal_of_a_port_that_is_gone_is_its_loss(string what)
    {
        await using var port = new SerialTestPort();
        port.Device.BreakError = 1;
        port.Device.LineError = 1;
        port.Device.ProbeError = 22;

        RemoteConnectionException loss = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            CallAsync(port, what).WaitAsync(SerialTestPort.Limit)
        );

        Assert.Equal("The serial port COM3 was lost (Windows error 22).", loss.Message);
        Assert.Same(loss, await Record.ExceptionAsync(() => port.Terminal.Completion.WaitAsync(SerialTestPort.Limit)));
    }

    // A line that stays in a break carries nothing, whatever a probe says.
    [Fact]
    public async Task A_break_that_does_not_end_is_the_loss_of_the_port()
    {
        await using var port = new SerialTestPort();
        port.Device.ClearBreakError = 31;

        Task<bool> breaking = port.Terminal.SendBreakAsync(Length).AsTask();
        await port.Clock.PassAsync(Length);

        RemoteConnectionException loss = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            breaking.WaitAsync(SerialTestPort.Limit)
        );
        Assert.Equal("The serial port COM3 was lost (Windows error 31).", loss.Message);
        Assert.Equal(0, port.Device.Probes);
    }

    [Fact]
    public async Task A_cancelled_break_returns_at_once_and_frees_the_line()
    {
        await using var port = new SerialTestPort();
        using var cancelling = new CancellationTokenSource();

        Task<bool> breaking = port.Terminal.SendBreakAsync(Length, cancelling.Token).AsTask();
        await port.CalledAsync("break on");
        await cancelling.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => breaking.WaitAsync(SerialTestPort.Limit));
        await port.CalledAsync("break off");
        Assert.False(port.Terminal.Completion.IsCompleted);
    }

    // The driver hangs while it ends the first one, whose caller has long left.
    [Fact]
    public async Task Breaks_take_turns()
    {
        await using var port = new SerialTestPort();
        port.Device.HangingCall = "break off";
        using var cancelling = new CancellationTokenSource();

        Task<bool> first = port.Terminal.SendBreakAsync(Length, cancelling.Token).AsTask();
        await port.CalledAsync("break on");
        Task<bool> second = port.Terminal.SendBreakAsync(Length).AsTask();
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(SerialTestPort.Limit));
        await port.CalledAsync("break off");
        await Task.Delay(20);
        Assert.Equal(new[] { "break on", "break off" }, port.Device.Calls.ToArray());

        port.Device.Resume();
        await SerialTestPort.EventuallyAsync(() => port.Device.Calls.Count == 3);
        // The first break asked for a timer of this length too.
        await port.Clock.PassAsync(Length);
        await port.Clock.PassAsync(Length);
        Assert.True(await second.WaitAsync(SerialTestPort.Limit));
        Assert.Equal(new[] { "break on", "break off", "break on", "break off" }, port.Device.Calls.ToArray());
    }

    // A write that the flow control holds is just when a user needs them.
    [Fact]
    public async Task A_break_and_a_line_do_not_wait_for_a_write_nor_a_line_for_a_break()
    {
        await using var port = new SerialTestPort();
        port.Device.HoldsWrites = true;
        Task writing = port.Terminal.WriteAsync(new byte[] { 1 }).AsTask();
        await port.CalledAsync("write");

        Task<bool> breaking = port.Terminal.SendBreakAsync(Length).AsTask();
        await port.CalledAsync("break on");
        await port.Terminal.SetDtrAsync(false).AsTask().WaitAsync(SerialTestPort.Limit);
        await port.Terminal.SetRtsAsync(true).AsTask().WaitAsync(SerialTestPort.Limit);
        await port.Clock.PassAsync(Length);
        Assert.True(await breaking.WaitAsync(SerialTestPort.Limit));
        Assert.False(writing.IsCompleted);

        port.Device.FinishWrite();
        await writing.WaitAsync(SerialTestPort.Limit);
        Assert.Equal(new[] { "write", "break on", "DTR off", "RTS on", "break off" }, port.Device.Calls.ToArray());
    }

    [Fact]
    public async Task A_line_is_raised_and_lowered()
    {
        await using var port = new SerialTestPort();

        await port.Terminal.SetDtrAsync(false).AsTask().WaitAsync(SerialTestPort.Limit);
        await port.Terminal.SetDtrAsync(true).AsTask().WaitAsync(SerialTestPort.Limit);
        await port.Terminal.SetRtsAsync(false).AsTask().WaitAsync(SerialTestPort.Limit);
        await port.Terminal.SetRtsAsync(true).AsTask().WaitAsync(SerialTestPort.Limit);

        Assert.Equal(new[] { "DTR off", "DTR on", "RTS off", "RTS on" }, port.Device.Calls.ToArray());
    }

    [Theory]
    [InlineData(SerialFlowControl.DsrDtr, "DTR", "RTS")]
    [InlineData(SerialFlowControl.RtsCts, "RTS", "DTR")]
    public async Task A_line_that_the_flow_control_drives_is_not_set(SerialFlowControl flowControl, string driven, string free)
    {
        await using var port = new SerialTestPort(options => options.FlowControl = flowControl);

        InvalidOperationException refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CallAsync(port, driven).WaitAsync(SerialTestPort.Limit)
        );
        Assert.Contains(driven, refusal.Message, StringComparison.Ordinal);
        await CallAsync(port, free).WaitAsync(SerialTestPort.Limit);

        Assert.Equal(new[] { $"{free} on" }, port.Device.Calls.ToArray());
    }

    [Theory]
    [InlineData("DTR")]
    [InlineData("RTS")]
    public async Task A_line_that_the_device_refuses_is_no_loss(string line)
    {
        await using var port = new SerialTestPort();
        port.Device.LineError = 31;

        RemoteException refusal = await Assert.ThrowsAsync<RemoteException>(() =>
            CallAsync(port, line).WaitAsync(SerialTestPort.Limit)
        );

        Assert.Equal($"The serial port COM3 does not turn {line} on (Windows error 31).", refusal.Message);
        Assert.False(refusal.IsTransient);
        Assert.Null(refusal.Endpoint);
        Assert.Equal(31, Assert.IsType<Win32Exception>(refusal.InnerException).NativeErrorCode);
        Assert.Equal(1, port.Device.Probes);
        await port.Terminal.WriteAsync(new byte[] { 1 }).AsTask().WaitAsync(SerialTestPort.Limit);
        Assert.Equal(new byte[] { 1 }, port.Device.Sent);
    }

    // The driver may take its time, and the caller may be the thread of a window.
    [Theory]
    [InlineData("break", "break on")]
    [InlineData("DTR", "DTR on")]
    [InlineData("RTS", "RTS on")]
    public async Task The_caller_does_not_wait_for_a_driver_that_blocks(string what, string call)
    {
        await using var port = new SerialTestPort();
        port.Device.HangingCall = call;
        using var cancelling = new CancellationTokenSource();

        Task calling = CallAsync(port, what, cancelling.Token);
        await port.CalledAsync(call);
        Assert.False(calling.IsCompleted);
        await cancelling.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => calling.WaitAsync(SerialTestPort.Limit));
        // Else the caller was held until the driver came back, and only then saw its cancellation.
        Assert.True(port.Device.IsHanging);
        Assert.False(port.Device.HasHungToTheLimit);
    }

    private static Task CallAsync(SerialTestPort port, string what, CancellationToken cancellationToken = default) =>
        what switch
        {
            "break" => port.Terminal.SendBreakAsync(Length, cancellationToken).AsTask(),
            "DTR" => port.Terminal.SetDtrAsync(true, cancellationToken).AsTask(),
            "RTS" => port.Terminal.SetRtsAsync(true, cancellationToken).AsTask(),
            _ => throw new ArgumentOutOfRangeException(nameof(what)),
        };
}
