// Origin: https://dechifro.org/dcraw/dcraw.c (samsung2_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Samsung;

/// <summary>Samsung's second compression (32772): Huffman codes of differences by one fixed table.</summary>
internal static class SamsungHuffmanDecoder
{
    private static readonly RawHuffmanTable s_table = RawHuffmanTable.FromLengths(
        [3, 3, 2, 2, 4, 6, 7, 8, 9, 10, 10, 5, 4, 4],
        [4, 7, 6, 5, 3, 0, 9, 10, 11, 12, 13, 1, 8, 2]
    );

    /// <summary>Fills every row of <paramref name="frame"/>, on the calling thread.</summary>
    /// <exception cref="MalformedFileException">The stream is damaged.</exception>
    public static void Decode(IByteSource source, RawStream stream, RawFrame frame, RawDecodeContext context)
    {
        using var reader = new RawBitReader(source, stream.Offset, stream.Length, RawBitOrder.Bytes, false, context);
        TwoRowDifferences.Decode(reader, s_table, frame, context.CancellationToken);
    }
}
