using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Darkraise.Remote;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

public sealed class PageantStreamTests
{
    // What fits into Pageant's shared memory behind the length.
    private const int LongestMessage = 262_140;

    // Milliseconds; far more than a test here takes, so that a stream that hangs fails its test.
    private const int Limit = 30_000;

    [Fact(Timeout = Limit)]
    public async Task A_request_goes_out_whole_however_it_was_written()
    {
        byte[] request = FakePageant.WithLength([11, 1, 2, 3]);
        byte[] answer = FakePageant.WithLength([12, 9]);
        List<byte[]> asked = [];
        await using var stream = new PageantStream(
            (message, _) =>
            {
                asked.Add(message.ToArray());
                return Task.FromResult(answer);
            }
        );

        // The reader is there first.
        byte[] received = new byte[answer.Length];
        Task reading = stream.ReadExactlyAsync(received, TestContext.Current.CancellationToken).AsTask();
        for (int i = 0; i < request.Length; i++)
        {
            Assert.Empty(asked);
            Assert.False(reading.IsCompleted);
            await stream.WriteAsync(request.AsMemory(i, 1), TestContext.Current.CancellationToken);
        }

        await reading;
        Assert.Equal(answer, received);
        Assert.Equal(request, Assert.Single(asked));
    }

    [Fact(Timeout = Limit)]
    public async Task Requests_that_come_in_one_write_are_asked_one_after_another()
    {
        byte[] first = FakePageant.WithLength([1]);
        byte[] second = FakePageant.WithLength([2, 2, 2]);
        byte[] third = FakePageant.WithLength([3, 3]);
        byte[] all = [.. first, .. second, .. third];
        List<byte[]> asked = [];
        await using var stream = new PageantStream(
            async (message, token) =>
            {
                byte[] copy = message.ToArray();
                await Task.Yield();
                token.ThrowIfCancellationRequested();
                asked.Add(copy);

                // Its own request is its answer.
                return copy;
            }
        );

        int split = all.Length - 1;
        await stream.WriteAsync(all.AsMemory(0, split), TestContext.Current.CancellationToken);
        Assert.Equal(2, asked.Count);
        await stream.WriteAsync(all.AsMemory(split), TestContext.Current.CancellationToken);

        Assert.Equal([first, second, third], asked);
        byte[] received = new byte[all.Length];
        await stream.ReadExactlyAsync(received, TestContext.Current.CancellationToken);
        Assert.Equal(all, received);
    }

    [Theory(Timeout = Limit)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(100)]
    public async Task An_answer_can_be_read_in_pieces(int size)
    {
        byte[] answer = FakePageant.WithLength([12, 1, 2, 3, 4, 5]);
        await using var stream = new PageantStream((_, _) => Task.FromResult(answer));
        await stream.WriteAsync(FakePageant.WithLength([11]), TestContext.Current.CancellationToken);

        List<byte> received = [];
        byte[] piece = new byte[size];
        while (received.Count < answer.Length)
        {
            int count = await stream.ReadAsync(piece, TestContext.Current.CancellationToken);
            Assert.InRange(count, 1, size);
            received.AddRange(piece.AsSpan(0, count));
        }

        Assert.Equal(answer, received.ToArray());
    }

    [Fact(Timeout = Limit)]
    public async Task Reading_into_nothing_waits_for_nothing()
    {
        await using var stream = new PageantStream(static (_, _) => throw new InvalidOperationException("Nothing was asked."));

        Assert.Equal(0, await stream.ReadAsync(Memory<byte>.Empty, TestContext.Current.CancellationToken));
        await stream.WriteAsync(ReadOnlyMemory<byte>.Empty, TestContext.Current.CancellationToken);
    }

