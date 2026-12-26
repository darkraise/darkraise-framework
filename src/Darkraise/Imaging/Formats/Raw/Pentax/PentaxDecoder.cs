// Origin: https://dechifro.org/dcraw/dcraw.c (pentax_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Pentax;

/// <summary>Pentax's compressed samples: Huffman codes of differences, with their table in the maker note.</summary>
internal static class PentaxDecoder
{
    /// <summary>The TIFF compression that names them.</summary>
    public const int Compression = 65535;

    private const ushort TableTag = 0x220;

    /// <summary>Fills every row of <paramref name="frame"/>.</summary>
    /// <exception cref="MalformedFileException">The table or the stream is damaged.</exception>
    public static void Decode(
        IByteSource source,
        RawStream stream,
        RawHuffmanTable table,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        using var reader = new RawBitReader(source, stream.Offset, stream.Length, RawBitOrder.Bytes, false, context);
        TwoRowDifferences.Decode(reader, table, frame, context.CancellationToken);
    }

    /// <summary>
    /// The table of a maker note: a count, twelve bytes, the codes in the high bits of 12-bit numbers, then their lengths. A
    /// code's value is its place among them.
    /// </summary>
    /// <exception cref="MalformedFileException">There is no table, or its codes are not a Huffman table's.</exception>
    public static RawHuffmanTable ReadTable(MakerNote? note)
    {
        const int CodeBits = 12;
        const int CodesAt = sizeof(ushort) + 12;
        ReadOnlySpan<byte> bytes = note is null ? [] : note.Bytes(TableTag);
        if (bytes.Length < CodesAt)
            throw new MalformedFileException("The Pentax maker note holds no Huffman table.");

        int count = Read16(bytes, note!.LittleEndian) + 12 & 15;
        bytes = bytes[CodesAt..];
        if (bytes.Length < count * (sizeof(ushort) + 1))
            throw new MalformedFileException($"The Pentax Huffman table is too short for its {count} codes.");

        Span<int> codes = stackalloc int[count];
        Span<byte> values = stackalloc byte[count];
        for (int i = 0; i < count; i++)
        {
            codes[i] = Read16(bytes[(i * sizeof(ushort))..], note.LittleEndian);
            values[i] = (byte)i;
        }

        ReadOnlySpan<byte> stored = bytes[(count * sizeof(ushort))..];
        codes.Sort(values);
        Span<byte> lengths = stackalloc byte[count];
        int next = 0;
        for (int i = 0; i < count; i++)
        {
            lengths[i] = stored[values[i]];
            if (lengths[i] is 0 or > CodeBits || codes[i] != next)
                throw new MalformedFileException("The codes of the Pentax Huffman table do not follow each other.");
            next += 1 << (CodeBits - lengths[i]);
        }

        return RawHuffmanTable.FromLengths(lengths, values);
    }

    private static int Read16(ReadOnlySpan<byte> bytes, bool littleEndian) =>
        littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);
}
