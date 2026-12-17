namespace Darkraise.Imaging.Codecs.Heic.Hevc.Transform;

// The scan order arrays of 6.5.3 to 6.5.5, as raster indexes y * size + x, and scanIdx of 7.4.9.11.
internal static class HevcScan
{
    internal const int DiagonalIndex = 0;
    internal const int HorizontalIndex = 1;
    internal const int VerticalIndex = 2;

    private static readonly byte[][] s_diagonal =
    [
        UpRightDiagonal(1),
        UpRightDiagonal(2),
        UpRightDiagonal(4),
        UpRightDiagonal(8),
    ];

    private static readonly byte[][] s_horizontal =
    [
        Traverse(1, false),
        Traverse(2, false),
        Traverse(4, false),
        Traverse(8, false),
    ];

    private static readonly byte[][] s_vertical = [Traverse(1, true), Traverse(2, true), Traverse(4, true), Traverse(8, true)];

    // 6.5.3: the up-right diagonal scan of a size x size block, size 1, 2, 4 or 8.
    internal static ReadOnlySpan<byte> Diagonal(int size) => s_diagonal[int.Log2(size)];

    // 6.5.4: row by row.
    internal static ReadOnlySpan<byte> Horizontal(int size) => s_horizontal[int.Log2(size)];

    // 6.5.5: column by column.
    internal static ReadOnlySpan<byte> Vertical(int size) => s_vertical[int.Log2(size)];

    internal static ReadOnlySpan<byte> Order(int scanIdx, int size) =>
        scanIdx switch
        {
            HorizontalIndex => Horizontal(size),
            VerticalIndex => Vertical(size),
            _ => Diagonal(size),
        };

    private static byte[] UpRightDiagonal(int size)
    {
        byte[] scan = new byte[size * size];
        int i = 0;
        int x = 0;
        int y = 0;
        while (i < scan.Length)
        {
            while (y >= 0)
            {
                if (x < size && y < size)
                    scan[i++] = (byte)((y * size) + x);
                y--;
                x++;
            }

            y = x;
            x = 0;
        }

        return scan;
    }

    private static byte[] Traverse(int size, bool columns)
    {
        byte[] scan = new byte[size * size];
        for (int i = 0; i < scan.Length; i++)
        {
            int major = i / size;
            int minor = i % size;
            scan[i] = (byte)(columns ? (minor * size) + major : (major * size) + minor);
        }

        return scan;
    }
}
