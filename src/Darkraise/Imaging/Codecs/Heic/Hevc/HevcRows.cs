namespace Darkraise.Imaging.Codecs.Heic.Hevc;

// The rows of a picture's CTBs, one after the other or several at once.
internal static class HevcRows
{
    internal static void ForEach(int rows, int threads, Action<int> filter)
    {
        if (threads <= 1 || rows <= 1)
        {
            for (int row = 0; row < rows; row++)
                filter(row);
            return;
        }

        Parallel.For(0, rows, new ParallelOptions { MaxDegreeOfParallelism = threads }, filter);
    }
}
