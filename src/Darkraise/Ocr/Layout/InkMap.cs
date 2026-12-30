using Darkraise.Ocr.Network;

namespace Darkraise.Ocr.Layout;

/// <summary>
/// Tells the ink of a page from its paper. Each pixel is compared with what is around it, after Sauvola and Pietikäinen, so
/// shadows do no harm.
/// </summary>
internal static class InkMap
{
    private const double Strength = 0.25;
    private const double FullDeviation = 128;

    // Where it is lighter around, there is no light ink.
    private const int LightestPaper = 180;

    /// <summary>Gives a byte for each pixel, which is 1 for ink.</summary>
    /// <param name="page">The page.</param>
    /// <param name="isLight">Whether light ink on dark paper is looked for, and not dark ink on light paper.</param>
    /// <param name="cancellationToken">Ends the search.</param>
    internal static byte[] Create(LineImage page, bool isLight, CancellationToken cancellationToken)
    {
        int reach = Math.Clamp(Math.Min(page.Width, page.Height) / 20, 12, 150);
        var ink = new byte[page.Pixels.Length];
        // The sums of the columns around the row.
        var sums = new int[page.Width];
        var squares = new long[page.Width];
        for (int y = 0; y < Math.Min(reach, page.Height); y++)
            Add(page.Row(y), 1);
        int rows = Math.Min(reach, page.Height);
        for (int y = 0; y < page.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (y + reach < page.Height)
            {
                Add(page.Row(y + reach), 1);
                rows++;
            }

            if (y - reach - 1 >= 0)
            {
                Add(page.Row(y - reach - 1), -1);
                rows--;
            }

            Mark(page.Row(y), ink.AsSpan(y * page.Width, page.Width));
        }

        return ink;

        void Add(ReadOnlySpan<byte> row, int sign)
        {
            for (int x = 0; x < row.Length; x++)
            {
                sums[x] += sign * row[x];
                squares[x] += sign * row[x] * row[x];
            }
        }

        void Mark(ReadOnlySpan<byte> row, Span<byte> marks)
        {
            long sum = 0,
                square = 0;
            int columns = Math.Min(reach, row.Length);
            for (int x = 0; x < columns; x++)
                (sum, square) = (sum + sums[x], square + squares[x]);
            for (int x = 0; x < row.Length; x++)
            {
                if (x + reach < row.Length)
                {
                    (sum, square) = (sum + sums[x + reach], square + squares[x + reach]);
                    columns++;
                }

                if (x - reach - 1 >= 0)
                {
                    (sum, square) = (sum - sums[x - reach - 1], square - squares[x - reach - 1]);
                    columns--;
                }

                double count = (double)columns * rows,
                    mean = sum / count,
                    deviation = Math.Sqrt(Math.Max(square / count - mean * mean, 0));
                int pixel = row[x];
                if (isLight)
                {
                    if (mean > LightestPaper)
                        continue;
                    (pixel, mean) = (255 - pixel, 255 - mean);
                }

                if (pixel < mean * (1 + Strength * (deviation / FullDeviation - 1)))
                    marks[x] = 1;
            }
        }
    }
}
