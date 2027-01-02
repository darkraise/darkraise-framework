using Darkraise.Inference.Cpu;

namespace Darkraise.Tests.Inference.Cpu;

public sealed unsafe class WorkerTeamTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 4)]
    [InlineData(6, 2)]
    [InlineData(2, 9)]
    public void Run_EveryChunkOnce_OnNoMoreThreadsThanAllowed(int teamThreads, int threads)
    {
        using WorkerTeam team = new(teamThreads);
        foreach (int chunks in new[] { 0, 1, 2, 7, 5000 })
        {
            int[] counts = new int[chunks + 1];
            int highest = 0;
            fixed (int* start = counts)
            {
                Job job = new() { Counts = start, HighestThread = &highest };
                team.Run(chunks, threads, &Count, &job);
            }

            Assert.Equal([.. Enumerable.Repeat(1, chunks), 0], counts);
            Assert.True(highest < Math.Min(teamThreads, threads), $"thread {highest} took part");
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void Run_AChunkThatThrows_ThrowsTheFirstFailureAndLeavesTheTeamUsable(int threads)
    {
        using WorkerTeam team = new(threads);
        for (int round = 0; round < 200; round++)
        {
            int[] ran = [0];
            FormatException e = Assert.Throws<FormatException>(() => Run(team, 100_000, threads, &Fail, ran));
            Assert.Equal("chunk 3", e.Message);
            Assert.InRange(ran[0], 4, 99_999);

            int[] counts = new int[64];
            int highest = 0;
            fixed (int* start = counts)
            {
                Job job = new() { Counts = start, HighestThread = &highest };
                team.Run(64, threads, &Count, &job);
            }

            Assert.DoesNotContain(0, counts);
        }
    }

    [Fact]
    public void Run_AChunkThatIsCancelled_ThrowsThat()
    {
        using WorkerTeam team = new(4);
        int[] ran = [0];

        Assert.Throws<OperationCanceledException>(() => Run(team, 1000, 4, &Cancel, ran));

        Run(team, 1000, 4, &Add, ran);
        Assert.Equal(1000, ran[0]);
    }

    [Fact]
    public void Run_AMillionEmptyJobs_EndsWithoutAllocating()
    {
        using WorkerTeam team = new(4);
        // The runtime makes tables of its own, once, on the thread of whoever first needs them.
        RunAMillion();
        long before = GC.GetAllocatedBytesForCurrentThread();

        RunAMillion();

        // On a busy machine the runtime makes one more small object of its own. A job that allocated would count a million times.
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1000);

        void RunAMillion()
        {
            for (int i = 0; i < 1_000_000; i++)
                team.Run(4, 4, &Nothing, null);
        }
    }

    [Fact]
    public void Run_WhenTheThreadsSleep_WakesThem()
    {
        using WorkerTeam team = new(4);
        for (int round = 0; round < 50; round++)
        {
            // Long enough for the threads to stop spinning, and sometimes just when they do.
            Thread.Sleep(TimeSpan.FromMicroseconds(round * 10));
            int arrived = 0;
            // Each chunk waits for the others, so the job ends only when four threads take part.
            team.Run(4, 4, &Meet, &arrived);
            Assert.Equal(4, arrived);
        }
    }

    [Fact]
    public void Dispose_Twice_EndsTheThreads()
    {
        WorkerTeam team = new(3);
        team.Run(3, 3, &Nothing, null);

        team.Dispose();
        team.Dispose();

        Assert.Throws<ObjectDisposedException>(() => team.Run(1, 1, &Nothing, null));
    }

    private static void Run(WorkerTeam team, int chunks, int threads, delegate* <void*, int, int, void> body, int[] counter)
    {
        fixed (int* start = counter)
            team.Run(chunks, threads, body, start);
    }

    private static void Count(void* arguments, int chunk, int thread)
    {
        ref Job job = ref *(Job*)arguments;
        Interlocked.Increment(ref job.Counts[chunk]);
        int highest;
        while (thread > (highest = Volatile.Read(ref *job.HighestThread)))
            Interlocked.CompareExchange(ref *job.HighestThread, thread, highest);
    }

    private static void Fail(void* arguments, int chunk, int thread)
    {
        Interlocked.Increment(ref *(int*)arguments);
        if (chunk == 3)
            throw new FormatException("chunk 3");
        // On a busy machine the throwing thread can pause for as long as the others need for empty chunks.
        if (chunk > 3)
            Thread.SpinWait(100);
    }

    private static void Cancel(void* arguments, int chunk, int thread)
    {
        if (chunk == 500)
            new CancellationToken(true).ThrowIfCancellationRequested();
    }

    private static void Meet(void* arguments, int chunk, int thread)
    {
        ref int arrived = ref *(int*)arguments;
        Interlocked.Increment(ref arrived);
        while (Volatile.Read(ref arrived) < 4)
            Thread.Yield();
    }

    private static void Add(void* arguments, int chunk, int thread) => Interlocked.Increment(ref *(int*)arguments);

    private static void Nothing(void* arguments, int chunk, int thread) { }

    private struct Job
    {
        internal int* Counts;
        internal int* HighestThread;
    }
}
