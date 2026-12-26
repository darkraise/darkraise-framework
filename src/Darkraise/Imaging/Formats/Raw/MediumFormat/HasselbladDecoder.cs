// Origin: https://dechifro.org/dcraw/dcraw.c (hasselblad_load_raw, ljpeg_start, ph1_bithuff)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>
/// Hasselblad's compressed samples. They have the markers and tables of lossless JPEG, but their scan is not one: it holds
/// little-endian words of 32 bits, in which two code lengths and then two differences stand for a pair of samples.
/// </summary>
internal static class HasselbladDecoder
{
    /// <summary>The most shots a file holds.</summary>
    public const int MaxShots = 6;

    private const int MostSegments = 64;
    private const int MostHeaderBytes = 1100;
    private const int RowsAbovePredictor = 11;

    /// <summary>Fills every row of the frame with the file's first shot, on one thread: a row may need the one two above it.</summary>
    /// <exception cref="MalformedFileException">The stream is damaged.</exception>
    /// <exception cref="UnsupportedFormatException">It is no lossless one.</exception>
    public static void Decode(IByteSource source, HasselbladFile file, RawFrame frame, RawDecodeContext context)
    {
        (RawHuffmanTable table, int predictor, long scan) = ReadHeader(source, file.Offset, file.Length);
        int width = frame.Width;
        int rowBytes = 3 * width * sizeof(int);
        context.WorkersBeside(frame, rowBytes + table.Bytes, RawBitReader.WindowBytes, 1);
        byte[] rented = CodecBuffers.Rent(rowBytes);
        try
        {
            long length = file.Offset + file.Length - scan;
            using var reader = new RawBitReader(source, scan, length, RawBitOrder.LittleEndianWords, false, context);
            Span<int> rows = MemoryMarshal.Cast<byte, int>(rented.AsSpan(0, rowBytes));
            int start = 0x8000 + file.StartLevel;
            for (int y = 0; y < frame.Height; y++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                Span<int> row = rows.Slice(y % 3 * width, width);
                ReadOnlySpan<int> above =
                    y > 1 && predictor == RowsAbovePredictor ? rows.Slice((y + 1) % 3 * width, width) : default;
                if (file.Shots == 1)
                {
                    DecodeRow(reader, table, row, above, start);
                    Store(row, frame.Row(y));
                }
                else
                {
                    DecodeShots(reader, table, row, above, start, file.Shots, frame.Row(y));
                }
            }
        }
        finally
        {
            CodecBuffers.Return(rented);
        }
    }

    private static void DecodeRow(RawBitReader reader, RawHuffmanTable table, Span<int> row, ReadOnlySpan<int> above, int start)
    {
        (int even, int odd) = (start, start);
        for (int x = 0; x < row.Length; x += 2)
        {
            int evenBits = reader.Symbol(table);
            int oddBits = reader.Symbol(table);
            if (x != 0 && !above.IsEmpty)
            {
                even += above[x] / 2 - above[x - 2] / 2;
                odd += above[x + 1] / 2 - above[x - 1] / 2;
            }

            row[x] = even += Difference(reader, evenBits);
            row[x + 1] = odd += Difference(reader, oddBits);
        }
    }

    // The shots of a place follow each other and are predicted from one another; each has one bit more than a sample.
    private static void DecodeShots(
        RawBitReader reader,
        RawHuffmanTable table,
        Span<int> row,
        ReadOnlySpan<int> above,
        int start,
        int shots,
        Span<ushort> first
    )
    {
        Span<int> differences = stackalloc int[2 * MaxShots];
        differences = differences[..(2 * shots)];
        for (int x = 0; x < row.Length; x += 2)
        {
            for (int i = 0; i < differences.Length; i += 2)
            {
                int bits = reader.Symbol(table);
                int nextBits = reader.Symbol(table);
                differences[i] = Difference(reader, bits);
                differences[i + 1] = Difference(reader, nextBits);
            }

            for (int side = 0; side < 2; side++)
            {
                int column = x + side;
                int value = x == 0 ? start : row[column - 2];
                if (x != 0 && !above.IsEmpty)
                    value += above[column] / 2 - above[column - 2] / 2;

                ReadOnlySpan<int> own = differences.Slice(side * shots, shots);
                first[column] = (ushort)(value + own[0] >> 1);
                foreach (int difference in own)
                    value += difference;
                row[column] = value;
            }
        }
    }

