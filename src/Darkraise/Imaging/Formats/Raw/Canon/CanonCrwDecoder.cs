// Origin: https://dechifro.org/dcraw/dcraw.c (crw_init_tables, canon_has_lowbits, canon_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Canon;

/// <summary>
/// Reads the samples of a CRW: blocks of 64 differences of 10 bits, one row of blocks for eight of samples, and before them,
/// for cameras of 12 bits, the two low bits of every sample.
/// </summary>
internal static class CanonCrwDecoder
{
    private const int BlockSamples = 64;
    private const int RowsAtOnce = 8;
    private const int HighBits = 10;

    // Bytes at the start of the record that hold no samples.
    private const int Unused = 514;

    // Each table in hexadecimal: the codes of 1 to 16 bits, then their values, the last ones for bits that are no code.
    private static readonly string[] s_firstTables =
    [
        "00010402030102000000000000000000" + "040305060207010809000A0BFF",
        "00020203010101010200000000000000" + "030204010500060709080A0BFF",
        "00000603010102000000000000000000" + "0605070408030902000A010BFF",
    ];

    private static readonly string[] s_otherTables =
    [
        "0002020201040201020501010000008B"
            + "0304020501060708121311140915220021160AF023172431321819332541344235513637382979261A39565728275255"
            + "58437659775461F9717875969749B753D774B698474895699991FAB868B5B9D6F7D86746459489F881D5F6B488B12A44"
            + "72D98766D4F53AA773A9A88662C765C8C9A1F4D1E95A9285A6E793E8C1C67A64E14A6AE6B3F1D3A58AB29ABA84A463E5"
            + "C5F3D2C482AADAE4F2CA83A3A2C3EAC2E2E3FFFF",
        "0002020104010401030301000000008C"
            + "02030104051211061307081422092100231531320A16F0243341421917251851344352293561397162365326381A3781"
            + "2791795545287259A1B144695458D1FA57E1F1B94947636AF95646A82A4A78993A75748665C176B696D68985C9F595B4"
            + "C7F78A97B873B7D8D987A77A488284EAF4A6C55A94A4C692C368B5C8E4E5E6E9A2A3E3C2666793AAD4D5E7F8889AD777"
            + "C464E298A5CADAE8F3F6A9B2B3F2D283BAD3FFFF",
        "000006020103030205010202080A0075"
            + "04050306020701080912131411150A1617F0002221182319243231253338373435363979575859285678274129772642"
            + "76991A559897F94854968947B749FA7568B66769B9B8D852D788B5745146D9F83AD687457A95D5F686B4A994532AA843"
            + "F5F7D466A75A448AC9E8C8E79A6A734A61C7F4C665E972E6719193A6DA928562F3C5B2A484BA64A5B3D281E5D3AAC4CA"
            + "F2B1E4D18363EAC3E282F1A3C2A1C1E3A2E1FFFF",
    ];

    /// <summary>Whether low bits stand before the compressed samples, in which alone a 0 follows every byte of 255.</summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">The record's first byte.</param>
    /// <param name="length">The record's bytes.</param>
    public static bool HasLowBits(IByteSource source, long offset, long length)
    {
        const int Probed = 0x4000 - 540;
        byte[] bytes = AllocationHook.Allocate<byte>(Math.Clamp(length - Unused, 0, Probed));
        source.ReadAt(offset + Unused, bytes);
        bool found = false;
        for (int i = 0; i + 1 < bytes.Length; i++)
        {
            if (bytes[i] != 0xFF)
                continue;
            if (bytes[i + 1] != 0)
                return true;
            found = true;
        }

        return !found;
    }

