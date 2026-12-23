namespace Darkraise.Tests.Remote;

// What a piece of code allocates on the thread that calls it. A garbage collection that a test on another thread causes in the
// meantime takes the rest of this thread's allocation buffer away, and the counter of the thread takes that rest for allocated: up
// to 8 KB. So the least of a few runs counts. What the code allocates by itself is in each of them.
internal static class AllocatedBytes
{
    private const int Runs = 5;

    public static long Of(Action code)
    {
        long least = long.MaxValue;
        for (int run = 0; run < Runs && least > 0; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            code();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return least;
    }
}
