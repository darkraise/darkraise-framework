using System.Buffers;
using System.Runtime.CompilerServices;
using Darkraise.Remote;
using Darkraise.Remote.Telnet;

namespace Darkraise.Tests.Remote.Telnet;

// What a terminal has received, between the loop that brings it and the application that reads it.
public sealed class TerminalReceiveBufferTests
{
    private const int Limit = 30_000;
    private const int Segment = 16 * 1024;

    // The receive loop has to wait at the first number and may go on at the second.
    private const int Mark = 256 * 1024;
    private const int LowMark = 128 * 1024;

    // The mark once it was raised.
    private const int RaisedMark = 16 * 1024 * 1024;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Pieces and destinations of sizes that have nothing in common, across the 16 KiB of a segment.
    [Fact(Timeout = Limit)]
    public async Task Every_byte_is_read_once_and_in_order()
    {
        using var buffer = new TerminalReceiveBuffer();
        byte[] sent = Noise(200_003, seed: 5);
        int[] pieces = [1, 0, 16_384, 7, 5_000, 16_383];
        int[] destinations = [1, 50_000, 3, 16_384, 20_000];
        for (int start = 0, i = 0; start < sent.Length; i++)
        {
            int length = Math.Min(pieces[i % pieces.Length], sent.Length - start);
            Assert.True(buffer.Append(sent.AsSpan(start, length)));
            start += length;
        }

        buffer.End(null);
        using var received = new MemoryStream();
        for (int i = 0; ; i++)
        {
            byte[] destination = new byte[destinations[i % destinations.Length]];
            int read = await buffer.ReadAsync(destination, Token);
            if (read == 0)
            {
                break;
            }

            received.Write(destination, 0, read);
        }

        Assert.Equal(sent, received.ToArray());
    }

    // It takes what is there, and the lock is not held for a copy of any size.
    [Fact(Timeout = Limit)]
    public async Task One_read_takes_what_is_there_and_no_more_than_64_KiB()
    {
        using var buffer = new TerminalReceiveBuffer();
        buffer.Append(new byte[100_000]);
        byte[] destination = new byte[200_000];

        Assert.Equal(65_536, await buffer.ReadAsync(destination, Token));
        Assert.Equal(100_000 - 65_536, await buffer.ReadAsync(destination, Token));
    }

    [Fact(Timeout = Limit)]
    public async Task A_read_that_waits_ends_with_the_next_text()
    {
        using var buffer = new TerminalReceiveBuffer();
        byte[] destination = new byte[3];
        Task<int> first = buffer.ReadAsync(destination, Token).AsTask();
        Assert.False(first.IsCompleted);

        // No text is no end of the output.
        Assert.True(buffer.Append([]));
        Assert.False(first.IsCompleted);
        buffer.Append("ab"u8);
        Assert.Equal(2, await first.WaitAsync(Token));
        Assert.Equal("ab"u8, destination.AsSpan(0, 2));

        // It gets as much as it asked for, and the rest is there at once for the next one.
        Task<int> second = buffer.ReadAsync(destination, Token).AsTask();
        buffer.Append("cdefg"u8);
        Assert.Equal(3, await second.WaitAsync(Token));
        Assert.Equal("cde"u8, destination);
        ValueTask<int> third = buffer.ReadAsync(destination, Token);
        Assert.True(third.IsCompletedSuccessfully);
        Assert.Equal(2, await third);
        Assert.Equal("fg"u8, destination.AsSpan(0, 2));
    }

