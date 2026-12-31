namespace Darkraise.Ocr.Network;

/// <summary>
/// Makes a line as high as a network wants it, after <c>pixScale</c> of Leptonica 1.84.1: the models were made with it, and
/// read lines of another scaling a little worse.
/// </summary>
internal static class LineScaler
{
    // One in sixteenths, in which places are counted.
    private const int One = 16;

    internal static LineImage Scale(LineImage source, float factor)
    {
        if (factor == 1)
            return source;
        if (factor >= 0.7f)
        {
            LineImage larger = factor is 2 or 4 ? Enlarge(source, (int)factor) : Interpolate(source, factor);
            return factor < 1.4f ? Sharpen(larger, 2, 0.4f) : larger;
        }

        LineImage smaller = source;
        if (factor is 0.5f or 0.25f or 0.125f or 0.0625f)
        {
            for (float left = factor; left < 1; left *= 2)
                smaller = Halve(smaller);
        }
        else
        {
            smaller = Average(source, factor);
        }

        return factor > 0.2f ? Sharpen(smaller, 1, 0.2f) : smaller;
    }

    private static LineImage Create(LineImage source, float factor) =>
        new(Math.Max((int)(factor * source.Width + 0.5), 1), Math.Max((int)(factor * source.Height + 0.5), 1));

    private static LineImage Enlarge(LineImage source, int times)
    {
        var result = new LineImage(source.Width * times, source.Height * times);
        for (int y = 0; y < result.Height; y++)
        {
            ReadOnlySpan<byte> upper = source.Row(y / times),
                lower = source.Row(Math.Min(y / times + 1, source.Height - 1));
            Span<byte> row = result.WritableRow(y);
            int down = y % times;
            for (int x = 0; x < row.Length; x++)
            {
                int left = x / times,
                    right = Math.Min(left + 1, source.Width - 1),
                    over = x % times;
                row[x] = (byte)(
                    (
                        (times - down) * ((times - over) * upper[left] + over * upper[right])
                        + down * ((times - over) * lower[left] + over * lower[right])
                    ) / (times * times)
                );
            }
        }

        return result;
    }

    private static LineImage Interpolate(LineImage source, float factor)
    {
        LineImage result = Create(source, factor);
        float stepX = 16f * source.Width / result.Width,
            stepY = 16f * source.Height / result.Height;
        for (int y = 0; y < result.Height; y++)
        {
            int top = (int)(stepY * y),
                down = top % One;
            top /= One;
            ReadOnlySpan<byte> upper = source.Row(top),
                lower = source.Row(Math.Min(top + 1, source.Height - 1));
            Span<byte> row = result.WritableRow(y);
            for (int x = 0; x < row.Length; x++)
            {
                int left = (int)(stepX * x),
                    over = left % One;
                left /= One;
                int right = Math.Min(left + 1, source.Width - 1);
                row[x] = (byte)(
                    (
                        (One - down) * ((One - over) * upper[left] + over * upper[right])
                        + down * ((One - over) * lower[left] + over * lower[right])
                        + 128
                    ) / (One * One)
                );
            }
        }

        return result;
    }

    private static LineImage Halve(LineImage source)
    {
        var result = new LineImage(Math.Max(source.Width / 2, 1), Math.Max(source.Height / 2, 1));
        for (int y = 0; y < result.Height; y++)
        {
            ReadOnlySpan<byte> upper = source.Row(2 * y),
                lower = source.Row(Math.Min(2 * y + 1, source.Height - 1));
            Span<byte> row = result.WritableRow(y);
            for (int x = 0; x < row.Length; x++)
            {
                int left = 2 * x,
                    right = Math.Min(left + 1, source.Width - 1);
                row[x] = (byte)((upper[left] + upper[right] + lower[left] + lower[right]) >> 2);
            }
        }

        return result;
    }

    // Each pixel is the mean of all it covers, the ones at its edges by the part it covers.
    private static LineImage Average(LineImage source, float factor)
    {
        LineImage result = Create(source, factor);
        float stepX = 16f * source.Width / result.Width,
            stepY = 16f * source.Height / result.Height;
        for (int y = 0; y < result.Height; y++)
        {
            int top = (int)(stepY * y),
                bottom = (int)(stepY * (y + 1.0));
            Span<byte> row = result.WritableRow(y);
            for (int x = 0; x < row.Length; x++)
            {
                int left = (int)(stepX * x),
                    right = (int)(stepX * (x + 1.0));
                if (right / One > source.Width - 2 || bottom / One > source.Height - 2)
                {
                    row[x] = source.Row(top / One)[left / One];
                    continue;
                }

                long sum = 0;
                for (int i = top / One; i <= bottom / One; i++)
                {
                    int part = Math.Min(bottom, (i + 1) * One) - Math.Max(top, i * One);
                    ReadOnlySpan<byte> pixels = source.Row(i);
                    int inRow = (One - left % One) * pixels[left / One] + right % One * pixels[right / One];
                    foreach (byte pixel in pixels[(left / One + 1)..(right / One)])
                        inRow += One * pixel;
                    sum += (long)part * inRow;
                }

                row[x] = (byte)((sum + 128) / ((right - left) * (long)(bottom - top)));
            }
        }

        return result;
    }

    // What differs from the mean around it differs more. The pixels at the edges stay.
    private static LineImage Sharpen(LineImage source, int reach, float strength)
    {
        var result = source with { Pixels = (byte[])source.Pixels.Clone() };
        int size = 2 * reach + 1;
        float part = 1f / (size * size);
        for (int y = reach; y < source.Height - reach; y++)
        {
            Span<byte> row = result.WritableRow(y);
            ReadOnlySpan<byte> pixels = source.Row(y);
            for (int x = reach; x < source.Width - reach; x++)
            {
                int sum = 0;
                for (int i = y - reach; i <= y + reach; i++)
                {
                    foreach (byte pixel in source.Row(i).Slice(x - reach, size))
                        sum += pixel;
                }

                int own = pixels[x];
                row[x] = (byte)Math.Clamp((int)(own + strength * (own - part * sum) + 0.5), 0, 255);
            }
        }

        return result;
    }
}
