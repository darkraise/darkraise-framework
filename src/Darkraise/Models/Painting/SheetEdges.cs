namespace Darkraise.Models.Painting;

/// <summary>Colours what no triangle covers, so that a sample at the edge of a piece, or of a smaller copy of the sheet, mixes nothing strange in.</summary>
internal static class SheetEdges
{
    /// <summary>How far the colours of a piece run beyond its edge, in texels.</summary>
    public const int Reach = 6;

    /// <summary>Runs the colours beyond the edges, round by round, and gives the rest their mean.</summary>
    /// <param name="colours">Red, green and blue of every texel, row by row.</param>
    /// <param name="owners">For every texel -1 when nothing covers it.</param>
    /// <param name="size">The texels of a row.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public static void Run(byte[] colours, int[] owners, int size, CancellationToken cancellationToken)
    {
        bool[] isTaken = [.. owners.Select(owner => owner >= 0)];
        Span<long> sum = stackalloc long[3];
        long count = 0;
        var edge = new List<int>();
        for (int at = 0; at < owners.Length; at++)
        {
            if (!isTaken[at])
                continue;
            count++;
            for (int c = 0; c < 3; c++)
                sum[c] += colours[(at * 3) + c];
            edge.Add(at);
        }

        // The first round looks at every texel, the later ones at those the round before has coloured.
        for (int round = 0; round < Reach; round++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var next = new List<int>();
            foreach (int at in edge)
            {
                (int x, int y) = (at % size, at / size);
                for (int row = Math.Max(0, y - 1); row <= Math.Min(size - 1, y + 1); row++)
                {
                    for (int column = Math.Max(0, x - 1); column <= Math.Min(size - 1, x + 1); column++)
                    {
                        int beside = (row * size) + column;
                        if (isTaken[beside])
                            continue;
                        isTaken[beside] = true;
                        colours.AsSpan(at * 3, 3).CopyTo(colours.AsSpan(beside * 3));
                        next.Add(beside);
                    }
                }
            }

            edge = next;
        }

        Span<byte> mean = stackalloc byte[3];
        for (int c = 0; c < 3; c++)
            mean[c] = (byte)(count == 0 ? 0 : (sum[c] + (count / 2)) / count);
        for (int at = 0; at < isTaken.Length; at++)
            if (!isTaken[at])
                mean.CopyTo(colours.AsSpan(at * 3));
    }
}
