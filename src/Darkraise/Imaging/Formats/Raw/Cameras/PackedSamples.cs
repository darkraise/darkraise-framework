// Origin: https://dechifro.org/dcraw/dcraw.c (packed_load_raw, unpacked_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>How uncompressed samples of one size lie in a file.</summary>
/// <param name="Offset">The first byte of the first row.</param>
/// <param name="RowBytes">The bytes from one stored row to the next, padding included.</param>
/// <param name="BitsPerSample">The bits of a sample, 8-16.</param>
/// <param name="UnitBytes">
/// 1-8: the file holds the bit stream in little-endian units of so many bytes, the highest bit of a unit first. They count from
/// <paramref name="Offset"/>, and for the odd rows from <see cref="OddRowsOffset"/> when it is set; a row may start inside a
/// unit, unless <see cref="UnitsStartAtRow"/>.
/// </param>
internal sealed record PackedLayout(long Offset, long RowBytes, int BitsPerSample, int UnitBytes)
{
    /// <summary>
    /// Whether every row starts a new unit, so that a row's padding need not be whole units. Nikon's rows padded to 16 bytes
    /// need it: 14 bits in units of 7 bytes with a <see cref="ColumnSwap"/> of 3, 12 bits in units of 3 with one of 1.
    /// </summary>
    public bool UnitsStartAtRow { get; init; }

    /// <summary>Whether a sample is the low <see cref="BitsPerSample"/> bits of a 16-bit word; then no other bit is packed.</summary>
    public bool IsWords { get; init; }

    /// <summary>The byte order of the words; only with <see cref="IsWords"/>.</summary>
    public bool BigEndianWords { get; init; }

    /// <summary>The bits a word is shifted right by; only with <see cref="IsWords"/>.</summary>
    public int WordShift { get; init; }

    /// <summary>
    /// Whether every tenth sample is followed by a byte that holds none. Ten samples are then whole units, and the units count
    /// from the first of each ten.
    /// </summary>
    public bool ByteAfterTenSamples { get; init; }

    /// <summary>0-3: the sample stored at column c belongs at column c XOR this.</summary>
    public int ColumnSwap { get; init; }

    /// <summary>
    /// Null when the rows are stored top to bottom. Otherwise the even rows follow each other from <see cref="Offset"/> on, and
    /// the odd ones from here.
    /// </summary>
    public long? OddRowsOffset { get; init; }
}

/// <summary>Uncompressed samples: whole words, or bits packed without gaps.</summary>
internal static class PackedSamples
{
    private const int RowsPerBand = 16;

    /// <summary>
    /// Fills every row of <paramref name="frame"/>, each on one of the context's workers. A file that ends inside a row leaves
    /// that row's rest and every row stored after it 0, as cameras' short files need, when at least half of the rows are there.
    /// </summary>
    /// <exception cref="MalformedFileException">Fewer rows are there, or a row's samples need more than its bytes.</exception>
    /// <exception cref="UnsupportedFormatException">
    /// The samples are not of 8-16 bits, or ten of them with a byte after them are not whole units.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">
    /// The samples take more than MaxInputBytes, or a row of them more than MaxDecompressedBytes leaves beside the frame.
    /// </exception>
    public static void Decode(IByteSource source, PackedLayout layout, RawFrame frame, RawDecodeContext context)
    {
        var rows = new Rows(source, layout, frame, context.Limits);
        int bands = (frame.Height + RowsPerBand - 1) / RowsPerBand;
        byte[][] buffers = new byte[context.WorkersBeside(frame, 0, rows.BufferBytes, bands)][];
        int ready = 0;
        try
        {
            for (; ready < buffers.Length; ready++)
                buffers[ready] = CodecBuffers.Rent(rows.BufferBytes);

            var runner = new BandRunner(bands, context.CancellationToken);
            runner.Run(buffers, (buffer, band) => Decode(rows, runner, buffer, band, frame.Height), (_, _) => { });
        }
        finally
        {
            for (int i = 0; i < ready; i++)
                CodecBuffers.Return(buffers[i]);
        }
    }

