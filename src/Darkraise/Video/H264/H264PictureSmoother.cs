namespace Darkraise.Video.H264;

/// <summary>Smooths a whole picture, whose rows of macroblocks are shared out among threads.</summary>
internal sealed class H264PictureSmoother(H264Picture picture, int threads)
{
    // Threads tell how far they are only after so many macroblocks.
    private const int Step = 4;

    private readonly H264Smoother[] _workers =
    [
        .. Enumerable.Range(0, Math.Clamp(threads, 1, picture.Rows)).Select(_ => new H264Smoother(picture)),
    ];
    private readonly int[] _progress = new int[picture.Rows];

    internal void Smooth()
    {
        bool isByPairs = picture.Fields != H264Frame.Both || picture.Sequence.IsAdaptive;
        int rows = isByPairs ? picture.Rows / 2 : picture.Rows,
            workers = Math.Min(_workers.Length, rows);
        foreach (H264Smoother worker in _workers)
            worker.Begin();
        if (workers == 1)
        {
            for (int row = 0; row < rows; row++)
                _workers[0].SmoothRow(row, 0, picture.Columns);
            return;
        }

        Array.Clear(_progress);
        int next = -1;
        bool hasFailed = false;
        Parallel.For(
            0,
            workers,
            new ParallelOptions { MaxDegreeOfParallelism = workers },
            worker =>
            {
                try
                {
                    SmoothRows(_workers[worker]);
                }
                catch
                {
                    Volatile.Write(ref hasFailed, true);
                    throw;
                }
            }
        );

        // A macroblock changes the one above it, once that and the one to its right are done.
        void SmoothRows(H264Smoother worker)
        {
            int columns = picture.Columns;
            for (int row = Interlocked.Increment(ref next); row < rows; row = Interlocked.Increment(ref next))
            {
                var wait = new SpinWait();
                for (int column = 0; column < columns; column += Step)
                {
                    int end = Math.Min(column + Step, columns),
                        needed = Math.Min(end + 1, columns);
                    while (row > 0 && Volatile.Read(ref _progress[row - 1]) < needed)
                    {
                        if (Volatile.Read(ref hasFailed))
                            return;
                        wait.SpinOnce(-1);
                    }

                    worker.SmoothRow(row, column, end);
                    Volatile.Write(ref _progress[row], end);
                }
            }
        }
    }
}