    [Theory(Timeout = Limit)]
    [InlineData(0u)]
    [InlineData(262_141u)]
    [InlineData(0x80000000u)]
    [InlineData(uint.MaxValue)]
    public async Task A_request_of_a_length_that_no_message_has_ends_the_stream(uint length)
    {
        int exchanges = 0;
        await using var stream = new PageantStream(
            (_, _) =>
            {
                exchanges++;
                return Task.FromResult(FakePageant.WithLength([12]));
            }
        );
        byte[] prefix = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(prefix, length);

        // The length alone is enough: nothing waits for a body.
        RemoteProtocolException refusal = await Assert.ThrowsAsync<RemoteProtocolException>(() =>
            stream.WriteAsync(prefix, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Contains("request", refusal.Message, StringComparison.Ordinal);
        Assert.Contains($" {length} ", refusal.Message, StringComparison.Ordinal);
        Assert.False(refusal.IsTransient);
        Assert.Equal(0, exchanges);
        await AssertIsOverAsync(stream);
    }

    [Fact(Timeout = Limit)]
    public async Task The_longest_request_is_asked()
    {
        byte[] body = new byte[LongestMessage];
        new Random(1).NextBytes(body);
        byte[] request = FakePageant.WithLength(body);
        List<byte[]> asked = [];
        await using var stream = new PageantStream(
            (message, _) =>
            {
                asked.Add(message.ToArray());
                return Task.FromResult(FakePageant.WithLength([12]));
            }
        );

        await stream.WriteAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(request, Assert.Single(asked));
    }

    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_exchange_that_fails_ends_the_stream(bool atOnce)
    {
        var failure = new RemoteConnectionException("Nobody answered.", isTransient: true);
        await using var stream = new PageantStream(
            async (_, _) =>
            {
                if (!atOnce)
                {
                    await Task.Yield();
                }

                throw failure;
            }
        );
        Task<int> reading = stream.ReadAsync(new byte[4], TestContext.Current.CancellationToken).AsTask();

        RemoteConnectionException thrown = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            stream.WriteAsync(FakePageant.WithLength([11]), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Same(failure, thrown);
        Assert.Equal(0, await reading);
        await AssertIsOverAsync(stream);
    }

    [Fact(Timeout = Limit)]
    public async Task What_was_answered_before_a_failure_is_still_read()
    {
        byte[] answer = FakePageant.WithLength([12, 7]);
        int exchanges = 0;
        await using var stream = new PageantStream(
            (_, _) => ++exchanges == 1 ? Task.FromResult(answer) : throw new RemoteConnectionException("Gone.", isTransient: true)
        );
        byte[] both = [.. FakePageant.WithLength([11]), .. FakePageant.WithLength([11])];

        await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            stream.WriteAsync(both, TestContext.Current.CancellationToken).AsTask()
        );

        byte[] received = new byte[answer.Length];
        await stream.ReadExactlyAsync(received, TestContext.Current.CancellationToken);
        Assert.Equal(answer, received);
        await AssertIsOverAsync(stream);
    }

    // Pageant cannot be told to stop, so an exchange goes on behind the write that gave up on it.
    [Fact(Timeout = Limit)]
    public async Task A_cancelled_write_returns_although_the_exchange_goes_on()
    {
        var exchange = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken given = default;
        await using var stream = new PageantStream(
            (_, token) =>
            {
                given = token;
                return exchange.Task;
            }
        );
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task writing = stream.WriteAsync(FakePageant.WithLength([11]), cancel.Token).AsTask();
        Task<int> reading = stream.ReadAsync(new byte[4], TestContext.Current.CancellationToken).AsTask();
        Assert.False(writing.IsCompleted);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writing);
        Assert.True(given.IsCancellationRequested);
        Assert.Equal(0, await reading);

        // The answer that comes now is nobody's.
        exchange.SetResult(FakePageant.WithLength([12]));
        await AssertIsOverAsync(stream);
    }

    [Fact(Timeout = Limit)]
    public async Task A_write_that_was_cancelled_before_it_began_takes_nothing()
    {
        List<byte[]> asked = [];
        await using var stream = new PageantStream(
            (message, _) =>
            {
                asked.Add(message.ToArray());
                return Task.FromResult(FakePageant.WithLength([12]));
            }
        );
        byte[] request = FakePageant.WithLength([11]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            stream.WriteAsync(request, new CancellationToken(canceled: true)).AsTask()
        );
        await stream.WriteAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(request, Assert.Single(asked));
    }

    [Fact(Timeout = Limit)]
    public async Task A_cancelled_read_leaves_the_stream_as_it_was()
    {
        byte[] answer = FakePageant.WithLength([12, 5]);
        await using var stream = new PageantStream((_, _) => Task.FromResult(answer));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<int> reading = stream.ReadAsync(new byte[4], cancel.Token).AsTask();
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);

        await stream.WriteAsync(FakePageant.WithLength([11]), TestContext.Current.CancellationToken);
        byte[] received = new byte[answer.Length];
        await stream.ReadExactlyAsync(received, TestContext.Current.CancellationToken);

        Assert.Equal(answer, received);
    }

    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disposing_ends_a_read_and_a_write_that_wait(bool synchronously)
    {
        var exchange = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new PageantStream((_, _) => exchange.Task);
        Task<int> reading = stream.ReadAsync(new byte[4], TestContext.Current.CancellationToken).AsTask();
        Task writing = stream.WriteAsync(FakePageant.WithLength([11]), TestContext.Current.CancellationToken).AsTask();
        Assert.False(reading.IsCompleted);
        Assert.False(writing.IsCompleted);

        await DisposeAsync(stream, synchronously);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => reading);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => writing);

        // The answer that comes now is nobody's.
        exchange.SetResult(FakePageant.WithLength([12]));
        await AssertIsDisposedAsync(stream);
        await DisposeAsync(stream, synchronously);
    }

    [Fact(Timeout = Limit)]
    public async Task A_disposed_stream_gives_away_no_answer()
    {
        var stream = new PageantStream((_, _) => Task.FromResult(FakePageant.WithLength([12])));
        await stream.WriteAsync(FakePageant.WithLength([11]), TestContext.Current.CancellationToken);

        await stream.DisposeAsync();

        await AssertIsDisposedAsync(stream);
    }

    // A thread that Pageant holds up may still read the request of an exchange that was given up.
    [Fact(Timeout = Limit)]
    public async Task The_memory_of_a_request_is_never_used_again()
    {
        List<ReadOnlyMemory<byte>> asked = [];
        await using var stream = new PageantStream(
            (message, _) =>
            {
                asked.Add(message);
                return Task.FromResult(FakePageant.WithLength([12]));
            }
        );
        byte[] first = FakePageant.WithLength([1, 1, 1]);
        byte[] second = FakePageant.WithLength([2, 2, 2]);
        byte[] written = [.. first];

        await stream.WriteAsync(written, TestContext.Current.CancellationToken);
        second.CopyTo(written, 0);
        await stream.WriteAsync(written, TestContext.Current.CancellationToken);

        Assert.Equal(first, asked[0].ToArray());
        Assert.Equal(second, asked[1].ToArray());
    }

    [Fact(Timeout = Limit)]
    public async Task It_is_a_stream_without_a_position_and_without_synchronous_calls()
    {
        await using var stream = new PageantStream((_, _) => Task.FromResult(FakePageant.WithLength([12])));

        Assert.True(stream.CanRead);
        Assert.True(stream.CanWrite);
        Assert.False(stream.CanSeek);
        Assert.Throws<NotSupportedException>(() => stream.Length);
        Assert.Throws<NotSupportedException>(() => stream.Position);
        Assert.Throws<NotSupportedException>(() => stream.Position = 0);
        Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => stream.SetLength(0));
        Assert.Throws<NotSupportedException>(() => stream.Read(new byte[1], 0, 1));
        Assert.Throws<NotSupportedException>(() => stream.Write(new byte[1], 0, 1));
        Assert.True(stream.FlushAsync(TestContext.Current.CancellationToken).IsCompletedSuccessfully);
    }

    [Fact(Timeout = Limit)]
    public async Task The_overloads_with_an_array_do_the_same()
    {
        byte[] answer = FakePageant.WithLength([12, 8]);
        await using var stream = new PageantStream((_, _) => Task.FromResult(answer));
        byte[] request = [0xFF, .. FakePageant.WithLength([11]), 0xFF];
        byte[] received = new byte[answer.Length + 2];
        byte[] expected = [0, .. answer, 0];

        Task write = stream.WriteAsync(request, 1, request.Length - 2, TestContext.Current.CancellationToken);
        await write;
        Task<int> read = stream.ReadAsync(received, 1, answer.Length, TestContext.Current.CancellationToken);

        Assert.Equal(answer.Length, await read);
        Assert.Equal(expected, received);
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            stream.WriteAsync(request, 1, request.Length, TestContext.Current.CancellationToken)
        );
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            stream.ReadAsync(received, -1, 1, TestContext.Current.CancellationToken)
        );
    }

    // An exception that no code looks at ends up in TaskScheduler.UnobservedTaskException, where many applications end their
    // process.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_an_abandoned_exchange_throws_is_looked_at(bool overTurn)
    {
        // The control: the same exception in a task that nobody looks at is reported here.
        Assert.Equal(1, await CountUnobservedAsync(static late => Task.FromResult(new WeakReference(Task.FromException(late)))));

        CancellationToken token = TestContext.Current.CancellationToken;
        Assert.Equal(0, await CountUnobservedAsync(late => AbandonAsync(late, overTurn, token)));
    }

    // How often an exception is reported as unobserved, once the task that `abandon` leaves behind is gone.
    private static async Task<int> CountUnobservedAsync(Func<Exception, Task<WeakReference>> abandon)
    {
        var late = new InvalidOperationException("late");
        int unobserved = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, failed) =>
        {
            // Those of other tests come here too.
            if (failed.Exception.Flatten().InnerExceptions.Contains(late))
            {
                Interlocked.Increment(ref unobserved);
            }
        };
        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            WeakReference exchange = await abandon(late);

            // The finalizer of the task that holds the exception is what reports it, so the task has to be gone first.
            await SerialTestPort.EventuallyAsync(() =>
            {
                GC.Collect();
                return !exchange.IsAlive;
            });
            GC.WaitForPendingFinalizers();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
        }

        return unobserved;
    }

    // Returns the task of an exchange that has failed after its caller had left. On its own, so that nothing holds the task.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> AbandonAsync(Exception late, bool overTurn, CancellationToken token)
    {
        var failing = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<byte[]>? exchange = null;
        var turn = new PageantTurn();
        await using var stream = new PageantStream(
            (_, given) => exchange = overTurn ? turn.RunAsync(() => failing.Task.GetAwaiter().GetResult(), given) : failing.Task
        );
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task writing = stream.WriteAsync(FakePageant.WithLength([11]), cancel.Token).AsTask();
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writing);
        failing.SetException(late);
        await SerialTestPort.EventuallyAsync(() => exchange!.IsCompleted);
        return new WeakReference(exchange);
    }

    // The two sides may be out of step, so nothing more goes either way.
    private static async Task AssertIsOverAsync(PageantStream stream)
    {
        Assert.Equal(0, await stream.ReadAsync(new byte[4], TestContext.Current.CancellationToken).AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            stream.WriteAsync(FakePageant.WithLength([11]), TestContext.Current.CancellationToken).AsTask()
        );
    }

    private static async Task AssertIsDisposedAsync(PageantStream stream)
    {
        Assert.False(stream.CanRead);
        Assert.False(stream.CanWrite);
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            stream.ReadAsync(new byte[4], TestContext.Current.CancellationToken).AsTask()
        );
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            stream.WriteAsync(FakePageant.WithLength([11]), TestContext.Current.CancellationToken).AsTask()
        );
    }

    private static async Task DisposeAsync(PageantStream stream, bool synchronously)
    {
        if (synchronously)
        {
            stream.Dispose();
        }
        else
        {
            await stream.DisposeAsync();
        }
    }
}
