namespace Darkraise.Video;

/// <summary>Works on the squares of a picture, row by row, each row a little behind the one above.</summary>
internal static class RowsInTurn
{
    /// <summary>Works on all squares. The result does not depend on how many threads there are.</summary>
    /// <param name="rows">How many rows there are.</param>
    /// <param name="columns">How many squares each has.</param>
    /// <param name="ahead">How many squares the row above has to be ahead, that above and to the right among them.</param>
    /// <param name="threads">How many rows are worked on at once.</param>
    /// <param name="begin">Makes what a thread needs.</param>
    /// <param name="work">Works on a square, by its row and column.</param>
    internal static void Run<T>(int rows, int columns, int ahead, int threads, Func<T> begin, Action<T, int, int> work)
    {
        threads = Math.Min(threads, rows);
        if (threads <= 1)
        {
            T state = begin();
            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < columns; column++)
                    work(state, row, column);
            }

            return;
        }

        var progress = new int[rows];
        int next = -1;
        bool hasFailed = false;
        Parallel.For(
            0,
            threads,
            new ParallelOptions { MaxDegreeOfParallelism = threads },
            _ =>
            {
                try
                {
                    T state = begin();
                    for (int row = Interlocked.Increment(ref next); row < rows; row = Interlocked.Increment(ref next))
                    {
                        var wait = new SpinWait();
                        for (int column = 0; column < columns; column++)
                        {
                            int needed = Math.Min(column + 1 + ahead, columns);
                            while (row > 0 && Volatile.Read(ref progress[row - 1]) < needed)
                            {
                                if (Volatile.Read(ref hasFailed))
                                    return;
                                wait.SpinOnce(-1);
                            }

                            work(state, row, column);
                            Volatile.Write(ref progress[row], column + 1);
                        }
                    }
                }
                catch
                {
                    Volatile.Write(ref hasFailed, true);
                    throw;
                }
            }
        );
    }
}
