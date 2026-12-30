// Origin: https://dechifro.org/dcraw/dcraw.c (pentax_load_raw, samsung2_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>
/// The Huffman form of Pentax and of Samsung's second: a sample is the one two columns before it plus a difference, and a row's
/// first two samples follow those of the row two above.
/// </summary>
internal static class TwoRowDifferences
{
    /// <summary>Fills every row of <paramref name="frame"/>, on the calling thread.</summary>
    /// <param name="reader">At the first code.</param>
    /// <param name="table">Its values are the bits of the differences, at most 16.</param>
    /// <param name="frame">A frame of one channel.</param>
    /// <param name="cancellationToken">Checked at each row.</param>
    public static void Decode(RawBitReader reader, RawHuffmanTable table, RawFrame frame, CancellationToken cancellationToken)
    {
        Span<int> starts = stackalloc int[4];
        starts.Clear();
        for (int y = 0; y < frame.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Span<ushort> row = frame.Row(y);
            Span<int> start = starts.Slice((y & 1) * 2, 2);
            for (int x = 0; x < Math.Min(row.Length, start.Length); x++)
            {
                start[x] += reader.Difference(reader.Symbol(table));
                row[x] = (ushort)start[x];
            }

            (int even, int odd) = (start[0], start[1]);
            int column = 2;
            for (; column < row.Length - 1; column += 2)
            {
                even += reader.Difference(reader.Symbol(table));
                row[column] = (ushort)even;
                odd += reader.Difference(reader.Symbol(table));
                row[column + 1] = (ushort)odd;
            }

            if (column < row.Length)
                row[column] = (ushort)(even + reader.Difference(reader.Symbol(table)));
        }
    }
}
