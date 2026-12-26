// Origin: https://github.com/Kalpanika/x3f (src/x3f_io.c)
// Version: commit e8b48cac0de92c1f0e694ac87a9e0fc31d65cbe3, ported to C#.
// Licence: BSD 3-clause, Copyright 2015 Roland Karlsson, Erik Karlsson and Mark Roden (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Sigma;

/// <summary>
/// The rows of the first Foveon cameras: the three colours of a place together, each as its difference from the place before
/// it, by a number among the 1,024 of a table. The numbers are Huffman codes (SD9, SD10, SD14) or have ten bits each (x530).
/// </summary>
/// <remarks>
/// The x530 stores blue first, though its settings put red first as the other cameras' do. The origin leaves the samples in
/// that order.
/// </remarks>
internal sealed class X3fRows
{
    private const int Numbers = 1024;
    private const int Colors = 3;
    private const int RowsPerBand = 16;
    private const uint X530 = 0x3_0005;

    private readonly IByteSource _source;
    private readonly SizeI _size;
    private readonly ushort[] _differences;
    private readonly long _offset;
    private readonly long _length;

    // Of packed rows: their distance. Of coded ones: the codes and the rows' places from _offset on.
    private readonly long _stride;
    private readonly X3fCodes? _codes;
    private readonly uint[] _places;
    private readonly bool _isBlueFirst;

    private X3fRows(
        IByteSource source,
        SizeI size,
        bool isBlueFirst,
        ushort[] differences,
        long offset,
        long length,
        long stride,
        X3fCodes? codes,
        uint[] places
    )
    {
        _source = source;
        _size = size;
        _isBlueFirst = isBlueFirst;
        _differences = differences;
        _offset = offset;
        _length = length;
        _stride = stride;
        _codes = codes;
        _places = places;
    }

    /// <summary>The bytes of the rows.</summary>
    public long StoredBytes => _length;

    /// <summary>Reads the tables before the rows and checks that there are enough bytes for the picture.</summary>
    /// <exception cref="MalformedFileException">The tables are damaged, or the rows are too short.</exception>
    public static X3fRows Read(IByteSource source, X3fSection section, SizeI size)
    {
        long offset = section.DataOffset;
        long end = offset + section.DataLength;
        ushort[] differences = new ushort[Numbers];
        Fill(source, offset, end, MemoryMarshal.AsBytes(differences.AsSpan()), sizeof(ushort));
        offset += Numbers * sizeof(ushort);
        long stride = section.Fields[4];
        if (stride != 0)
        {
            long rowBytes = size.Width * (long)sizeof(uint);
            if (stride < rowBytes || stride * (size.Height - 1L) + rowBytes > end - offset)
                throw TooShort(end - offset, size);
            return new X3fRows(source, size, section.Form == X530, differences, offset, end - offset, stride, null, []);
        }

        uint[] table = new uint[Numbers];
        Fill(source, offset, end, MemoryMarshal.AsBytes(table.AsSpan()), sizeof(uint));
        offset += Numbers * sizeof(uint);
        X3fCodes codes = ReadCodes(table);
        end -= size.Height * (long)sizeof(uint);
        if (end - offset < Math.Max((long)size.Width * size.Height * Colors * codes.Shortest / 8, 1))
            throw TooShort(end - offset, size);
        uint[] places = AllocationHook.Allocate<uint>(size.Height);
        Span<byte> bytes = MemoryMarshal.AsBytes(places.AsSpan());
        Fill(source, end, end + bytes.Length, bytes, sizeof(uint));
        return new X3fRows(source, size, section.Form == X530, differences, offset, end - offset, 0, codes, places);
    }

    /// <summary>The memory that <see cref="Decode"/> takes beside the frame at least, with one worker.</summary>
    public long WorkingBytes() => X3fBitReader.WindowBytes(RunBits()) + PlacesBytes;

