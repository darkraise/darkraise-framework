using Darkraise.Remote;

namespace Darkraise.Tests.Remote;

public sealed class AsyncSignalTests
{
    [Fact(Timeout = 30_000)]
    public async Task Sets_while_nobody_waits_end_the_next_wait_and_no_other()
    {
        var signal = new AsyncSignal();
        signal.Set();
        signal.Set();

        Assert.True(signal.WaitAsync().AsTask().IsCompletedSuccessfully);
        Task second = signal.WaitAsync().AsTask();
        Assert.False(second.IsCompleted);

        signal.Set();
        await second.WaitAsync(TestContext.Current.CancellationToken);
        Assert.False(signal.WaitAsync().AsTask().IsCompleted);
    }

    // Set is called under the locks of the layers above, and a loop that went on inside it would run under them.
    [Fact(Timeout = 30_000)]
    public async Task The_loop_never_goes_on_inside_Set()
    {
        var signal = new AsyncSignal();
        using var returned = new ManualResetEventSlim();
        Task<bool> loop = WaitAsync();

        signal.Set();
        returned.Set();

        Assert.True(await loop);

        async Task<bool> WaitAsync()
        {
            await signal.WaitAsync();
            return returned.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }
    }

    [Fact(Timeout = 30_000)]
    public async Task A_second_waiter_is_refused_and_the_first_unharmed()
    {
        var signal = new AsyncSignal();
        Task waiting = signal.WaitAsync().AsTask();

        Assert.Throws<InvalidOperationException>(() =>
        {
            _ = signal.WaitAsync().AsTask();
        });

        Assert.False(waiting.IsCompleted);
        signal.Set();
        await waiting.WaitAsync(TestContext.Current.CancellationToken);
    }

    // Each sender goes on only once the loop has seen what it stored, so a Set that got lost would stop them all.
    [Fact(Timeout = 30_000)]
    public async Task No_set_of_many_threads_is_lost()
    {
        const int Rounds = 3_000;
        CancellationToken token = TestContext.Current.CancellationToken;
        var wake = new AsyncSignal();
        Sender[] senders = [new(), new(), new(), new()];

        Task loop = Task.Run(
            async () =>
            {
                for (int left = senders.Length * Rounds; left > 0; )
                {
                    await wake.WaitAsync();
                    foreach (Sender sender in senders)
                    {
                        int stored = Volatile.Read(ref sender.Stored);
                        if (stored != sender.Seen)
                        {
                            sender.Seen = stored;
                            left--;
                            sender.Answered.Set();
                        }
                    }
                }
            },
            token
        );
        Task[] all =
        [
            loop,
            .. senders.Select(sender =>
                Task.Run(
                    async () =>
                    {
                        for (int round = 1; round <= Rounds; round++)
                        {
                            Volatile.Write(ref sender.Stored, round);
                            wake.Set();
                            await sender.Answered.WaitAsync();
                        }
                    },
                    token
                )
            ),
        ];

        await Task.WhenAll(all).WaitAsync(token);

        Assert.All(senders, sender => Assert.Equal(Rounds, sender.Seen));
    }

    // Every packet of a connection passes through both calls.
    [Fact]
    public void A_wait_and_the_set_that_ends_it_allocate_nothing()
    {
        var signal = new AsyncSignal();
        Exchange();

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            Exchange();
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        void Exchange()
        {
            signal.Set();
            End(signal.WaitAsync());
            EndBySetting(signal.WaitAsync(), signal);
        }

        static void End(ValueTask done) => done.GetAwaiter().GetResult();

        static void EndBySetting(ValueTask parked, AsyncSignal waking)
        {
            waking.Set();
            parked.GetAwaiter().GetResult();
        }
    }

    // The thread pool may grow on the way, for this loop or for a test beside it, so the best of five runs counts.
    [Fact(Timeout = 30_000)]
    public async Task Waking_a_loop_allocates_nothing()
    {
        var loop = new Loop();
        Task running = Task.Run(loop.RunAsync, TestContext.Current.CancellationToken);

        long best = long.MaxValue;
        for (int run = 0; run < 5; run++)
        {
            best = Math.Min(best, AllocatedByWakes(loop, 100, TestContext.Current.CancellationToken));
        }

        loop.Stop();
        await running.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, best);
    }

    private static long AllocatedByWakes(Loop loop, int count, CancellationToken cancellationToken)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < count; i++)
        {
            int wakes = Volatile.Read(ref loop.Wakes);
            loop.Signal.Set();
            while (Volatile.Read(ref loop.Wakes) == wakes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Thread.Yield();
            }
        }

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private sealed class Sender
    {
        public int Stored;
        public int Seen;

        public AsyncSignal Answered { get; } = new();
    }

    private sealed class Loop
    {
        public int Wakes;
        private volatile bool _stopped;

        public AsyncSignal Signal { get; } = new();

        public async Task RunAsync()
        {
            while (!_stopped)
            {
                await Signal.WaitAsync();
                Interlocked.Increment(ref Wakes);
            }
        }

        public void Stop()
        {
            _stopped = true;
            Signal.Set();
        }
    }
}