    // An application keeps many terminals open that say nothing for hours.
    [Fact]
    public void Segments_are_held_only_for_what_nobody_has_read()
    {
        byte[] destination = new byte[Segment * 3];
        List<long> rented = Watch(rents =>
        {
            using var buffer = new TerminalReceiveBuffer();
            Assert.Empty(rents);
            for (int round = 1; round <= 3; round++)
            {
                buffer.Append(new byte[10]);
                buffer.Append(new byte[20]);
                Assert.Equal(round, rents.Count);
                Assert.Equal(30, ReadNow(buffer, destination));
            }

            // Small pieces stand closely packed.
            for (int piece = 0; piece < 1_000; piece++)
            {
                buffer.Append(new byte[33]);
            }

            Assert.Equal(3 + 3, rents.Count);

            // Text for a read that waits needs a segment only for what the read does not take.
            Assert.Equal(33_000, ReadNow(buffer, destination));
            ValueTaskAwaiter<int> read = AwaiterOf(buffer.ReadAsync(destination.AsMemory(0, 5), CancellationToken.None));
            buffer.Append("hello"u8);
            Assert.Equal(6, rents.Count);
            Assert.True(read.IsCompleted);
            Assert.Equal(5, read.GetResult());
            Assert.Equal("hello"u8, destination.AsSpan(0, 5));
        });

        Assert.All(rented, static length => Assert.Equal(Segment, length));
    }

    // What a session shows may be a secret, and the pool hands a segment on as it is. This thread gets back the one that it
    // returned last.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Segments_go_back_without_what_they_held(bool isRead)
    {
        byte[] secret = Noise(64, seed: 7);
        using (var buffer = new TerminalReceiveBuffer())
        {
            buffer.Append(new byte[1_000]);
            buffer.Append(secret);
            if (isRead)
            {
                Assert.Equal(1_064, ReadNow(buffer, new byte[2_000]));
            }
        }

        byte[] segment = ArrayPool<byte>.Shared.Rent(Segment);
        Assert.Equal(-1, segment.AsSpan().IndexOf(secret));
        ArrayPool<byte>.Shared.Return(segment);
    }

    [Fact(Timeout = Limit)]
    public async Task The_wait_for_room_ends_when_half_of_the_mark_is_unread()
    {
        using var buffer = new TerminalReceiveBuffer();
        Assert.True(buffer.Append(new byte[Mark - 1]));
        Assert.False(buffer.Append(new byte[1]));
        Task waiting = buffer.WaitForRoomAsync().AsTask();

        await ReadAsync(buffer, Mark - LowMark - 1);
        Assert.False(waiting.IsCompleted);
        await ReadAsync(buffer, 1);
        await waiting.WaitAsync(Token);

        // The wait before has left nothing behind that would end this one too soon.
        Assert.True(buffer.Append(new byte[Mark - LowMark - 1]));
        Assert.False(buffer.Append(new byte[2]));
        waiting = buffer.WaitForRoomAsync().AsTask();
        await ReadAsync(buffer, 1);
        Assert.False(waiting.IsCompleted);
        await ReadAsync(buffer, Mark - LowMark);
        await waiting.WaitAsync(Token);
    }

    // The reader may be faster than the loop, which then has no room to wait for.
    [Fact(Timeout = Limit)]
    public async Task Room_that_was_made_before_the_wait_counts_and_counts_once()
    {
        using var buffer = new TerminalReceiveBuffer();
        for (int round = 0; round < 2; round++)
        {
            Assert.False(buffer.Append(new byte[Mark]));
            await ReadAsync(buffer, Mark);
            await buffer.WaitForRoomAsync().AsTask().WaitAsync(Token);
        }

        Assert.False(buffer.Append(new byte[Mark]));
        Assert.False(buffer.WaitForRoomAsync().AsTask().IsCompleted);
    }