    private static void Store(ReadOnlySpan<int> row, Span<ushort> samples)
    {
        for (int x = 0; x < row.Length; x++)
            samples[x] = (ushort)row[x];
    }

    private static int Difference(RawBitReader reader, int bits)
    {
        int difference = reader.Difference(bits);
        return difference == ushort.MaxValue ? short.MinValue : difference;
    }

    // The segments up to the scan's; of the tables only the first counts.
    private static (RawHuffmanTable Table, int Predictor, long Scan) ReadHeader(IByteSource source, long offset, long length)
    {
        const int StartOfImage = 0xD8;
        const int LosslessFrame = 0xC3;
        const int Tables = 0xC4;
        const int StartOfScan = 0xDA;
        long end = offset + length;
        long at = offset;
        Span<byte> data = stackalloc byte[MostHeaderBytes];
        RawHuffmanTable? table = null;
        bool isLossless = false;
        if (Marker(source, ref at, end) != StartOfImage)
            throw new MalformedFileException("The Hasselblad samples do not start with a JPEG header.");

        for (int segment = 0; segment < MostSegments; segment++)
        {
            int marker = Marker(source, ref at, end);
            if (end - at < 2 || source.ReadAt(at, data[..2]) < 2)
                break;

            int size = BinaryPrimitives.ReadUInt16BigEndian(data) - 2;
            at += 2;
            if (size < 0 || size > end - at)
                break;

            Span<byte> body = data[..Math.Min(size, data.Length)];
            if (source.ReadAt(at, body) < body.Length)
                break;

            at += size;
            switch (marker)
            {
                case LosslessFrame:
                    isLossless = true;
                    break;
                case Tables:
                    table = FirstTable(body) ?? table;
                    break;
                case StartOfScan:
                    if (!isLossless)
                        throw new UnsupportedFormatException("The Hasselblad samples are JPEG, but not lossless.");
                    if (table is null)
                        throw new MalformedFileException("The Hasselblad samples have no Huffman table.");
                    if (body.IsEmpty || 1 + body[0] * 2 >= body.Length)
                        throw new MalformedFileException("The scan header of the Hasselblad samples is cut off.");
                    return (table, body[1 + body[0] * 2], at);
            }
        }

        throw new MalformedFileException("The JPEG header of the Hasselblad samples ends before their scan.");
    }

    // A byte 0xFF may fill the place before a marker, and these files have one after their frame header.
    private static int Marker(IByteSource source, ref long at, long end)
    {
        const int MostFill = 16;
        Span<byte> bytes = stackalloc byte[MostFill];
        bytes = bytes[..(int)Math.Clamp(end - at, 0, MostFill)];
        bytes = bytes[..source.ReadAt(at, bytes)];
        int place = bytes.IndexOfAnyExcept((byte)0xFF);
        if (place < 1)
            throw new MalformedFileException("The JPEG header of the Hasselblad samples has no marker where one belongs.");

        at += place + 1;
        return bytes[place];
    }

    private static RawHuffmanTable? FirstTable(ReadOnlySpan<byte> body)
    {
        const int Counts = 16;
        while (body.Length > Counts)
        {
            int number = body[0];
            ReadOnlySpan<byte> counted = body[1..];
            int values = 0;
            for (int i = 0; i < Counts; i++)
                values += counted[i];
            if (values > counted.Length - Counts)
                break;

            counted = counted[..(Counts + values)];
            if (number == 0)
            {
                if (counted[Counts..].ContainsAnyExceptInRange((byte)0, (byte)16))
                    throw new MalformedFileException("The Hasselblad samples have a difference of more than 16 bits.");
                return RawHuffmanTable.Create(counted);
            }

            body = body[(1 + counted.Length)..];
        }

        return null;
    }
}
