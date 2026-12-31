// Origin: https://dechifro.org/dcraw/dcraw.c (olympus_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Olympus;

/// <summary>
/// Olympus's compressed samples of 12 bits: the difference from a sample predicted from its neighbours two columns and two rows
/// away, with as many low bits as the last differences of its colour let expect.
/// </summary>
internal static class OlympusDecoder
{
    private const int HeaderBytes = 7;

    // The zeros before the first one bit, up to twelve.
    private static readonly RawHuffmanTable s_zeros = RawHuffmanTable.FromLengths(
        [12, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1],
        [12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0]
    );

    /// <summary>Fills every row of <paramref name="frame"/>, on the calling thread: a row follows the one two above.</summary>
    /// <exception cref="MalformedFileException">The stream ends before the picture does.</exception>
    public static void Decode(IByteSource source, RawStream stream, RawFrame frame, RawDecodeContext context)
    {
        using var reader = new RawBitReader(
            source,
            stream.Offset + HeaderBytes,
            stream.Length - HeaderBytes,
            RawBitOrder.Bytes,
            false,
            context
        );
        for (int y = 0; y < frame.Height; y++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            Span<ushort> row = frame.Row(y);
            var even = new Carry();
            var odd = new Carry();
            if (y < 2)
                DecodeFirst(reader, row, ref even, ref odd);
            else
                Decode(reader, row, frame.Row(y - 2), ref even, ref odd);
        }
    }

    private static void DecodeFirst(RawBitReader reader, Span<ushort> row, ref Carry even, ref Carry odd)
    {
        for (int x = 0; x < row.Length; x++)
        {
            int difference = ((x & 1) == 0 ? ref even : ref odd).Next(reader);
            row[x] = (ushort)((x < 2 ? 0 : row[x - 2]) + difference);
        }
    }

    private static void Decode(RawBitReader reader, Span<ushort> row, ReadOnlySpan<ushort> above, ref Carry even, ref Carry odd)
    {
        above = above[..row.Length];
        for (int x = 0; x < Math.Min(row.Length, 2); x++)
            row[x] = (ushort)(above[x] + (x == 0 ? ref even : ref odd).Next(reader));

        int column = 2;
        for (; column < row.Length - 1; column += 2)
        {
            row[column] = (ushort)(Predict(row[column - 2], above[column], above[column - 2]) + even.Next(reader));
            row[column + 1] = (ushort)(Predict(row[column - 1], above[column + 1], above[column - 1]) + odd.Next(reader));
        }

        if (column < row.Length)
            row[column] = (ushort)(Predict(row[column - 2], above[column], above[column - 2]) + even.Next(reader));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Predict(int left, int above, int corner)
    {
        const int Edge = 32;
        int across = Math.Abs(left - corner);
        int down = Math.Abs(above - corner);
        bool isBetween = (left < corner && corner < above) || (above < corner && corner < left);
        if (!isBetween)
            return across > down ? left : above;
        return across > Edge || down > Edge ? left + above - corner : (left + above) >> 1;
    }

    // What one colour of a row remembers of its last differences.
    private struct Carry
    {
        private int _last;
        private int _mean;
        private int _smallRun;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Next(RawBitReader reader)
        {
            const int Escape = 12;
            const int HighBits = 16;
            int extra = _smallRun < 3 ? 2 : 0;
            int lowBits = Math.Max(2 + extra, 32 - int.LeadingZeroCount((ushort)_last) - extra);

            uint first = reader.Bits(3);
            int sign = -(int)(first >> 2);
            int high = reader.Symbol(s_zeros);
            if (high == Escape)
                high = (int)reader.Bits(HighBits - lowBits) >> 1;
            _last = high << lowBits | (int)reader.Bits(lowBits);
            int difference = (_last ^ sign) + _mean;
            _mean = (difference * 3 + _mean) >> 5;
            _smallRun = _last > 16 ? 0 : _smallRun + 1;
            return difference << 2 | (int)(first & 3);
        }
    }
}
