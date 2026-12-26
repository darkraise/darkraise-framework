using System.ComponentModel;
using Darkraise.Remote;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

public sealed class SerialTerminalWriteTests
{
    private const int LongestPiece = 4096;

    [Fact]
    public async Task A_write_reaches_the_driver_in_pieces_of_4_KB_at_most()
    {
        await using var port = new SerialTestPort();
        byte[] sent = SerialTestPort.Pattern(2 * LongestPiece + 1);

        await port.Terminal.WriteAsync(sent).AsTask().WaitAsync(SerialTestPort.Limit);
        await port.Terminal.WriteAsync(sent.AsMemory(0, LongestPiece)).AsTask().WaitAsync(SerialTestPort.Limit);

        Assert.Equal(new[] { LongestPiece, LongestPiece, 1, LongestPiece }, port.Device.Pieces.ToArray());
        byte[] expected = [.. sent, .. sent[..LongestPiece]];
        Assert.Equal(expected, port.Device.Sent);
    }

    [Fact]
    public async Task An_empty_write_is_done_at_once()
    {
        await using var port = new SerialTestPort();
        port.Device.HoldsWrites = true;
        Task held = port.Terminal.WriteAsync(new byte[] { 1 }).AsTask();

        Task empty = port.Terminal.WriteAsync(ReadOnlyMemory<byte>.Empty).AsTask();
        Assert.True(empty.IsCompletedSuccessfully);

        port.Device.FinishWrite();
        await held.WaitAsync(SerialTestPort.Limit);
        Assert.Equal(new[] { "write" }, port.Device.Calls.ToArray());
    }

    [Fact]
    public async Task Writes_arrive_in_the_order_they_were_called()
    {
        const int Count = 50;
        await using var port = new SerialTestPort();
        port.Device.HoldsWrites = true;

        List<Task> writes = [];
        for (int i = 0; i < Count; i++)
        {
            writes.Add(port.Terminal.WriteAsync(new[] { (byte)i }).AsTask());
        }

        await port.CalledAsync("write");
        Assert.Single(port.Device.Calls);
        for (int i = 0; i < Count; i++)
        {
            port.Device.FinishWrite();
        }

        await Task.WhenAll(writes).WaitAsync(SerialTestPort.Limit);
        byte[] expected = [.. Enumerable.Range(0, Count).Select(i => (byte)i)];
        Assert.Equal(expected, port.Device.Sent);
    }

    // The driver may work before an overlapped call returns, and the caller may be the thread of a window.
    [Fact]
    public async Task The_caller_does_not_wait_for_a_driver_that_blocks()
    {
        await using var port = new SerialTestPort();
        port.Device.HangingCall = "write";

        Task writing = port.Terminal.WriteAsync(new byte[] { 1 }).AsTask();
        await port.CalledAsync("write");
        Assert.False(writing.IsCompleted);

        port.Device.Resume();
        await writing.WaitAsync(SerialTestPort.Limit);
    }

    [Fact]
    public async Task A_cancelled_write_returns_at_once_and_the_next_one_waits_until_the_driver_has_let_go()
    {
        await using var port = new SerialTestPort();
        port.Device.HoldsWrites = true;
        port.Device.IgnoresTokens = true;
        using var cancelling = new CancellationTokenSource();
        byte[] first = [1, 2, 3];

        Task cut = port.Terminal.WriteAsync(first, cancelling.Token).AsTask();
        await port.CalledAsync("write");
        Task next = port.Terminal.WriteAsync(new byte[] { 4 }).AsTask();
        await cancelling.CancelAsync();
        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cut.WaitAsync(SerialTestPort.Limit)
        );
        Assert.Equal(cancelling.Token, cancelled.CancellationToken);

        // The caller has its memory back, while the driver still holds the piece and reads it only now.
        first.AsSpan().Fill(0xEE);
        await Task.Delay(20);
        Assert.Single(port.Device.Calls);
        Assert.False(next.IsCompleted);
        port.Device.FinishWrite();
        await SerialTestPort.EventuallyAsync(() => port.Device.Calls.Count == 2);
        port.Device.FinishWrite();