    /// <summary>Fills every row of the frame, several at once.</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="heldBytes">What the decode holds beside the frame and the rows' own tables.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="ImageLimitExceededException">The memory beside the frame does not feed one worker.</exception>
    /// <exception cref="MalformedFileException">The rows are damaged.</exception>
    public void Decode(RawFrame frame, long heldBytes, RawDecodeContext context)
    {
        int bands = (_size.Height + RowsPerBand - 1) / RowsPerBand;
        long each = X3fBitReader.WindowBytes(RunBits());
        var workers = new X3fBitReader?[context.WorkersBeside(frame, heldBytes + PlacesBytes, each, bands)];
        try
        {
            for (int i = 0; i < workers.Length; i++)
                workers[i] = new X3fBitReader(_source, _offset, _length, RunBits(), context.CancellationToken);

            int least = 0;
            var gate = new Lock();
            Run(
                (reader, y) =>
                {
                    Span<ushort> row = frame.Row(y);
                    int lowest = 0;
                    if (_codes is null)
                        DecodePacked(reader, y, row);
                    else
                        lowest = DecodeCoded(reader, _codes, y, row);
                    for (int x = 0; _isBlueFirst && x < row.Length; x += Colors)
                        (row[x], row[x + 2]) = (row[x + 2], row[x]);
                    if (lowest < 0)
                    {
                        lock (gate)
                            least = Math.Min(least, lowest);
                    }
                }
            );
            // A row may count below 0; the whole picture then starts as much higher.
            if (least < 0)
                Run((_, y) => Raise(frame.Row(y), -least));
        }
        finally
        {
            foreach (X3fBitReader? reader in workers)
                reader?.Dispose();
        }

        void Run(Action<X3fBitReader, int> decode)
        {
            var runner = new BandRunner(bands, context.CancellationToken);
            runner.Run(
                workers,
                (reader, band) =>
                {
                    int end = Math.Min((band + 1) * RowsPerBand, _size.Height);
                    for (int y = band * RowsPerBand; y < end; y++)
                    {
                        if (!runner.Continue())
                            return false;
                        decode(reader!, y);
                    }

                    return true;
                },
                (_, _) => { }
            );
        }
    }

    // The samples as signed words, negative ones too; returns the lowest of them and 0.
    private int DecodeCoded(X3fBitReader reader, X3fCodes codes, int y, Span<ushort> row)
    {
        reader.Seek(_places[y]);
        X3fBits bits = reader.Run();
        ReadOnlySpan<ushort> differences = _differences;
        (short first, short second, short third) = (0, 0, 0);
        int least = 0;
        for (int x = 0; x < row.Length; x += Colors)
        {
            first += (short)differences[bits.Value(codes)];
            second += (short)differences[bits.Value(codes)];
            third += (short)differences[bits.Value(codes)];
            least = Math.Min(Math.Min(least, first), Math.Min(second, third));
            row[x] = (ushort)first;
            row[x + 1] = (ushort)second;
            row[x + 2] = (ushort)third;
        }

        reader.Leave(bits);
        return least;
    }

    private void DecodePacked(X3fBitReader reader, int y, Span<ushort> row)
    {
        reader.Seek(y * _stride);
        X3fBits bits = reader.Run();
        Span<short> last = stackalloc short[Colors];
        for (int x = 0; x < row.Length; x += Colors)
        {
            uint numbers = BinaryPrimitives.ReverseEndianness(bits.Word());
            for (int color = 0; color < Colors; color++)
            {
                last[color] += (short)_differences[numbers >> color * 10 & Numbers - 1];
                row[x + color] = (ushort)Math.Max(last[color], (short)0);
            }
        }

        reader.Leave(bits);
    }

    private static void Raise(Span<ushort> row, int offset)
    {
        for (int x = 0; x < row.Length; x++)
            row[x] = (ushort)Math.Max((short)(row[x] + offset), (short)0);
    }

    // An entry holds a code's length in its highest five bits and the code in the lowest 27.
    private static X3fCodes ReadCodes(uint[] table)
    {
        var codes = new List<X3fCode>(table.Length);
        for (int i = 0; i < table.Length; i++)
        {
            if (table[i] != 0)
                codes.Add(new X3fCode((int)(table[i] >> X3fCodes.MostLength), table[i] & (1u << X3fCodes.MostLength) - 1, i));
        }

        return X3fCodes.Create(codes);
    }

    // Little-endian numbers of so many bytes, as this machine stores them.
    private static void Fill(IByteSource source, long offset, long end, Span<byte> bytes, int size)
    {
        if (bytes.Length > end - offset || source.ReadAt(offset, bytes) < bytes.Length)
            throw new MalformedFileException("The X3F file's raw picture ends inside its tables.");
        for (int at = 0; !BitConverter.IsLittleEndian && at < bytes.Length; at += size)
            bytes.Slice(at, size).Reverse();
    }

    private static MalformedFileException TooShort(long bytes, SizeI size) =>
        new($"The X3F file has {Math.Max(bytes, 0)} bytes for {size.Width}x{size.Height} samples of three colours.");

    private long PlacesBytes => _places.Length * (long)sizeof(uint);

    private long RunBits() => (long)_size.Width * (_codes is null ? 32 : Colors * _codes.Longest);
}
