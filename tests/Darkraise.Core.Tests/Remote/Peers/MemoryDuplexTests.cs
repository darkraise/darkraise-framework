using System.Runtime.CompilerServices;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Peers;

public sealed class MemoryDuplexTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Each piece is longer or shorter than what fits in, and than what a read asks for, so both sides wait again and again.
    [Theory(Timeout = 30_000)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(1_000)]
    [InlineData(262_144)]
    public async Task What_each_end_writes_the_other_reads(int capacity)
    {
        var duplex = new MemoryDuplex(capacity);
        byte[] sent = Pattern(capacity == 1 ? 500 : 50_000);
        byte[] back = [.. Enumerable.Reverse(sent)];

        Task writing = WriteInPiecesAsync(duplex.First, sent, seed: 1);
        Task writingBack = WriteInPiecesAsync(duplex.Second, back, seed: 2);
        Task<byte[]> reading = ReadInPiecesAsync(duplex.Second, sent.Length, seed: 3);
        Task<byte[]> readingBack = ReadInPiecesAsync(duplex.First, back.Length, seed: 4);

        Assert.Equal(sent, await reading);
        Assert.Equal(back, await readingBack);
        await writing;
        await writingBack;
    }

    [Fact(Timeout = 30_000)]
    public async Task A_read_waits_for_what_is_written_later()
    {
        var duplex = new MemoryDuplex();
        byte[] buffer = new byte[10];
        ValueTask<int> read = duplex.Second.ReadAsync(buffer, Token);
        Assert.False(read.IsCompleted);

        await duplex.First.WriteAsync(new byte[] { 1, 2, 3 }, Token);

        Assert.Equal(3, await read);
        Assert.Equal(new byte[] { 1, 2, 3 }, buffer[..3]);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_write_waits_when_the_unread_bytes_pass_the_capacity()
    {
        var duplex = new MemoryDuplex(capacity: 10);
        await duplex.First.WriteAsync(Pattern(10), Token);
        ValueTask write = duplex.First.WriteAsync(new byte[] { 201, 202, 203 }, Token);
        Assert.False(write.IsCompleted);

        byte[] buffer = new byte[2];
        Assert.Equal(2, await duplex.Second.ReadAsync(buffer, Token));
        Assert.False(write.IsCompleted);
        Assert.Equal(2, await duplex.Second.ReadAsync(buffer, Token));
        await write;

        byte[] expected = [.. Pattern(10)[4..], 201, 202, 203];
        Assert.Equal(expected, await ReadInPiecesAsync(duplex.Second, 9, seed: 5));
    }

    [Fact(Timeout = 30_000)]
    public async Task With_a_capacity_of_one_every_byte_comes_by_itself()
    {
        var duplex = new MemoryDuplex(capacity: 1);
        ValueTask write = duplex.First.WriteAsync(new byte[] { 1, 2, 3 }, Token);

        byte[] buffer = new byte[100];
        for (byte expected = 1; expected <= 3; expected++)
        {
            Assert.Equal(1, await duplex.Second.ReadAsync(buffer, Token));
            Assert.Equal(expected, buffer[0]);
        }

        await write;
    }

    [Fact(Timeout = 30_000)]
    public async Task Each_write_arrives_after_the_delay()
    {
        var clock = new ManualClock();
        var duplex = new MemoryDuplex(delay: TimeSpan.FromMilliseconds(100), time: clock);
        byte[] buffer = new byte[10];

        await duplex.First.WriteAsync(new byte[] { 1 }, Token);
        clock.Advance(TimeSpan.FromMilliseconds(60));
        await duplex.First.WriteAsync(new byte[] { 2, 3 }, Token);

        ValueTask<int> first = duplex.Second.ReadAsync(buffer, Token);
        clock.Advance(TimeSpan.FromMilliseconds(39));
        Assert.False(first.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, await first);
        Assert.Equal(1, buffer[0]);

        ValueTask<int> second = duplex.Second.ReadAsync(buffer, Token);
        clock.Advance(TimeSpan.FromMilliseconds(59));
        Assert.False(second.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, await second);
        Assert.Equal(new byte[] { 2, 3 }, buffer[..2]);

        // What has arrived is read without a wait.
        await duplex.First.WriteAsync(new byte[] { 4 }, Token);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(1, await duplex.Second.ReadAsync(buffer, Token));
    }

    [Fact(Timeout = 30_000)]
    public async Task What_is_under_way_counts_against_the_capacity_and_comes_before_the_end()
    {
        var clock = new ManualClock();
        var duplex = new MemoryDuplex(capacity: 2, delay: TimeSpan.FromMilliseconds(100), time: clock);
        ValueTask write = duplex.First.WriteAsync(new byte[] { 1, 2, 3 }, Token);
        Assert.False(write.IsCompleted);

        byte[] buffer = new byte[10];
        ValueTask<int> read = duplex.Second.ReadAsync(buffer, Token);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(2, await read);
        await write;

        duplex.First.EndWriting();
        ValueTask<int> last = duplex.Second.ReadAsync(buffer, Token);
        Assert.False(last.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(1, await last);
        Assert.Equal(3, buffer[0]);
        Assert.Equal(0, await duplex.Second.ReadAsync(buffer, Token));
    }

    [Fact(Timeout = 30_000)]
    public async Task An_end_that_ends_its_direction_goes_on_reading()
    {
        var duplex = new MemoryDuplex();
        byte[] buffer = new byte[10];
        await duplex.First.WriteAsync(new byte[] { 1 }, Token);
        duplex.First.EndWriting();

        Assert.Equal(1, await duplex.Second.ReadAsync(buffer, Token));
        Assert.Equal(0, await duplex.Second.ReadAsync(buffer, Token));
        Assert.Equal(0, await duplex.Second.ReadAsync(buffer, Token));
        await duplex.Second.WriteAsync(new byte[] { 2 }, Token);
        Assert.Equal(1, await duplex.First.ReadAsync(buffer, Token));
        await Assert.ThrowsAsync<IOException>(async () => await duplex.First.WriteAsync(new byte[] { 3 }, Token));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_broken_direction_throws_that_very_exception_behind_what_was_written()
    {
        var error = new InvalidDataException("the wire was cut");
        var duplex = new MemoryDuplex();
        byte[] buffer = new byte[10];
        await duplex.First.WriteAsync(new byte[] { 1 }, Token);
        duplex.First.BreakWriting(error);
        duplex.First.EndWriting();
        await duplex.First.DisposeAsync();

        Assert.Equal(1, await duplex.Second.ReadAsync(buffer, Token));
        for (int time = 0; time < 2; time++)
        {
            Assert.Same(error, await Record.ExceptionAsync(() => duplex.Second.ReadAsync(buffer, Token).AsTask()));
        }

        // A read that waits learns it too.
        var other = new MemoryDuplex();
        ValueTask<int> read = other.First.ReadAsync(buffer, Token);
        other.Second.BreakWriting(error);
        Assert.Same(error, await Record.ExceptionAsync(async () => await read));
    }

    [Fact(Timeout = 30_000)]
    public async Task Disposing_an_end_ends_its_direction_and_fails_the_other_ends_writes()
    {
        var duplex = new MemoryDuplex(capacity: 4);
        byte[] buffer = new byte[10];
        await duplex.First.WriteAsync(new byte[] { 1, 2 }, Token);
        ValueTask waiting = duplex.Second.WriteAsync(Pattern(5), Token);
        Assert.False(waiting.IsCompleted);

        await duplex.First.DisposeAsync();
        await duplex.First.DisposeAsync();

        await Assert.ThrowsAsync<IOException>(async () => await waiting);
        await Assert.ThrowsAsync<IOException>(async () => await duplex.Second.WriteAsync(new byte[] { 3 }, Token));
        Assert.Equal(2, await duplex.Second.ReadAsync(buffer, Token));
        Assert.Equal(0, await duplex.Second.ReadAsync(buffer, Token));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => duplex.First.ReadAsync(buffer, Token).AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await duplex.First.WriteAsync(buffer, Token));
    }

    [Fact(Timeout = 30_000)]
    public async Task Disposing_an_end_ends_what_waits_there()
    {
        var duplex = new MemoryDuplex(capacity: 4);
        ValueTask<int> read = duplex.First.ReadAsync(new byte[10], Token);
        ValueTask write = duplex.First.WriteAsync(Pattern(5), Token);

        await duplex.First.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await read);
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await write);
        byte[] arrived = await ReadInPiecesAsync(duplex.Second, 4, seed: 6);
        Assert.Equal(Pattern(5)[..4], arrived);
        Assert.Equal(0, await duplex.Second.ReadAsync(new byte[10], Token));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_cancelled_read_has_taken_no_byte()
    {
        var duplex = new MemoryDuplex();
        byte[] buffer = new byte[10];
        using var cancel = new CancellationTokenSource();
        ValueTask<int> read = duplex.Second.ReadAsync(buffer, cancel.Token);
        await cancel.CancelAsync();

        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await read);
        Assert.Equal(cancel.Token, cancelled.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => duplex.Second.ReadAsync(buffer, cancel.Token).AsTask());
        await duplex.First.WriteAsync(new byte[] { 1 }, Token);
        Assert.Equal(1, await duplex.Second.ReadAsync(buffer, Token));
    }

    [Fact(Timeout = 30_000)]
    public async Task What_a_cancelled_write_put_in_stays_written()
    {
        var duplex = new MemoryDuplex(capacity: 4);
        using var cancel = new CancellationTokenSource();
        ValueTask write = duplex.First.WriteAsync(new byte[] { 1, 2, 3, 4, 5 }, cancel.Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await write);

        ValueTask next = duplex.First.WriteAsync(new byte[] { 6 }, Token);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 6 }, await ReadInPiecesAsync(duplex.Second, 5, seed: 7));
        await next;
    }

    [Fact(Timeout = 30_000)]
    public async Task A_second_read_or_write_at_once_is_a_mistake()
    {
        var duplex = new MemoryDuplex(capacity: 1);
        ValueTask<int> read = duplex.First.ReadAsync(new byte[1], Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => duplex.First.ReadAsync(new byte[1], Token).AsTask());
        ValueTask write = duplex.First.WriteAsync(new byte[2], Token);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await duplex.First.WriteAsync(new byte[1], Token));

        await duplex.Second.WriteAsync(new byte[1], Token);
        Assert.Equal(1, await read);
        Assert.Equal(2, (await ReadInPiecesAsync(duplex.Second, 2, seed: 8)).Length);
        await write;
    }

    private static byte[] Pattern(int length) => [.. Enumerable.Range(0, length).Select(static i => (byte)(i * 31 + (i >> 8)))];

    private static async Task WriteInPiecesAsync(Stream stream, byte[] data, int seed)
    {
        var random = new Random(seed);
        for (int start = 0; start < data.Length; )
        {
            int count = Math.Min(random.Next(0, 3_000), data.Length - start);
            await stream.WriteAsync(data.AsMemory(start, count), Token);
            start += count;
        }
    }

    private static async Task<byte[]> ReadInPiecesAsync(Stream stream, int length, int seed)
    {
        var random = new Random(seed);
        byte[] data = new byte[length];
        for (int filled = 0; filled < length; )
        {
            int read = await stream.ReadAsync(data.AsMemory(filled, Math.Min(random.Next(1, 3_000), length - filled)), Token);
            Assert.True(read > 0, $"the stream ended after {filled} of {length} bytes");
            filled += read;
        }

        return data;
    }
}

