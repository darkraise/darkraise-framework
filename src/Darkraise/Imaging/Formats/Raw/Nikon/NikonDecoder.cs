// Origin: https://dechifro.org/dcraw/dcraw.c (nikon_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Nikon;

/// <summary>
/// Nikon's compressed samples: differences to the sample two columns before, in a Huffman code that the camera does not store.
/// </summary>
internal static class NikonDecoder
{
    // Each: sixteen counts of codes by length, then their values; the low four bits of one are the bits of the difference,
    // the high ones how many of its lowest are not stored.
    private static ReadOnlySpan<byte> LowLossy =>
        [0, 1, 5, 1, 1, 1, 1, 1, 1, 2, 0, 0, 0, 0, 0, 0, 5, 4, 3, 6, 2, 7, 1, 0, 8, 9, 11, 10, 12, 0];

    private static ReadOnlySpan<byte> LowLossyAfterSplit =>
        [0, 1, 5, 1, 1, 1, 1, 1, 1, 2, 0, 0, 0, 0, 0, 0, 0x39, 0x5A, 0x38, 0x27, 0x16, 5, 4, 3, 2, 1, 0, 11, 12, 12];

    private static ReadOnlySpan<byte> LowLossless =>
        [0, 1, 4, 2, 3, 1, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 5, 4, 6, 3, 7, 2, 8, 1, 9, 0, 10, 11, 12];

    private static ReadOnlySpan<byte> HighLossy =>
        [0, 1, 4, 3, 1, 1, 1, 1, 1, 2, 0, 0, 0, 0, 0, 0, 5, 6, 4, 7, 8, 3, 9, 2, 1, 0, 10, 11, 12, 13, 14];

    private static ReadOnlySpan<byte> HighLossyAfterSplit =>
        [0, 1, 5, 1, 1, 1, 1, 1, 1, 1, 2, 0, 0, 0, 0, 0, 8, 0x5C, 0x4B, 0x3A, 0x29, 7, 6, 5, 4, 3, 2, 1, 0, 13, 14];

    private static ReadOnlySpan<byte> HighLossless =>
        [0, 1, 4, 2, 2, 3, 1, 2, 0, 0, 0, 0, 0, 0, 0, 0, 7, 6, 8, 5, 9, 4, 10, 3, 11, 12, 2, 0, 1, 13, 14];

    /// <summary>Fills every row of <paramref name="frame"/>, on the calling thread: each row is predicted from those above.</summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">The stream.</param>
    /// <param name="curve">What the maker note states of the compression.</param>
    /// <param name="litRows">The rows with samples. What some cameras store for the rows after them is no code; they become 0.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="MalformedFileException">The stream is damaged or ends early.</exception>
    public static void Decode(
        IByteSource source,
        RawStream stream,
        NikonCurve curve,
        int litRows,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        // The rows after the split may go so far past the range at either end.
        const int Margin = 16;
        bool isHigh = stream.Bits == 14;
        RawHuffmanTable codes = RawHuffmanTable.Create(
            curve.IsLossless
                ? isHigh
                    ? HighLossless
                    : LowLossless
                : isHigh
                    ? HighLossy
                    : LowLossy
        );
        RawHuffmanTable? codesAfterSplit =
            curve.Split == 0 ? null : RawHuffmanTable.Create(isHigh ? HighLossyAfterSplit : LowLossyAfterSplit);
        ReadOnlySpan<ushort> samples = curve.Samples.AsSpan(0, 1 << 14);
        ushort[] first = [.. curve.FirstSamples];
        int margin = 0;
        int range = curve.Range;
        context.WorkersBeside(frame, codes.Bytes + (codesAfterSplit?.Bytes ?? 0), RawBitReader.WindowBytes, 1);
        using var bits = new RawBitReader(source, stream.Offset, stream.Length, RawBitOrder.Bytes, false, context);
        for (int y = 0; y < litRows; y++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (y == curve.Split && codesAfterSplit is not null)
            {
                codes = codesAfterSplit;
                margin = Margin;
                range += 2 * Margin;
            }

            Span<ushort> row = frame.Row(y);
            Span<ushort> before = first.AsSpan((y & 1) * 2, 2);
            ushort even = before[0];
            ushort odd = before[1];
            for (int x = 0; x < row.Length; x += 2)
            {
                even = Next(bits, codes, even, margin, range);
                row[x] = Sample(samples, even);
                if (x == 0)
                    before[0] = even;
                if (x + 1 == row.Length)
                    break;

                odd = Next(bits, codes, odd, margin, range);
                row[x + 1] = Sample(samples, odd);
                if (x == 0)
                    before[1] = odd;
            }
        }

        for (int y = litRows; y < frame.Height; y++)
            frame.Row(y).Clear();
    }

    private static ushort Next(RawBitReader bits, RawHuffmanTable codes, ushort predicted, int margin, int range)
    {
        int symbol = bits.Symbol(codes);
        int length = symbol & 15;
        int dropped = symbol >> 4;
        ushort number = (ushort)(predicted + (dropped == 0 ? bits.Difference(length) : Coarse(bits, length, dropped)));
        return (ushort)(number + margin) < range ? number : throw OutOfRange(number);
    }

    // A difference without its lowest bits, which count as the middle of what they could be.
    private static int Coarse(RawBitReader bits, int length, int dropped)
    {
        int value = ((int)bits.Bits(length - dropped) << 1 | 1) << dropped >> 1;
        return value >> (length - 1) != 0 ? value : value - (1 << length);
    }

    private static ushort Sample(ReadOnlySpan<ushort> samples, ushort number) =>
        samples[Math.Clamp((short)number, 0, samples.Length - 1)];

    private static MalformedFileException OutOfRange(ushort number) =>
        new($"The Nikon raw samples hold the number {(short)number}, which their curve does not reach.");
}