    private static bool Decode(Rows rows, BandRunner runner, byte[] buffer, int band, int height)
    {
        int end = Math.Min((band + 1) * RowsPerBand, height);
        for (int y = band * RowsPerBand; y < end; y++)
        {
            if (!runner.Continue())
                return false;
            rows.Decode(y, buffer);
        }

        return true;
    }

    private sealed class Rows
    {
        private const int SamplesPerGroup = 10;

        // What the last sample of a row may read past its bytes.
        private const int Slack = sizeof(uint);

        private readonly IByteSource _source;
        private readonly PackedLayout _layout;
        private readonly RawFrame _frame;
        private readonly int _samples;
        private readonly int _rowBytes;
        private readonly long _stride;
        private readonly long _evenRows;
        private readonly long _oddRows;

        public Rows(IByteSource source, PackedLayout layout, RawFrame frame, DecodeLimits limits)
        {
            int bits = layout.BitsPerSample;
            if (bits is < 8 or > 16)
                throw new UnsupportedFormatException($"Uncompressed raw samples of {bits} bits are not read.");
            ArgumentOutOfRangeException.ThrowIfLessThan(layout.UnitBytes, 1, nameof(layout));
            ArgumentOutOfRangeException.ThrowIfGreaterThan(layout.UnitBytes, sizeof(ulong), nameof(layout));
            if (layout.ByteAfterTenSamples && SamplesPerGroup * bits % (8 * layout.UnitBytes) != 0)
                throw new UnsupportedFormatException($"Uncompressed raw samples of {bits} bits in groups of ten are not read.");

            _source = source;
            _layout = layout;
            _frame = frame;
            _samples = frame.Width * frame.Channels;
            long rowBits =
                layout.IsWords ? 16L * _samples
                : layout.ByteAfterTenSamples ? (long)_samples * bits + 8 * (_samples / SamplesPerGroup)
                : (long)_samples * bits;
            _rowBytes = (int)((rowBits + 7) / 8);
            if (layout.RowBytes < _rowBytes)
            {
                throw new MalformedFileException(
                    $"A row of {_samples} samples of {bits} bits takes {_rowBytes} bytes; the file has {layout.RowBytes} for it."
                );
            }

            if ((long)_rowBytes * frame.Height > limits.MaxInputBytes)
            {
                throw new ImageLimitExceededException(
                    $"The {frame.Height} rows of raw samples take {_rowBytes} bytes each; a decode may read {limits.MaxInputBytes}."
                );
            }

            // A second row that starts past the end of the file is as good as missing, wherever that is.
            _stride = Math.Min(layout.RowBytes, Math.Max(source.Length, _rowBytes));
            BufferBytes = _rowBytes + 2 * layout.UnitBytes + Slack;
            if (layout.OddRowsOffset is { } odd)
            {
                _evenRows = RowsInFile(layout.Offset, (frame.Height + 1) / 2);
                _oddRows = RowsInFile(odd, frame.Height / 2);
            }
            else
            {
                _evenRows = RowsInFile(layout.Offset, frame.Height);
            }

            if ((_evenRows + _oddRows) * 2 < frame.Height)
            {
                throw new MalformedFileException(
                    $"The file holds {_evenRows + _oddRows} of the picture's {frame.Height} rows of raw samples."
                );
            }
        }

        public int BufferBytes { get; }

        public void Decode(int y, byte[] buffer)
        {
            Span<ushort> row = _frame.Row(y);
            bool isOdd = _layout.OddRowsOffset is not null && (y & 1) != 0;
            long first = isOdd ? _layout.OddRowsOffset!.Value : _layout.Offset;
            long index = _layout.OddRowsOffset is null ? y : y / 2;
            if (index > (isOdd ? _oddRows : _evenRows))
            {
                row.Clear();
                return;
            }

            long start = index * _stride;
            if (_layout.IsWords)
                ReadWords(first + start, row, buffer);
            else if (_layout.ByteAfterTenSamples)
                ReadGroups(first + start, row, buffer);
            else
                ReadBits(first, start, row, buffer);
        }

        private long RowsInFile(long offset, int rows)
        {
            if (offset < 0 || offset > _source.Length - _rowBytes)
                return 0;
            return Math.Min((_source.Length - _rowBytes - offset) / _stride + 1, rows);
        }