    // Behind a failed write what is still on its way counts more than the memory it takes, but not without end.
    [Fact(Timeout = Limit)]
    public async Task With_the_mark_raised_nobody_waits_below_16_MiB()
    {
        using var buffer = new TerminalReceiveBuffer();
        Assert.False(buffer.Append(new byte[Mark]));
        Task waiting = buffer.WaitForRoomAsync().AsTask();
        Assert.False(waiting.IsCompleted);

        buffer.RaiseMark();

        await waiting.WaitAsync(Token);
        byte[] piece = new byte[Mark];
        for (int unread = Mark * 2; unread < RaisedMark; unread += Mark)
        {
            Assert.True(buffer.Append(piece));
        }

        Assert.False(buffer.Append(piece));
        waiting = buffer.WaitForRoomAsync().AsTask();
        Assert.False(waiting.IsCompleted);
        buffer.End(null);
        await waiting.WaitAsync(Token);
    }

    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_end_comes_behind_the_text_and_in_every_read(bool isFailure)
    {
        IOException? failure = isFailure ? new IOException("The cable was cut.") : null;
        using var buffer = new TerminalReceiveBuffer();
        buffer.Append("abc"u8);
        buffer.End(failure);

        // The first end counts, and no text comes behind it.
        buffer.End(new IOException("Another one."));
        Assert.True(buffer.Append("def"u8));

        byte[] destination = new byte[2];
        Assert.Equal(2, await buffer.ReadAsync(destination, Token));
        Assert.Equal(1, await buffer.ReadAsync(destination, Token));
        await ExpectEndAsync(buffer, failure);

        // A read that waits learns of it as well.
        using var silent = new TerminalReceiveBuffer();
        Task<int> read = silent.ReadAsync(destination, Token).AsTask();
        silent.End(failure);
        Exception? thrown = await Record.ExceptionAsync(() => read.WaitAsync(Token));
        Assert.Same(failure, thrown);
        await ExpectEndAsync(silent, failure);
    }

    [Fact(Timeout = Limit)]
    public async Task Disposing_ends_the_read_that_waits_the_wait_for_room_and_everything_later()
    {
        byte[] destination = new byte[8];
        var silent = new TerminalReceiveBuffer();
        Task<int> read = silent.ReadAsync(destination, Token).AsTask();
        silent.Dispose();
        silent.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => read.WaitAsync(Token));

        var full = new TerminalReceiveBuffer();
        Assert.False(full.Append(new byte[Mark]));
        Task waiting = full.WaitForRoomAsync().AsTask();
        full.Dispose();
        await waiting.WaitAsync(Token);

