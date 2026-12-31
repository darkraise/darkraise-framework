// Origin: https://dechifro.org/dcraw/dcraw.c (parse_ciff)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Canon;

/// <summary>
/// The records of a CIFF file, the structure of a CRW: heaps, each with its table of records at its end, some of which are
/// heaps. A record that does not lie in its heap is left out; of two of one type the last counts.
/// </summary>
internal sealed class CiffFile
{
    private const int MaxRecordsAHeap = 127;
    private const int MaxRecords = 4096;
    private const int MaxDepth = 8;
    private const int MaxValueBytes = 64 * 1024;
    private const int RecordBytes = 10;

    private readonly IByteSource _source;
    private readonly bool _littleEndian;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<ushort, (long Offset, long Length)> _records = [];
    private int _count;

    private CiffFile(IByteSource source, bool littleEndian, CancellationToken cancellationToken)
    {
        _source = source;
        _littleEndian = littleEndian;
        _cancellationToken = cancellationToken;
    }

    /// <summary>Reads the tables of every heap.</summary>
    /// <exception cref="MalformedFileException">The file is no CIFF file, or its first table is not in it.</exception>
    public static CiffFile Open(IByteSource source, RawDecodeContext context)
    {
        const int HeaderBytes = 14;
        Span<byte> header = stackalloc byte[HeaderBytes];
        if (source.ReadAt(0, header) < HeaderBytes || !header[6..].StartsWith("HEAPCCDR"u8))
            throw new MalformedFileException("The file is no Canon CRW.");

        var file = new CiffFile(source, header.StartsWith("II"u8), context.CancellationToken);
        long start = file.Number32(header[2..]);
        if (!file.ReadHeap(start, source.Length - start, 0))
            throw new MalformedFileException("The CRW's table of records is not in the file.");
        return file;
    }

    /// <summary>Where a record's bytes lie in the file; (0, 0) when there is none.</summary>
    /// <param name="type">The type with its storage bits.</param>
    public (long Offset, long Length) Locate(ushort type) => _records.GetValueOrDefault(type);

    /// <summary>The bytes of a record, the first 64 KiB of a longer one; empty when there is none.</summary>
    public byte[] Bytes(ushort type)
    {
        (long offset, long length) = Locate(type);
        byte[] bytes = AllocationHook.Allocate<byte>(Math.Min(length, MaxValueBytes));
        return _source.ReadAt(offset, bytes) == bytes.Length
            ? bytes
            : throw new MalformedFileException($"The CRW ends inside its record {type:X4}.");
    }

    /// <summary>The record as unsigned 16-bit numbers; empty when there is none.</summary>
    public long[] Shorts(ushort type)
    {
        byte[] bytes = Bytes(type);
        long[] numbers = new long[bytes.Length / sizeof(ushort)];
        for (int i = 0; i < numbers.Length; i++)
            numbers[i] = Number16(bytes.AsSpan(i * sizeof(ushort)));
        return numbers;
    }

    /// <summary>The 32-bit number at a place, counted in such numbers, of a record; 0 when it has none there.</summary>
    public uint Number(ushort type, int place)
    {
        byte[] bytes = Bytes(type);
        int at = place * sizeof(uint);
        return bytes.Length >= at + sizeof(uint) ? Number32(bytes.AsSpan(at)) : 0;
    }

    private bool ReadHeap(long start, long length, int depth)
    {
        if (length < sizeof(uint) + sizeof(ushort) || start < 0 || depth > MaxDepth)
            return false;

        Span<byte> number = stackalloc byte[sizeof(uint)];
        long end = start + length - sizeof(uint);
        if (_source.ReadAt(end, number) < number.Length)
            return false;

        long table = start + Number32(number);
        if (table > end - sizeof(ushort) || _source.ReadAt(table, number[..sizeof(ushort)]) < sizeof(ushort))
            return false;

        int count = Number16(number);
        if (count > MaxRecordsAHeap || count * RecordBytes > end - table - sizeof(ushort))
            return false;

        Span<byte> record = stackalloc byte[RecordBytes];
        for (int i = 0; i < count; i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (++_count > MaxRecords)
                throw new ImageLimitExceededException($"The CRW has more than {MaxRecords} records.");

            long at = table + sizeof(ushort) + i * RecordBytes;
            _source.ReadAt(at, record);
            Add(record, at, start, end - start, depth);
        }

        return true;
    }

    private void Add(ReadOnlySpan<byte> record, long at, long heap, long heapLength, int depth)
    {
        const ushort StorageBits = 0xC000;
        const ushort InRecord = 0x4000;
        const ushort HeapBits = 0x3800;
        ushort type = Number16(record);
        if ((type & StorageBits) == InRecord)
        {
            _records[type] = (at + sizeof(ushort), RecordBytes - sizeof(ushort));
            return;
        }

        long length = Number32(record[2..]);
        long offset = Number32(record[6..]);
        if ((type & StorageBits) != 0 || length > heapLength || offset > heapLength - length)
            return;

        if ((type & HeapBits) is 0x2800 or 0x3000)
            ReadHeap(heap + offset, length, depth + 1);
        else
            _records[type] = (heap + offset, length);
    }

    private ushort Number16(ReadOnlySpan<byte> bytes) =>
        _littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);

    private uint Number32(ReadOnlySpan<byte> bytes) =>
        _littleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : BinaryPrimitives.ReadUInt32BigEndian(bytes);
}
