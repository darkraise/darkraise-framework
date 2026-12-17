namespace Darkraise.Imaging.Codecs.Heic.Hevc.Transform;

// The scan order arrays of 6.5.3, as raster indexes y * size + x.
internal static class HevcScan
{
    private static readonly byte[][] s_diagonal =
    [
        UpRightDiagonal(1),
        UpRightDiagonal(2),
        UpRightDiagonal(4),
        UpRightDiagonal(8),
    ];

    // 6.5.3: the up-right diagonal scan of a size x size block, size 1, 2, 4 or 8.
    internal static ReadOnlySpan<byte> Diagonal(int size) => s_diagonal[int.Log2(size)];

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
}