        // What was unread is gone, and an end changes nothing any more.
        full.End(null);
        List<long> rented = Watch(_ => Assert.True(full.Append("late"u8)));
        Assert.Empty(rented);
        for (int time = 0; time < 2; time++)
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(() => full.ReadAsync(destination, Token).AsTask());
        }
    }

    [Fact(Timeout = Limit)]
    public async Task A_read_that_is_cancelled_has_taken_nothing()
    {
        using var buffer = new TerminalReceiveBuffer();
        using var cancel = new CancellationTokenSource();
        byte[] destination = new byte[8];
        Task<int> read = buffer.ReadAsync(destination, cancel.Token).AsTask();
        await cancel.CancelAsync();
        OperationCanceledException waiting = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(Token));
        Assert.Equal(cancel.Token, waiting.CancellationToken);

        buffer.Append("abc"u8);
        Assert.Equal(new byte[8], destination);

        // With its text there, too, a read whose token has fired gives none of it away.
        OperationCanceledException late = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            buffer.ReadAsync(destination, cancel.Token).AsTask()
        );
        Assert.Equal(cancel.Token, late.CancellationToken);
        Assert.Equal(3, await buffer.ReadAsync(destination, Token));
        Assert.Equal("abc"u8, destination.AsSpan(0, 3));
    }

    // 0 means the end of the output, which a read into an empty buffer would seem to have met.
    [Fact(Timeout = Limit)]
    public async Task An_empty_buffer_and_a_second_read_are_refused()
    {
        using var buffer = new TerminalReceiveBuffer();
        ArgumentException empty = await Assert.ThrowsAsync<ArgumentException>(() =>
            buffer.ReadAsync(Memory<byte>.Empty, Token).AsTask()
        );
        Assert.Equal("buffer", empty.ParamName);

        byte[] destination = new byte[8];
        ValueTask<int> first = buffer.ReadAsync(destination, Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => buffer.ReadAsync(new byte[8], Token).AsTask());

        // Until its result is taken the first one is a read under way, whether or not it has ended.
        buffer.Append("abc"u8);
        await Assert.ThrowsAsync<InvalidOperationException>(() => buffer.ReadAsync(new byte[8], Token).AsTask());
        Assert.Equal(3, await first);
        Assert.Equal("abc"u8, destination.AsSpan(0, 3));
    }

    // The buffer itself stands behind the task of a read that waits, and behind that of the next one. A task that is awaited
    // twice must not take the other's result.
    [Fact(Timeout = Limit)]
    public async Task A_result_is_taken_once_and_not_before_it_is_there()
    {
        using var buffer = new TerminalReceiveBuffer();
        byte[] destination = new byte[8];
        ValueTaskAwaiter<int> first = AwaiterOf(buffer.ReadAsync(destination, Token));
        Assert.Throws<InvalidOperationException>(() =>
        {
            _ = first.GetResult();
        });
        buffer.Append("a"u8);
        Assert.Equal(1, first.GetResult());

        ValueTask<int> second = buffer.ReadAsync(destination, Token);
        Assert.Throws<InvalidOperationException>(() =>
        {
            _ = first.GetResult();
        });
        buffer.Append("bc"u8);
        Assert.Equal(2, await second);
    }

    // Whatever ends a read: its caller goes on on the thread pool. Here it blocks its thread until the call that ended the read
    // has returned, which one that ran the caller would never do.
    [Theory(Timeout = Limit)]
    [InlineData("text")]
    [InlineData("an end")]
    [InlineData("a failure")]
    [InlineData("a disposal")]
    [InlineData("the token")]
    public async Task The_reader_never_goes_on_inside_the_call_that_ends_its_wait(string what)
    {
        using var returned = new ManualResetEventSlim();
        using var cancel = new CancellationTokenSource();
        var buffer = new TerminalReceiveBuffer();
        ValueTaskAwaiter<int> read = AwaiterOf(buffer.ReadAsync(new byte[8], cancel.Token));
        var sawTheReturn = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        read.UnsafeOnCompleted(() => sawTheReturn.SetResult(returned.Wait(TimeSpan.FromSeconds(10), CancellationToken.None)));

        switch (what)
        {
            case "text":
                buffer.Append("abc"u8);
                break;
            case "an end":
                buffer.End(null);
                break;
            case "a failure":
                buffer.End(new IOException("The cable was cut."));
                break;
            case "a disposal":
                buffer.Dispose();
                break;
            default:
                cancel.Cancel();
                break;
        }

        returned.Set();
        Assert.True(await sawTheReturn.Task);
        Assert.True(read.IsCompleted);
        buffer.Dispose();
    }

    // Text, an end, a disposal and the token of the read, all at the same moment. The read ends once: a second end of it would
    // throw where it is made. When it ends without the text, that is still there for the next one, unless the end came first.
    [Fact(Timeout = Limit)]
    public async Task What_races_for_a_read_that_waits_ends_it_once()
    {
        using var start = new Barrier(4);
        for (int round = 0; round < 100; round++)
        {
            var buffer = new TerminalReceiveBuffer();
            using var cancel = new CancellationTokenSource();
            byte[] destination = new byte[1];
            Task<int> read = buffer.ReadAsync(destination, cancel.Token).AsTask();
            bool isDisposed = round % 2 == 0;
            await Task.WhenAll(
                Race(() => buffer.Append("x"u8)),
                Race(() => buffer.End(null)),
                Race(() =>
                {
                    if (isDisposed)
                    {
                        buffer.Dispose();
                    }
                }),
                Race(cancel.Cancel)
            );

            string end = await OutcomeAsync(read);
            if (end == "text")
            {
                Assert.Equal((byte)'x', destination[0]);
            }

            string next = await OutcomeAsync(buffer.ReadAsync(destination, Token).AsTask());
            string[] expected =
                isDisposed ? ["disposed"]
                : end == "cancelled" ? ["text", "0"]
                : ["0"];
            Assert.Contains(next, expected);
            buffer.Dispose();
        }

        // On threads of their own, because those of the pool may be too few for four that wait for one another.
        Task Race(Action act) =>
            Task.Factory.StartNew(
                () =>
                {
                    start.SignalAndWait(Token);
                    act();
                },
                Token,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default
            );

        static async Task<string> OutcomeAsync(Task<int> read)
        {
            try
            {
                return await read.WaitAsync(Token) == 0 ? "0" : "text";
            }
            catch (OperationCanceledException) when (!Token.IsCancellationRequested)
            {
                return "cancelled";
            }
            catch (ObjectDisposedException)
            {
                return "disposed";
            }
        }
    }

    // The source behind a waiting read is used again. A token whose callback comes late must not reach the next read. The text
    // is so long that the token often fires while it is copied, and then its callback waits for that and comes late.
    [Fact(Timeout = Limit)]
    public async Task The_token_of_one_read_never_ends_the_next_one()
    {
        const int Rounds = 100;
        byte[] text = new byte[1024 * 1024];
        byte[] destination = new byte[text.Length];
        for (int round = 0; round < Rounds; round++)
        {
            using var buffer = new TerminalReceiveBuffer();
            using var cancel = new CancellationTokenSource();
            Task<int> first = buffer.ReadAsync(destination, cancel.Token).AsTask();
            Task firing = Task.Run(cancel.Cancel, Token);
            buffer.Append(text);
            if (await Record.ExceptionAsync(() => first) is not null)
            {
                // The token was faster than the text.
                await firing;
                continue;
            }

            // This one has no token at all.
            Task<int> next = buffer.ReadAsync(destination, CancellationToken.None).AsTask();
            await firing;
            buffer.Append("."u8);
            Assert.Equal(1, await next.WaitAsync(Token));
        }
    }

    // The echo of a key finds the reader waiting, and that costs nothing. The pool may give an array away between two runs.
    [Fact]
    public void A_read_allocates_nothing_whether_or_not_it_waits()
    {
        using var buffer = new TerminalReceiveBuffer();
        using var source = new CancellationTokenSource();
        byte[] destination = new byte[16];
        Echo();

        Assert.Equal(0, AllocatedBytes.Of(Echo));

        void Echo()
        {
            for (int i = 0; i < 100; i++)
            {
                buffer.Append("a"u8);
                Take(buffer.ReadAsync(destination, source.Token));
                ValueTask<int> waiting = buffer.ReadAsync(destination, source.Token);
                buffer.Append("b"u8);
                Take(waiting);
            }
        }

        static void Take(ValueTask<int> read) => _ = read.GetAwaiter().GetResult();
    }

    // The text is there already.
    private static int ReadNow(TerminalReceiveBuffer buffer, byte[] destination)
    {
        ValueTaskAwaiter<int> read = AwaiterOf(buffer.ReadAsync(destination, CancellationToken.None));
        Assert.True(read.IsCompleted);
        return read.GetResult();
    }

    // For a test that takes a result by hand.
    private static ValueTaskAwaiter<int> AwaiterOf(ValueTask<int> read) => read.GetAwaiter();

    private static async Task ReadAsync(TerminalReceiveBuffer buffer, int length)
    {
        byte[] destination = new byte[length];
        for (int left = length; left > 0; )
        {
            int read = await buffer.ReadAsync(destination.AsMemory(0, left), Token);
            Assert.True(read > 0);
            left -= read;
        }
    }

    private static async Task ExpectEndAsync(TerminalReceiveBuffer buffer, Exception? failure)
    {
        for (int time = 0; time < 2; time++)
        {
            Task<int> read = buffer.ReadAsync(new byte[1], Token).AsTask();
            Assert.Same(failure, await Record.ExceptionAsync(() => read));
            if (failure is null)
            {
                Assert.Equal(0, await read);
            }
        }
    }

    private static byte[] Noise(int length, int seed)
    {
        byte[] bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static List<long> Watch(Action<List<long>> use)
    {
        var rented = new List<long>();
        RemoteBuffers.RequestedForTests = rented.Add;
        try
        {
            use(rented);
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }

        return rented;
    }
}
