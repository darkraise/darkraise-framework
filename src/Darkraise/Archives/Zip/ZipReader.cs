using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Darkraise.Archives.Compression;
using Darkraise.Archives.Reading;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Archives.Zip;

/// <summary>Reads ZIP archives, after the APPNOTE of PKWARE. Only the list at the end of the file counts.</summary>
internal sealed class ZipReader : ArchiveReader
{
    private const uint EntryMark = 0x02014B50;
    private const uint EndMark = 0x06054B50;
    private const uint End64Mark = 0x06064B50;
    private const uint Locator64Mark = 0x07064B50;
    private const int EndBytes = 22;
    private const int Locator64Bytes = 20;

    private readonly IByteSource _source;
    private readonly ArchiveOptions _options;
    private readonly List<ZipEntry> _files = [];
    private readonly string? _comment;
    private long _start;

    internal ZipReader(IByteSource source, ArchiveOptions options, CancellationToken cancellationToken)
    {
        _source = source;
        _options = options;
        (long at, long size, long count, byte[] comment) = FindList();
        if (count > options.MaxEntries)
            throw new ImageLimitExceededException($"The archive has {count} entries, and {options.MaxEntries} are allowed.");
        if (size > options.MaxHeaderBytes)
        {
            throw new ImageLimitExceededException(
                $"The list of the archive has {size} bytes, and {options.MaxHeaderBytes} are allowed."
            );
        }

        _comment = comment.Length == 0 ? null : ArchiveNames.Decode(comment, isUtf8: false, options);
        byte[] list = new byte[size];
        if (source.ReadAt(at, list) != size)
            throw Damaged();
        Entries = [.. ReadList(list, count, cancellationToken)];
    }

    internal override ArchiveFormat Format => ArchiveFormat.Zip;

    internal override string? Comment => _comment;

    internal static bool IsZip(IByteSource source, ReadOnlySpan<byte> start) =>
        start.StartsWith("PK\u0003\u0004"u8)
        || start.StartsWith("PK\u0005\u0006"u8)
        || start.StartsWith("PK00PK\u0003\u0004"u8)
        || FindEnd(source, out _) >= 0;

