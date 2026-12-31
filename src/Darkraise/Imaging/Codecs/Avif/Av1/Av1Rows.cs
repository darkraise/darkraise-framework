using System.Runtime.ExceptionServices;

namespace Darkraise.Imaging.Codecs.Avif.Av1;

// Parts of a frame that do not need one another, done in order on this thread or by several.
internal static class Av1Rows
{
    internal static void Run(int count, int threads, Action<int> part) =>
        Run(count, threads, static _ => true, (_, i) => part(i));

    // Each thread has a state of its own, by the number of the thread.
    internal static void Run<TState>(int count, int threads, Func<int, TState> begin, Action<TState, int> part)
    {
        threads = Math.Min(threads, count);
        if (threads <= 1)
        {
            if (count <= 0)
                return;
            TState state = begin(0);
            for (int i = 0; i < count; i++)
                part(state, i);
            return;
        }

        int next = -1;
        ExceptionDispatchInfo? failure = null;
        Parallel.For(
            0,
            threads,
            new ParallelOptions { MaxDegreeOfParallelism = threads },
            thread =>
            {
                try
                {
                    TState state = begin(thread);
                    while (Volatile.Read(ref failure) is null && Interlocked.Increment(ref next) is int i && i < count)
                        part(state, i);
                }
                catch (Exception error)
                {
                    Interlocked.CompareExchange(ref failure, ExceptionDispatchInfo.Capture(error), null);
                }
            }
        );
        failure?.Throw();
    }
}