        await next.WaitAsync(SerialTestPort.Limit);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, port.Device.Sent);
    }

    [Fact]
    public async Task What_was_sent_of_a_cancelled_write_stays_sent_and_the_rest_is_not()
    {
        await using var port = new SerialTestPort();
        port.Device.HoldsWrites = true;
        using var cancelling = new CancellationTokenSource();
        byte[] sent = SerialTestPort.Pattern(3 * LongestPiece);

        Task cut = port.Terminal.WriteAsync(sent, cancelling.Token).AsTask();
        port.Device.FinishWrite();
        await SerialTestPort.EventuallyAsync(() => port.Device.Calls.Count == 2);
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cut.WaitAsync(SerialTestPort.Limit));

        await port.CalledAsync("write cancelled");
        port.Device.FinishWrite();
        await port.Terminal.WriteAsync(new byte[] { 0xFF }).AsTask().WaitAsync(SerialTestPort.Limit);
        byte[] expected = [.. sent[..LongestPiece], 0xFF];
        Assert.Equal(expected, port.Device.Sent);
        Assert.False(port.Terminal.Completion.IsCompleted);
    }

    // The driver goes on with the piece it has, and the caller has its memory back.
    [Fact]
    public async Task Nothing_is_read_from_the_memory_of_a_caller_that_has_left()
    {
        await using var port = new SerialTestPort();
        port.Device.HoldsWrites = true;
        port.Device.IgnoresTokens = true;
        using var cancelling = new CancellationTokenSource();
        byte[] memory = SerialTestPort.Pattern(3 * LongestPiece);
        byte[] first = memory[..LongestPiece];

        Task cut = port.Terminal.WriteAsync(memory, cancelling.Token).AsTask();
        await port.CalledAsync("write");
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cut.WaitAsync(SerialTestPort.Limit));
        memory.AsSpan().Fill(0xEE);
        // As many as a write would take that went on.
        for (int i = 0; i < 4; i++)
        {
            port.Device.FinishWrite();
        }

        await port.Terminal.WriteAsync(new byte[] { 0xFF }).AsTask().WaitAsync(SerialTestPort.Limit);

        byte[] expected = [.. first, 0xFF];
        Assert.Equal(expected, port.Device.Sent);
    }

    // Some drivers end a write that is cancelled with an error of their own. Whether the port is lost, the port says.
    [Fact]
    public async Task A_cancelled_write_that_the_driver_ends_with_another_error_is_no_loss()
    {
        await using var port = new SerialTestPort();
        await CancelAndFailAsync(port);
        await SerialTestPort.EventuallyAsync(() => port.Device.Probes == 1 || port.Terminal.Completion.IsCompleted);

        port.Device.WriteFailure = null;
        port.Device.HoldsWrites = false;
        await port.Terminal.WriteAsync(new byte[] { 2 }).AsTask().WaitAsync(SerialTestPort.Limit);

        Assert.Equal(new byte[] { 2 }, port.Device.Sent);
        Assert.False(port.Terminal.Completion.IsCompleted);
    }

    [Fact]
    public async Task A_cancelled_write_that_fails_on_a_port_that_is_gone_is_its_loss()
    {
        await using var port = new SerialTestPort();
        port.Device.ProbeError = 22;
        await CancelAndFailAsync(port);
        // The read of this driver ends for no token, so the end takes its limit.
        await port.EndedAsync();

        RemoteConnectionException loss = await Assert.ThrowsAsync<RemoteConnectionException>(() => port.Terminal.Completion);
        Assert.Equal("The serial port COM3 was lost (Windows error 22).", loss.Message);
    }

    [Fact]
    public async Task A_write_that_is_cancelled_before_its_turn_is_not_sent()
    {
        await using var port = new SerialTestPort();
        port.Device.HoldsWrites = true;
        using var cancelling = new CancellationTokenSource();

        Task first = port.Terminal.WriteAsync(new byte[] { 1 }).AsTask();
        Task second = port.Terminal.WriteAsync(new byte[] { 2 }, cancelling.Token).AsTask();
        Task third = port.Terminal.WriteAsync(new byte[] { 3 }).AsTask();
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(SerialTestPort.Limit));
        Task fourth = port.Terminal.WriteAsync(new byte[] { 4 }, cancelling.Token).AsTask();
        Assert.True(fourth.IsCanceled);

        port.Device.FinishWrite();
        port.Device.FinishWrite();
        await Task.WhenAll(first, third).WaitAsync(SerialTestPort.Limit);
        Assert.Equal(new byte[] { 1, 3 }, port.Device.Sent);
    }

    // What the caller's memory throws is the caller's: the port is as good as before.
    [Fact]
    public async Task Memory_that_cannot_be_read_ends_its_write_alone()
    {
        await using var port = new SerialTestPort();
        using var memory = new BrokenMemory(8);

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            port.Terminal.WriteAsync(memory.Memory).AsTask().WaitAsync(SerialTestPort.Limit)
        );

        await port.Terminal.WriteAsync(new byte[] { 1 }).AsTask().WaitAsync(SerialTestPort.Limit);
        Assert.Equal(new byte[] { 1 }, port.Device.Sent);
        Assert.False(port.Terminal.Completion.IsCompleted);
    }

    // The tasks that serve the port live as long as it does, so what a caller has in its context must not live in them.
    [Fact]
    public async Task No_call_of_the_driver_sees_the_context_of_a_caller()
    {
        FakeSerialDevice device;
        FakeSerialDevice.CallersLocal.Value = "a caller's";
        await using (var port = new SerialTestPort())
        {
            device = port.Device;
            await port.Terminal.WriteAsync(new byte[] { 1 }).AsTask().WaitAsync(SerialTestPort.Limit);
            await port.Terminal.SetDtrAsync(true).AsTask().WaitAsync(SerialTestPort.Limit);
            port.Device.ReceiveNothing();
            await SerialTestPort.EventuallyAsync(() => port.Device.Probes == 1);
        }

        Assert.Equal(new[] { "write", "DTR on", "close" }, device.Calls.ToArray());
        Assert.False(device.HasSeenCallersLocal);
    }

    // A write whose caller leaves while the driver has it, and that then fails with an error that is no cancellation.
    private static async Task CancelAndFailAsync(SerialTestPort port)
    {
        port.Device.HoldsWrites = true;
        port.Device.IgnoresTokens = true;
        port.Device.WriteFailure = new Win32Exception(31);
        using var cancelling = new CancellationTokenSource();
        Task cut = port.Terminal.WriteAsync(new byte[] { 1 }, cancelling.Token).AsTask();
        await port.CalledAsync("write");
        await cancelling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cut.WaitAsync(SerialTestPort.Limit));
        port.Device.FinishWrite();
    }
}