    /// <summary>Whether the source ends with the end of a ZIP archive that is whole.</summary>
    internal static bool IsAtEnd(IByteSource source)
    {
        long end = FindEnd(source, out byte[] record);
        if (end < 0 || end + record.Length != source.Length)
            return false;
        long size = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(12));
        byte[] mark = new byte[4];
        return size >= 4
            && size <= end
            && source.ReadAt(end - size, mark) == 4
            && BinaryPrimitives.ReadUInt32LittleEndian(mark) == EntryMark;
    }

    internal override OpenedEntry Open(ArchiveEntry entry, CancellationToken cancellationToken)
    {
        ZipEntry file = _files[entry.Index];
        if (entry.IsEncrypted)
            throw new UnsupportedFormatException("The entry is encrypted, which is not read in a ZIP archive.");
        Span<byte> header = stackalloc byte[30];
        long at = _start + file.Offset;
        if (file.Offset > _source.Length || _source.ReadAt(at, header) != 30 || !header.StartsWith("PK\u0003\u0004"u8))
            throw new MalformedFileException("The entry is not where the list of the ZIP archive says.");
        at += 30 + BinaryPrimitives.ReadUInt16LittleEndian(header[26..]) + BinaryPrimitives.ReadUInt16LittleEndian(header[28..]);
        if (file.PackedLength > _source.Length - at)
            throw new MalformedFileException("The ZIP archive is not whole.");
        var input = new SourceStream(
            _source,
            at,
            file.PackedLength,
            new WorkBudget(_options.MaxExpandedBytes, cancellationToken)
        );
        Stream content = file.Method switch
        {
            0 => input,
            8 => new DeflateStream(input, CompressionMode.Decompress),
            9 => new Deflate64Stream(input),
            12 => new BZip2Stream(input),
            14 => OpenLzma(input, file.Length),
            _ => throw new UnsupportedFormatException($"The entry is packed with method {file.Method}, which is not read."),
        };
        return new OpenedEntry(content, file.Length, Checksum.OfCrc(file.Crc));
    }

    private LzmaStream OpenLzma(Stream input, long length)
    {
        byte[] header = new byte[4 + 5];
        input.ReadExactly(header);
        if (BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(2)) != 5)
            throw Damaged();
        return new LzmaStream(input, header.AsSpan(4), length, new DictionaryBudget(_options.MaxDictionaryBytes));
    }

    private static MalformedFileException Damaged() => new("The list of the ZIP archive is damaged.");

    // Gives the place of the end record; its bytes and the comment come with it.
    private static long FindEnd(IByteSource source, out byte[] record)
    {
        int size = (int)Math.Min(source.Length, EndBytes + ushort.MaxValue);
        byte[] tail = new byte[size];
        long at = source.Length - size;
        size = source.ReadAt(at, tail);
        long loose = -1;
        record = [];
        for (int i = size - EndBytes; i >= 0; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i)) != EndMark)
                continue;
            int comment = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(i + 20)),
                left = size - i - EndBytes;
            // Bytes may follow, and a comment may hold the mark: the record that ends the file is the better one.
            if (comment != left && loose >= 0)
                continue;
            record = tail.AsSpan(i, EndBytes + Math.Min(comment, left)).ToArray();
            loose = at + i;
            if (comment == left)
                break;
        }

        return loose;
    }

    private (long At, long Size, long Count, byte[] Comment) FindList()
    {
        long end = FindEnd(_source, out byte[] record);
        if (end < 0)
            throw new MalformedFileException("The ZIP archive has no list of its entries: it is not whole.");
        var reader = new HeaderReader(record);
        reader.Take(4);
        int disk = reader.UInt16(),
            firstDisk = reader.UInt16(),
            here = reader.UInt16();
        long count = reader.UInt16(),
            size = reader.UInt32(),
            offset = reader.UInt32();
        reader.Take(2);
        byte[] comment = reader.Take(reader.Left).ToArray();
        long listEnd = end;
        byte[] locator = new byte[Locator64Bytes];
        if (
            end >= Locator64Bytes
            && _source.ReadAt(end - Locator64Bytes, locator) == Locator64Bytes
            && BinaryPrimitives.ReadUInt32LittleEndian(locator) == Locator64Mark
        )
        {
            (listEnd, count, size, offset) = ReadEnd64(locator, end);
        }
        else if ((disk != 0 && disk != ushort.MaxValue) || (firstDisk != 0 && firstDisk != ushort.MaxValue) || here != count)
        {
            throw new UnsupportedFormatException("The ZIP archive is split into several files.");
        }

        // Something may be written before the archive without its offsets being changed, a program that unpacks it for one.
        if (size < 0 || offset < 0 || size > listEnd || offset > listEnd - size)
            throw Damaged();
        _start = listEnd - size - offset;
        return (_start + offset, size, count, comment);
    }

    private (long End, long Count, long Size, long Offset) ReadEnd64(byte[] locator, long end)
    {
        byte[] record = new byte[56];
        long at = BinaryPrimitives.ReadInt64LittleEndian(locator.AsSpan(8));
        if (!IsEnd64(at))
        {
            // With bytes before the archive the record lies right before its locator all the same.
            at = end - Locator64Bytes - record.Length;
            if (!IsEnd64(at))
                throw Damaged();
        }

        if (
            BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(24))
            != BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(32))
        )
            throw new UnsupportedFormatException("The ZIP archive is split into several files.");
        return (
            at,
            BinaryPrimitives.ReadInt64LittleEndian(record.AsSpan(32)),
            BinaryPrimitives.ReadInt64LittleEndian(record.AsSpan(40)),
            BinaryPrimitives.ReadInt64LittleEndian(record.AsSpan(48))
        );

        bool IsEnd64(long place) =>
            place >= 0
            && place <= _source.Length - record.Length
            && _source.ReadAt(place, record) == record.Length
            && BinaryPrimitives.ReadUInt32LittleEndian(record) == End64Mark;
    }

    private List<ArchiveEntry> ReadList(byte[] list, long count, CancellationToken cancellationToken)
    {
        var entries = new List<ArchiveEntry>();
        var reader = new HeaderReader(list);
        while (reader.Left >= 4 && reader.UInt32() == EntryMark)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // The number at the end of the file starts at 0 again behind 65,535 when a program knows no better.
            if (entries.Count == _options.MaxEntries)
                throw new ImageLimitExceededException($"The archive has more than {_options.MaxEntries} entries.");
            int system = reader.UInt16() >> 8;
            reader.Take(2);
            int flags = reader.UInt16(),
                method = reader.UInt16();
            uint dosTime = reader.UInt32(),
                crc = reader.UInt32();
            long packed = reader.UInt32(),
                length = reader.UInt32();
            int nameLength = reader.UInt16(),
                extraLength = reader.UInt16(),
                commentLength = reader.UInt16();
            reader.Take(4);
            uint attributes = reader.UInt32();
            long offset = reader.UInt32();
            ReadOnlySpan<byte> name = reader.Take(nameLength),
                extra = reader.Take(extraLength);
            reader.Take(commentLength);
            DateTimeOffset? time = ArchiveTime.FromDos(dosTime);
            string? unicodeName = ReadExtra(extra, name, ref length, ref packed, ref offset, ref time);
            if (length < 0 || packed < 0 || offset < 0)
                throw Damaged();
            string path = unicodeName ?? ArchiveNames.Decode(name, (flags & 0x800) != 0, _options);
            uint mode = system is 3 or 19 ? attributes >> 28 : 0;
            _files.Add(new ZipEntry(method, offset, packed, length, crc));
            entries.Add(
                new ArchiveEntry(entries.Count, path)
                {
                    Kind =
                        path.EndsWith('/') || path.EndsWith('\\') || (attributes & 0x10) != 0 || mode == 4
                            ? ArchiveEntryKind.Folder
                        : mode == 0xA ? ArchiveEntryKind.Link
                        : mode is 0 or 8 ? ArchiveEntryKind.File
                        : ArchiveEntryKind.Other,
                    Length = length,
                    Modified = time,
                    IsEncrypted = (flags & 1) != 0,
                }
            );
        }

        if (entries.Count < count)
            throw Damaged();
        return entries;
    }

    private static string? ReadExtra(
        ReadOnlySpan<byte> extra,
        ReadOnlySpan<byte> name,
        ref long length,
        ref long packed,
        ref long offset,
        ref DateTimeOffset? time
    )
    {
        string? path = null;
        while (extra.Length >= 4)
        {
            int id = BinaryPrimitives.ReadUInt16LittleEndian(extra),
                size = BinaryPrimitives.ReadUInt16LittleEndian(extra[2..]);
            // Some programs leave a few bytes behind the last field.
            if (size > extra.Length - 4)
                break;
            var field = new HeaderReader(extra.Slice(4, size));
            extra = extra[(4 + size)..];
            switch (id)
            {
                case 0x0001:
                    if (length == uint.MaxValue)
                        length = (long)field.UInt64();
                    if (packed == uint.MaxValue)
                        packed = (long)field.UInt64();
                    if (offset == uint.MaxValue)
                        offset = (long)field.UInt64();
                    break;
                case 0x5455 when size >= 5 && (field.Byte() & 1) != 0:
                    time = ArchiveTime.FromUnix((int)field.UInt32()) ?? time;
                    break;
                case 0x000A when size >= 32:
                    field.Take(8);
                    time = ArchiveTime.FromFileTime(field.UInt64()) ?? time;
                    break;
                case 0x7075 when size > 5 && field.Byte() == 1 && field.UInt32() == Crc32.Compute(name):
                    path = Encoding.UTF8.GetString(field.Take(field.Left));
                    break;
            }
        }

        return path;
    }

    private readonly record struct ZipEntry(int Method, long Offset, long PackedLength, long Length, uint Crc);
}
