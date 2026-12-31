// Origin: https://dechifro.org/dcraw/dcraw.c (phase_one_load_raw, phase_one_load_raw_c)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>The samples of a Phase One IIQ file as the back stored them, black not taken off.</summary>
internal static class PhaseOneDecoder
{
    private const int RowsPerBand = 16;

    // What dcraw keeps of a difference's length: 0 to 5 zeros and one bit more name one of ten.
    private static ReadOnlySpan<byte> Lengths => [8, 7, 6, 9, 11, 10, 5, 12, 14, 13];

    // Format 5 stores the square roots of small samples.
    private static readonly ushort[] s_squares = [.. Enumerable.Range(0, 256).Select(i => (ushort)(i * i / 3.969 + 0.5))];

    /// <summary>Fills the frame, its rows on the context's workers.</summary>
    /// <exception cref="MalformedFileException">The samples are damaged.</exception>
    /// <exception cref="UnsupportedFormatException">They are of format 6 and its decoder is not in this build.</exception>
    public static void Decode(IByteSource source, PhaseOneDirectory file, RawFrame frame, RawDecodeContext context)
    {
        if (file.IsRowCompressed)
            DecodeRows(source, file, frame, context);
        else if (file.Format == 6)
            LaterDecoders.PhaseOneSv2(
                source,
                new RawStream(file.DataOffset, file.DataLength, 16),
                file.RowOffsets,
                frame,
                context
            );
        else
            DecodeWords(source, file, frame, context);
    }

    private static void DecodeWords(IByteSource source, PhaseOneDirectory file, RawFrame frame, RawDecodeContext context)
    {
        var layout = new PackedLayout(file.DataOffset, frame.Width * 2L, 16, 1)
        {
            IsWords = true,
            BigEndianWords = !file.LittleEndian,
        };
        PackedSamples.Decode(source, layout, frame, context);
        if (file.Format == 0)
            return;
        if (frame.Width % 2 != 0)
            throw new MalformedFileException("A Phase One file with masked samples has an odd number of columns.");

        // Two neighbours share their bits after each is combined with its half of the key.
        ushort mask = file.Format == 1 ? (ushort)0x5555 : (ushort)0x1354;
        CorrectionRows.Run(
            frame.Height,
            context,
            y =>
            {
                Span<ushort> row = frame.Row(y);
                for (int x = 0; x < row.Length; x += 2)
                {
                    int even = row[x] ^ file.Key.Even;
                    int odd = row[x + 1] ^ file.Key.Odd;
                    row[x] = (ushort)(even & mask | odd & ~mask);
                    row[x + 1] = (ushort)(odd & mask | even & ~mask);
                }
            }
        );
    }

    private static void DecodeRows(IByteSource source, PhaseOneDirectory file, RawFrame frame, RawDecodeContext context)
    {
        int bands = (frame.Height + RowsPerBand - 1) / RowsPerBand;
        int startBytes = frame.Height * sizeof(uint);
        var readers = new RawBitReader[context.WorkersBeside(frame, startBytes, RawBitReader.WindowBytes, bands)];
        byte[] starts = CodecBuffers.Rent(startBytes);
        try
        {
            if (source.ReadAt(file.RowOffsets, starts.AsSpan(0, startBytes)) < startBytes)
                throw new MalformedFileException("The Phase One file ends inside its table of row starts.");

            RawBitOrder order = file.LittleEndian ? RawBitOrder.LittleEndianWords : RawBitOrder.BigEndianWords;
            for (int i = 0; i < readers.Length; i++)
                readers[i] = new RawBitReader(source, file.DataOffset, file.DataLength, order, false, context);

            var runner = new BandRunner(bands, context.CancellationToken);
            runner.Run(readers, (reader, band) => DecodeBand(reader, band), (_, _) => { });

            bool DecodeBand(RawBitReader reader, int band)
            {
                int end = Math.Min((band + 1) * RowsPerBand, frame.Height);
                for (int y = band * RowsPerBand; y < end; y++)
                {
                    if (!runner.Continue())
                        return false;

                    reader.Seek(file.DataOffset + file.U32(starts.AsSpan(y * sizeof(uint))));
                    DecodeRow(reader, frame.Row(y), y);
                    Finish(frame.Row(y), file.Format);
                }

                return true;
            }
        }
        finally
        {
            foreach (RawBitReader? reader in readers)
                reader?.Dispose();
            CodecBuffers.Return(starts);
        }
    }

    // The even and the odd columns have a prediction and a length of difference each; the lengths come new every eight columns.
    private static void DecodeRow(RawBitReader reader, Span<ushort> row, int y)
    {
        int whole = row.Length & ~7;
        int even = 0;
        int odd = 0;
        int evenLength = 0;
        int oddLength = 0;
        int seen = 0;
        for (int x = 0; x < whole; x += 8)
        {
            evenLength = Length(reader, evenLength);
            oddLength = Length(reader, oddLength);
            if (evenLength == 0 || oddLength == 0)
                throw new MalformedFileException(
                    $"Row {y} of the Phase One samples starts without the length of its differences."
                );

            Span<ushort> eight = row.Slice(x, 8);
            for (int i = 0; i < 8; i += 2)
            {
                even = Next(reader, even, evenLength);
                odd = Next(reader, odd, oddLength);
                seen |= even | odd;
                eight[i] = (ushort)even;
                eight[i + 1] = (ushort)odd;
            }
        }

        if (seen >> 16 != 0)
            throw new MalformedFileException($"Row {y} of the Phase One samples holds a sample of more than 16 bits.");
        for (int x = whole; x < row.Length; x++)
            row[x] = (ushort)reader.Bits(16);
    }

    private static int Length(RawBitReader reader, int before)
    {
        int zeros = 0;
        while (zeros < 5 && reader.Bits(1) == 0)
            zeros++;
        return zeros == 0 ? before : Lengths[(zeros - 1) * 2 + (int)reader.Bits(1)];
    }

    private static int Next(RawBitReader reader, int before, int length) =>
        length == 14 ? (int)reader.Bits(16) : before + (int)reader.Bits(length) + 1 - (1 << (length - 1));

    private static void Finish(Span<ushort> row, int format)
    {
        if (format == 5)
        {
            for (int x = 0; x < row.Length; x++)
            {
                if (row[x] < s_squares.Length)
                    row[x] = s_squares[row[x]];
            }
        }

        if (format == 8)
            return;
        for (int x = 0; x < row.Length; x++)
            row[x] <<= 2;
    }
}
