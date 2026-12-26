using System.ComponentModel;
using Darkraise.Remote;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

public sealed class SerialTerminalReadTests
{
    private const int DriverRead = 4096;
    private const int LongestUnread = 1024 * 1024;

    private static readonly TimeSpan EmptyReadPause = TimeSpan.FromMilliseconds(50);

    [Fact]
    public async Task What_the_port_receives_is_read_in_order_in_parts_of_any_length()
    {
        await using var port = new SerialTestPort();
        port.Device.Receive(1, 2, 3, 4, 5);
        port.Device.Receive(6);

        byte[] received = new byte[6];
        Assert.Equal(2, await ReadAsync(port, received.AsMemory(0, 2)));
        await SerialTestPort.EventuallyAsync(() => port.Device.Reads == 3);
        Assert.Equal(1, await ReadAsync(port, received.AsMemory(2, 1)));
        Assert.Equal(3, await ReadAsync(port, received.AsMemory(3, 3)));

        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, received);
    }

    [Fact]
    public async Task A_cancelled_read_loses_nothing_and_does_not_reach_the_driver()
    {
        await using var port = new SerialTestPort();
        using var cancelling = new CancellationTokenSource();
        byte[] received = new byte[8];

        Task<int> reading = port.Terminal.ReadAsync(received, cancelling.Token).AsTask();
        await cancelling.CancelAsync();
        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            reading.WaitAsync(SerialTestPort.Limit)
        );
        Assert.Equal(cancelling.Token, cancelled.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            port.Terminal.ReadAsync(received, cancelling.Token).AsTask().WaitAsync(SerialTestPort.Limit)
        );

        port.Device.Receive(7, 8);
        Assert.Equal(2, await ReadAsync(port, received));
        Assert.Equal(new byte[] { 7, 8 }, received[..2]);
        Assert.Equal(0, port.Device.CancelledReads);
    }

    [Fact]
    public async Task Bytes_that_come_while_a_read_is_cancelled_are_there_for_the_next_one()
    {
        await using var port = new SerialTestPort();
        byte[] sent = SerialTestPort.Pattern(300);
        var received = new List<byte>();
        byte[] buffer = new byte[sent.Length];

        for (int i = 0; i < sent.Length; i++)
        {
            byte next = sent[i];
            using var cancelling = new CancellationTokenSource();
            // Every other read is cancelled at the worst moment, while the bytes are on their way out of the pipe.
            bool isCancelledInTheCopy = i % 2 == 1;
            using var memory = new WatchedMemory(buffer, isCancelledInTheCopy ? cancelling.Cancel : () => { });
            Task<int> reading = port.Terminal.ReadAsync(memory.Memory, cancelling.Token).AsTask();
            Task receiving = Task.Run(() => port.Device.Receive(next));
            if (!isCancelledInTheCopy)
            {
                await cancelling.CancelAsync();
            }

            try
            {
                received.AddRange(buffer[..await reading.WaitAsync(SerialTestPort.Limit)]);
            }
            catch (OperationCanceledException) { }

            await receiving;
        }

        while (received.Count < sent.Length)
        {
            received.AddRange(buffer[..await ReadAsync(port, buffer)]);
        }

        Assert.Equal(sent, received.ToArray());
        Assert.Equal(0, port.Device.CancelledReads);
    }

    [Fact]
    public async Task An_empty_buffer_and_a_second_reader_are_refused()
    {
        await using var port = new SerialTestPort();
        byte[] received = new byte[8];

        ArgumentException refusal = await Assert.ThrowsAsync<ArgumentException>(() =>
            port.Terminal.ReadAsync(Memory<byte>.Empty).AsTask().WaitAsync(SerialTestPort.Limit)
        );
        Assert.Equal("buffer", refusal.ParamName);

        Task<int> reading = port.Terminal.ReadAsync(received).AsTask();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            port.Terminal.ReadAsync(new byte[8]).AsTask().WaitAsync(SerialTestPort.Limit)
        );

        // The one that waits is not disturbed, and there can be another one after it.
        port.Device.Receive(1);
        Assert.Equal(1, await reading.WaitAsync(SerialTestPort.Limit));
        port.Device.Receive(2);
        Assert.Equal(1, await ReadAsync(port, received));
        Assert.Equal(2, received[0]);
    }

    [Fact]
    public async Task A_driver_that_has_nothing_is_asked_whether_the_port_is_there_and_left_alone_for_a_while()
    {
        await using var port = new SerialTestPort();
        byte[] received = new byte[8];
        Task<int> reading = port.Terminal.ReadAsync(received).AsTask();

        port.Device.ReceiveNothing();
        await SerialTestPort.EventuallyAsync(() => port.Device.Probes == 1);
        port.Device.Receive(5);
        // From here on the clock alone brings the next read of the driver, and it stands still.
        await port.Clock.ArmedAsync(EmptyReadPause);
        Assert.Equal(1, port.Device.Reads);
        Assert.False(reading.IsCompleted);

        await port.Clock.PassAsync(EmptyReadPause);

        Assert.Equal(1, await reading.WaitAsync(SerialTestPort.Limit));
        Assert.Equal(5, received[0]);
        Assert.Equal(1, port.Device.Probes);
    }

    [Fact]
    public async Task With_1_MiB_unread_the_driver_is_left_alone_until_half_of_it_is_read()
    {
        await using var port = new SerialTestPort();
        const int Reads = LongestUnread / DriverRead;
        byte[] sent = SerialTestPort.Pattern(LongestUnread + 3 * DriverRead);
        port.Device.HangingRead = Reads;
        foreach (byte[] part in sent[..(LongestUnread - DriverRead)].Chunk(DriverRead))
        {
            port.Device.Receive(part);
        }

        await SerialTestPort.EventuallyAsync(() => port.Device.Reads == Reads);
        foreach (byte[] part in sent[LongestUnread..].Chunk(DriverRead))
        {
            port.Device.Receive(part);
        }

        await port.Device.AnswerReadAsync(sent[(LongestUnread - DriverRead)..LongestUnread]);
        Assert.Equal(Reads, port.Device.Reads);

        byte[] received = new byte[sent.Length];
        int filled = 0;
        while (filled < LongestUnread / 2 - DriverRead)
        {
            filled += await ReadAsync(port, received.AsMemory(filled, DriverRead));
        }

        await Task.Delay(20);
        Assert.Equal(Reads, port.Device.Reads);
        while (filled < received.Length)
        {
            filled += await ReadAsync(port, received.AsMemory(filled));
        }

        Assert.Equal(sent, received);
    }

    [Fact]
    public async Task A_loss_shows_with_1_MiB_unread_and_takes_nothing_of_it()
    {
        await using var port = new SerialTestPort();
        byte[] sent = await FillAsync(port);

        // The clock stands, so nothing but the end itself wakes the loop that rests.
        await port.LoseAsync(31);

        Assert.True(port.Terminal.Completion.IsFaulted);
        byte[] received = new byte[sent.Length];
        for (int filled = 0; filled < received.Length; )
        {
            filled += await ReadAsync(port, received.AsMemory(filled));
        }

        Assert.Equal(sent, received);
        await AssertLostAsync(port);
    }

    [Fact]
    public async Task A_disposal_with_1_MiB_unread_takes_no_time()
    {
        await using var port = new SerialTestPort();
        await FillAsync(port);

        // The clock stands here too.
        await port.Terminal.DisposeAsync().AsTask().WaitAsync(SerialTestPort.Limit);

        Assert.True(port.Terminal.Completion.IsCompletedSuccessfully);
        Assert.Equal(new[] { "close" }, port.Device.Calls.ToArray());
    }

    // The driver gives them together with the end of a read that is being cancelled, when a probe has already found the loss.
    [Fact]
    public async Task The_last_bytes_of_a_lost_port_are_read_before_the_loss()
    {
        await using var port = new SerialTestPort();
        port.Device.BroughtByCancelledRead = "last"u8.ToArray();
        port.Device.Receive([.. "the "u8]);
        await SerialTestPort.EventuallyAsync(() => port.Device.Reads == 2);

        await port.LoseAsync(31);

        Assert.Equal(1, port.Device.CancelledReads);
        byte[] received = new byte[16];
        Assert.Equal(8, await ReadAsync(port, received));
        Assert.Equal("the last"u8.ToArray(), received[..8]);
        await AssertLostAsync(port);
    }

    // A driver that hangs in a read answers long after the terminal has ended.
    [Fact]
    public async Task What_comes_after_the_end_is_dropped()
    {
        await using var port = new SerialTestPort();
        port.Device.HangingRead = 2;
        port.Device.Receive(1);
        await SerialTestPort.EventuallyAsync(() => port.Device.Reads == 2);

        await port.LoseHangingAsync(31);
        IReadOnlyList<Exception> thrown = await port.Device.AnswerReadAsync(2, 3);

        Assert.Empty(thrown);
        Assert.Equal(2, port.Device.AnsweredReads);

        byte[] received = new byte[8];
        Assert.Equal(1, await ReadAsync(port, received));
        Assert.Equal(1, received[0]);
        await AssertLostAsync(port);
        Assert.Equal(2, port.Device.Reads);
    }

    // A session may show a secret, and whoever rents from the shared pool next gets the memory as it is.
    [Fact]
    public async Task What_was_received_is_not_left_in_the_pool()
    {
        using var pool = new WatchedPool();
        await using var port = new SerialTestPort(pool: pool);
        // No byte is 0, so that a cleared one shows.
        byte[] secret = [.. SerialTestPort.Pattern(3 * DriverRead).Select(value => (byte)(value | 1))];
        foreach (byte[] part in secret.Chunk(DriverRead))
        {
            port.Device.Receive(part);
        }

        await SerialTestPort.EventuallyAsync(() => port.Device.Reads == 4);
        Assert.Equal(secret.Length, pool.Lent.Sum(CountOfUsed));

        byte[] received = new byte[secret.Length];
        for (int filled = 0; filled < received.Length; )
        {
            filled += await ReadAsync(port, received.AsMemory(filled, Math.Min(1000, received.Length - filled)));
            Assert.Equal(secret.Length - filled, pool.Lent.Sum(CountOfUsed));
        }

        Assert.Equal(secret, received);
        Assert.NotEmpty(pool.Returned);

        port.Device.Receive(secret[..64]);
        await SerialTestPort.EventuallyAsync(() => port.Device.Reads == 5);
        await port.Terminal.DisposeAsync().AsTask().WaitAsync(SerialTestPort.Limit);

        // Nobody has read the last bytes, so their memory is left to the collector.
        Assert.Equal(64, pool.Lent.Sum(CountOfUsed));
        Assert.Equal(0, pool.Returned.Sum(CountOfUsed));

        static int CountOfUsed(byte[] memory) => memory.Count(value => value != 0);
    }

    // The next read must find the pipe as it was.
    [Fact]
    public async Task Memory_that_cannot_be_written_to_loses_nothing()
    {
        await using var port = new SerialTestPort();
        port.Device.Receive(1, 2, 3);
        using var memory = new BrokenMemory(8);

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            port.Terminal.ReadAsync(memory.Memory).AsTask().WaitAsync(SerialTestPort.Limit)
        );

        byte[] received = new byte[8];
        Assert.Equal(3, await ReadAsync(port, received));
        Assert.Equal(new byte[] { 1, 2, 3 }, received[..3]);
    }

    // Until the driver has given the last of 1 MiB, which nobody reads.
    private static async Task<byte[]> FillAsync(SerialTestPort port)
    {
        byte[] sent = SerialTestPort.Pattern(LongestUnread);
        foreach (byte[] part in sent.Chunk(DriverRead))
        {
            port.Device.Receive(part);
        }

        await SerialTestPort.EventuallyAsync(() => port.Device.AnsweredReads == LongestUnread / DriverRead);
        return sent;
    }

    private static async Task AssertLostAsync(SerialTestPort port)
    {
        RemoteConnectionException loss = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            port.Terminal.ReadAsync(new byte[8]).AsTask().WaitAsync(SerialTestPort.Limit)
        );
        Assert.Equal("The serial port COM3 was lost (Windows error 31).", loss.Message);
        Assert.IsType<Win32Exception>(loss.InnerException);
    }

    private static Task<int> ReadAsync(SerialTestPort port, Memory<byte> buffer) =>
        port.Terminal.ReadAsync(buffer).AsTask().WaitAsync(SerialTestPort.Limit);
}
