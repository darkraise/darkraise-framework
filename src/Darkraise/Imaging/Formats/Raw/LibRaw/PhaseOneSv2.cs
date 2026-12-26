// Origin: https://www.libraw.org LibRaw/src/decoders/decoders_libraw.cpp (iiq_bitstream_t, decode_S_type, phase_one_load_raw_s)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

/// <summary>
/// Phase One's format 6, Sv2: samples of 14 bits, given in 16, in rows that stand alone. Every eight columns state how many
/// bits a difference has, one number for the even columns and one for the odd ones.
/// </summary>
internal static class PhaseOneSv2
{
    private const int Columns = 8;
    private const int SampleBits = 14;
    private const int SampleShift = 16 - SampleBits;

    // A size of nine stands for samples that are not predicted.
    private const int Whole = 9;

    /// <summary>Fills the frame, its rows on the context's workers.</summary>
    /// <exception cref="MalformedFileException">A row is damaged or not in the file.</exception>
    /// <exception cref="ImageLimitExceededException">The samples take more than MaxInputBytes.</exception>
    public static void Decode(IByteSource source, RawStream stream, long rowOffsets, RawFrame frame, RawDecodeContext context)
    {
        if (stream.Length > context.Limits.MaxInputBytes)
        {
            throw new ImageLimitExceededException(
                $"The raw samples take {stream.Length} bytes; a decode may read {context.Limits.MaxInputBytes}."
            );
        }

        // At most 17 bytes for eight samples, after two of the row's own.
        int rowBytes = frame.Width * 3 + 2;
        BufferedRows.Run(
            frame,
            rowBytes,
            context,
            (buffer, first, end) =>
            {
                Span<byte> starts = stackalloc byte[BufferedRows.RowsPerBand * sizeof(uint)];
                starts = starts[..((end - first) * sizeof(uint))];
                if (source.ReadAt(rowOffsets + first * (long)sizeof(uint), starts) != starts.Length)
                    throw new MalformedFileException("The Phase One file ends inside its table of row starts.");

                for (int y = first; y < end; y++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    long start = BinaryPrimitives.ReadUInt32LittleEndian(starts[((y - first) * sizeof(uint))..]);
                    int length = (int)Math.Clamp(stream.Length - start, 0, rowBytes);
                    Span<byte> bytes = buffer.AsSpan(0, length);
                    if (length == 0 || source.ReadAt(stream.Offset + start, bytes) != length)
                        throw new MalformedFileException($"Row {y} of the Phase One samples is not in the file.");
                    DecodeRow(bytes, frame.Row(y), y);
                }
            }
        );
    }

    private static void DecodeRow(ReadOnlySpan<byte> bytes, Span<ushort> row, int y)
    {
        var words = new Words(bytes);
        int smallest = (int)words.Read(16) & 7;
        int whole = row.Length / Columns * Columns;
        int evenSize = 0;
        int oddSize = 0;
        int even = 0;
        int odd = 0;
        for (int x = 0; x < whole; x += Columns)
        {
            evenSize = NextSize(ref words, evenSize);
            oddSize = NextSize(ref words, oddSize);
            if ((uint)evenSize > Whole || (uint)oddSize > Whole)
                throw new MalformedFileException($"Row {y} of the Phase One samples has a difference of no possible size.");

            // One to four more bits a difference, or none.
            int more = words.Read(1) != 0 ? 0 : 1 + (int)words.Read(2);
            int bits = smallest + more;
            int evenHalf = 0xFFFF >> (17 - smallest - evenSize);
            int oddHalf = 0xFFFF >> (17 - smallest - oddSize);
            Span<ushort> eight = row.Slice(x, Columns);
            for (int i = 0; i < eight.Length; i += 2)
            {
                even =
                    evenSize == Whole
                        ? (int)words.Read(SampleBits)
                        : even + (int)(words.Read(bits) << (evenSize - more)) - evenHalf;
                odd =
                    oddSize == Whole ? (int)words.Read(SampleBits) : odd + (int)(words.Read(bits) << (oddSize - more)) - oddHalf;
                eight[i] = (ushort)Math.Clamp(even << SampleShift, 0, ushort.MaxValue);
                eight[i + 1] = (ushort)Math.Clamp(odd << SampleShift, 0, ushort.MaxValue);
            }
        }

        for (int x = whole; x < row.Length; x++)
            row[x] = (ushort)(words.Read(SampleBits) << SampleShift);
        if (words.IsPastEnd)
            throw new MalformedFileException($"Row {y} of the Phase One samples ends before its columns do.");
    }

    // One less than before, the same or one more, or a new one in a code of its own.
    private static int NextSize(ref Words words, int before)
    {
        uint change = words.Read(2);
        if (change != 0)
            return before + (int)change - 2;
        if (words.Read(1) != 0)
            return 3 - (int)words.Read(1);
        if (words.Read(1) != 0)
            return words.Read(1) == 0 ? 1 : 4;
        if (words.Read(1) != 0)
            return 6 - (int)words.Read(1);
        return words.Read(2) switch
        {
            0 => 9,
            1 => 8,
            2 => 0,
            _ => 7,
        };
    }

    // Little-endian words, the highest bit of each first; zeros follow the last one.
    private ref struct Words(ReadOnlySpan<byte> bytes)
    {
        private readonly ReadOnlySpan<byte> _bytes = bytes;
        private int _at;
        private ulong _bits;
        private int _count;

        public readonly bool IsPastEnd => _count < (_at - _bytes.Length) * 8;

        // 0-16 bits.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint Read(int count)
        {
            if (_count < count)
                Take();
            _count -= count;
            return (uint)(_bits >> _count) & ((1u << count) - 1);
        }

        private void Take()
        {
            uint word = 0;
            if (_at <= _bytes.Length - sizeof(uint))
            {
                word = BinaryPrimitives.ReadUInt32LittleEndian(_bytes[_at..]);
            }
            else
            {
                // Little-endian: the bytes that are there are the lowest, and those missing the first to be read.
                for (int i = _at; i < _bytes.Length; i++)
                    word |= (uint)_bytes[i] << ((i - _at) * 8);
            }

            _at += sizeof(uint);
            _bits = _bits << 32 | word;
            _count += 32;
        }
    }
}