        private void ReadWords(long offset, Span<ushort> row, Span<byte> bytes)
        {
            // Without swapped columns the row itself takes the bytes.
            int swap = SwapOf(row);
            Span<ushort> words = swap == 0 ? row : MemoryMarshal.Cast<byte, ushort>(bytes[.._rowBytes]);
            Read(offset, MemoryMarshal.AsBytes(words));
            if (_layout.BigEndianWords == BitConverter.IsLittleEndian)
                BinaryPrimitives.ReverseEndianness(words, words);
            if (_layout.BitsPerSample != 16 || _layout.WordShift != 0)
            {
                int mask = (1 << _layout.BitsPerSample) - 1;
                for (int x = 0; x < words.Length; x++)
                    words[x] = (ushort)(words[x] >> _layout.WordShift & mask);
            }

            if (swap == 0)
                return;
            for (int x = 0; x < words.Length; x++)
            {
                int column = x ^ swap;
                if ((uint)column < (uint)row.Length)
                    row[column] = words[x];
            }
        }

        private void ReadBits(long field, long start, Span<ushort> row, Span<byte> bytes)
        {
            int before = _layout.UnitsStartAtRow ? 0 : (int)(start % _layout.UnitBytes);
            bytes = ReadUnits(field + start - before, before + _rowBytes, bytes);
            Unpack(bytes[before..], row, 0, row.Length);
        }

        private void ReadGroups(long offset, Span<ushort> row, Span<byte> bytes)
        {
            int groupBytes = SamplesPerGroup * _layout.BitsPerSample / 8;

            // The rest of a row after its last ten samples is whole units too.
            int rest = row.Length % SamplesPerGroup;
            int stored = row.Length / SamplesPerGroup * (groupBytes + 1) + WholeUnits((rest * _layout.BitsPerSample + 7) / 8);
            Read(offset, bytes[..stored]);
            bytes[stored..BufferBytes].Clear();
            for (int x = 0; x < row.Length; x += SamplesPerGroup)
            {
                int count = Math.Min(SamplesPerGroup, row.Length - x);
                int units = WholeUnits((count * _layout.BitsPerSample + 7) / 8);
                ReverseUnits(bytes[..units]);
                Unpack(bytes, row, x, count);
                if (count == SamplesPerGroup)
                    bytes = bytes[(groupBytes + 1)..];
            }
        }

        private Span<byte> ReadUnits(long offset, int count, Span<byte> buffer)
        {
            Span<byte> units = buffer[..WholeUnits(count)];
            Read(offset, units);
            ReverseUnits(units);
            return buffer;
        }

        private int WholeUnits(int bytes) => (bytes + _layout.UnitBytes - 1) / _layout.UnitBytes * _layout.UnitBytes;

        private void ReverseUnits(Span<byte> units)
        {
            int size = _layout.UnitBytes;
            for (int unit = 0; unit < units.Length; unit += size)
            {
                for (int low = unit, high = unit + size - 1; low < high; low++, high--)
                    (units[low], units[high]) = (units[high], units[low]);
            }
        }

        private void Unpack(ReadOnlySpan<byte> bytes, Span<ushort> row, int first, int count)
        {
            int bits = _layout.BitsPerSample;
            int swap = SwapOf(row);
            int at = 0;
            for (int x = first; x < first + count; x++, at += bits)
            {
                uint value = BinaryPrimitives.ReadUInt32BigEndian(bytes[(at >> 3)..]) << (at & 7) >> (32 - bits);
                int column = x ^ swap;
                if ((uint)column < (uint)row.Length)
                    row[column] = (ushort)value;
            }
        }

        // With a width that is not whole groups of swapped columns, some columns get no sample.
        private int SwapOf(Span<ushort> row)
        {
            const int Group = 4;
            if (_layout.ColumnSwap != 0 && row.Length % Group != 0)
                row[(row.Length / Group * Group)..].Clear();
            return _layout.ColumnSwap;
        }

        private void Read(long offset, Span<byte> bytes)
        {
            int there = offset < _source.Length ? _source.ReadAt(offset, bytes) : 0;
            bytes[there..].Clear();
        }
    }
}