    /// <summary>Writes every row of the frame.</summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">The first byte of the record of samples.</param>
    /// <param name="length">The record's bytes.</param>
    /// <param name="table">The number of the Huffman tables; one past the last counts as the last.</param>
    /// <param name="hasLowBits">What <see cref="HasLowBits"/> says.</param>
    /// <param name="frame">A frame of one channel.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="MalformedFileException">The record is damaged or too short.</exception>
    public static void Decode(
        IByteSource source,
        long offset,
        long length,
        uint table,
        bool hasLowBits,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        table = Math.Min(table, 2);
        var first = RawHuffmanTable.Create(Convert.FromHexString(s_firstTables[table]));
        var others = RawHuffmanTable.Create(Convert.FromHexString(s_otherTables[table]));
        int width = frame.Width;
        long lowBytes = hasLowBits ? width * (long)frame.Height / 4 : 0;
        CheckLength(length, lowBytes, width * (long)frame.Height);
        int rowBytes = width * RowsAtOnce * sizeof(ushort) + width * RowsAtOnce / 4;
        context.WorkersBeside(frame, rowBytes + first.Bytes + others.Bytes, RawBitReader.WindowBytes, 1);
        using var reader = new RawBitReader(
            source,
            offset + Unused + lowBytes,
            length - Unused - lowBytes,
            RawBitOrder.Bytes,
            true,
            context
        );
        byte[] rented = CodecBuffers.Rent(rowBytes);
        try
        {
            Span<ushort> samples = MemoryMarshal.Cast<byte, ushort>(rented.AsSpan(0, width * RowsAtOnce * sizeof(ushort)));
            Span<byte> low = rented.AsSpan(width * RowsAtOnce * sizeof(ushort), width * RowsAtOnce / 4);
            var blocks = new Blocks(reader, first, others, width);
            for (int y = 0; y < frame.Height; y += RowsAtOnce)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                Span<ushort> rows = samples[..(Math.Min(RowsAtOnce, frame.Height - y) * width)];
                blocks.Read(rows);
                if (hasLowBits)
                {
                    Span<byte> bits = low[..(rows.Length / 4)];
                    if (source.ReadAt(offset + y * (long)width / 4, bits) < bits.Length)
                        throw new MalformedFileException("The CRW ends inside the low bits of its samples.");
                    AddLowBits(rows, bits, width);
                }

                for (int row = 0; row * width < rows.Length; row++)
                    rows.Slice(row * width, width).CopyTo(frame.Row(y + row));
            }
        }
        finally
        {
            CodecBuffers.Return(rented);
        }
    }

    /// <summary>Refuses a record that cannot hold so many samples.</summary>
    /// <exception cref="MalformedFileException">It is too short.</exception>
    public static void CheckLength(long length, bool hasLowBits, long samples) =>
        CheckLength(length, hasLowBits ? samples / 4 : 0, samples);

    // The shortest block has nine bits: its first value of 0 and the end.
    private static void CheckLength(long length, long lowBytes, long samples)
    {
        if (length - Unused - lowBytes < samples / BlockSamples)
            throw new MalformedFileException($"The CRW's {samples} samples have a record of {length} bytes.");
    }

    private static void AddLowBits(Span<ushort> samples, ReadOnlySpan<byte> bits, int width)
    {
        // The one width whose small values dcraw raises by 2.
        const int SteppedWidth = 2672;
        for (int i = 0; i < bits.Length * 4; i++)
        {
            int value = samples[i] << 2 | bits[i >> 2] >> ((i & 3) * 2) & 3;
            if (width == SteppedWidth && value < 512)
                value += 2;
            samples[i] = (ushort)value;
        }
    }

    private sealed class Blocks(RawBitReader reader, RawHuffmanTable first, RawHuffmanTable others, int width)
    {
        private readonly int[] _differences = new int[BlockSamples];
        private int _carry;
        private int _column;
        private int _even;
        private int _odd;

        // Samples past the last whole block are not stored.
        public void Read(Span<ushort> samples)
        {
            for (; samples.Length >= BlockSamples; samples = samples[BlockSamples..])
            {
                ReadDifferences();
                _differences[0] += _carry;
                _carry = _differences[0];
                for (int i = 0; i < BlockSamples; i++)
                {
                    if (_column == 0)
                        _even = _odd = 1 << (HighBits - 1);
                    if (++_column == width)
                        _column = 0;
                    ref int prediction = ref (i & 1) == 0 ? ref _even : ref _odd;
                    samples[i] = (ushort)(prediction += _differences[i]);
                }
            }

            samples.Clear();
        }

        private void ReadDifferences()
        {
            const int End = 0;
            const int Nothing = 0xFF;
            Array.Clear(_differences);
            for (int i = 0; i < BlockSamples; i++)
            {
                int symbol = reader.Symbol(i == 0 ? first : others);
                if (symbol == End && i > 0)
                    return;
                if (symbol == Nothing)
                    continue;

                i += symbol >> 4;
                int difference = reader.Difference(symbol & 15);
                if (i < BlockSamples)
                    _differences[i] = difference;
            }
        }
    }
}