// The tests in this collection count what the whole process allocates, so nothing runs beside them.
[CollectionDefinition(PeerAllocationsDefinition.Name, DisableParallelization = true)]
public sealed class PeerAllocationsDefinition
{
    internal const string Name = "RemotePeerAllocations";
}

[Collection(PeerAllocationsDefinition.Name)]
public sealed class MemoryDuplexAllocationTests(ITestOutputHelper output)
{
    // With the small capacity the writes wait too.
    [Theory(Timeout = 60_000)]
    [InlineData(4)]
    [InlineData(262_144)]
    public async Task Reads_and_writes_that_wait_allocate_nothing(int capacity)
    {
        const int Rounds = 200;
        const int Length = 10;
        CancellationToken token = TestContext.Current.CancellationToken;
        var duplex = new MemoryDuplex(capacity);
        Task echo = EchoAsync(duplex.Second, token);
        byte[] buffer = new byte[Length];
        long total = 0;
        long best = long.MaxValue;
        for (int run = 0; run <= 5; run++)
        {
            long before = GC.GetTotalAllocatedBytes(precise: true);
            for (int round = 0; round < Rounds; round++)
            {
                await duplex.First.WriteAsync(buffer, token);
                for (int read = 0; read < Length; )
                {
                    int count = await duplex.First.ReadAsync(buffer, token);
                    read += count;
                    total += count;
                }
            }

            // The first run warms up.
            long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            best = run == 0 ? best : Math.Min(best, allocated);
        }

        await duplex.First.DisposeAsync();
        await echo;
        Assert.Equal(6 * Rounds * Length, total);
        output.WriteLine($"capacity {capacity}, best of five: {best} bytes");
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            Assert.Equal(0, best);
        }
    }

    private static async Task EchoAsync(Stream stream, CancellationToken token)
    {
        byte[] buffer = new byte[100];
        int read;
        while ((read = await stream.ReadAsync(buffer, token)) > 0)
        {
            await stream.WriteAsync(buffer.AsMemory(0, read), token);
        }
    }
}
