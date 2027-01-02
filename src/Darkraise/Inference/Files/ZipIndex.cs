using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Inference.Files;

/// <summary>
/// The list of a ZIP archive whose entries are used where they lie, so they have to be stored and not compressed. Checksums are
/// not looked at, because PyTorch can write other numbers in their place.
/// </summary>
internal sealed class ZipIndex
{
    private const uint EntryMark = 0x02014B50;
    private const uint LocalMark = 0x04034B50;
    private const uint EndMark = 0x06054B50;
    private const uint End64Mark = 0x06064B50;
    private const uint Locator64Mark = 0x07064B50;
    private const int EndBytes = 22;
    private const int End64Bytes = 56;
    private const int Locator64Bytes = 20;
    private const int EntryBytes = 46;
    private const int LocalBytes = 30;
    private const string Kind = "ZIP archive of the PyTorch model";

    private readonly MappedFile _file;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    internal ZipIndex(MappedFile file, InferenceLimits limits, CancellationToken cancellationToken)
    {
        _file = file;
        (long at, long size, long count) = FindList(file);
        if (count > size / EntryBytes)
            throw Damaged($"it says that it has {count} entries, and their list has {size} bytes");
        // Beside the weights there are the pickle and some notes on the format.
        const int others = 16;
        if (count > (long)limits.MaxTensors + others)
            throw new InferenceLimitExceededException(
                $"The {Kind} has {count} entries, and {limits.MaxTensors} weights are allowed."
            );
        FileCursor cursor = new(file, at, Kind, limits.MaxHeaderBytes);
        for (long i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadEntry(cursor);
        }

        if (cursor.Position != at + size)
            throw Damaged("the list of its entries has another length than it says");
    }

    internal IReadOnlyCollection<string> Names => _entries.Keys;

    /// <summary>Where the content of an entry lies.</summary>
    /// <exception cref="MalformedFileException">There is no such entry, or it is not where the list says.</exception>
    internal (long Offset, long Length) Find(string name)
    {
        if (!_entries.TryGetValue(name, out Entry entry))
            throw Damaged($"it has no entry {FileCursor.Quote(name)}");
        if ((entry.Flags & 1) != 0 || entry.Method != 0)
            throw new UnsupportedFormatException(
                $"The entry {FileCursor.Quote(name)} of the PyTorch model is compressed or encrypted, which is not read."
            );
        if (entry.PackedLength != entry.Length)
            throw Damaged($"the entry {FileCursor.Quote(name)} has two lengths");
        if (entry.Header > _file.Length - LocalBytes)
            throw Damaged($"the entry {FileCursor.Quote(name)} is not in the file");
        ReadOnlySpan<byte> local = _file.Slice(entry.Header, LocalBytes);
        if (BinaryPrimitives.ReadUInt32LittleEndian(local) != LocalMark)
            throw Damaged($"the entry {FileCursor.Quote(name)} is not where the list says");
        // The local header can be padded to align the content, so its own lengths count.
        long start =
            entry.Header
            + LocalBytes
            + BinaryPrimitives.ReadUInt16LittleEndian(local[26..])
            + BinaryPrimitives.ReadUInt16LittleEndian(local[28..]);
        if (start > _file.Length || entry.Length > _file.Length - start)
            throw Damaged($"the entry {FileCursor.Quote(name)} goes over the end of the file");
        return (start, entry.Length);
    }

    private static MalformedFileException Damaged(string why) => new($"The {Kind} is damaged: {why}.");

    private static (long At, long Size, long Count) FindList(MappedFile file)
    {
        long end = FindEnd(file);
        ReadOnlySpan<byte> record = file.Slice(end, EndBytes);
        long count = BinaryPrimitives.ReadUInt16LittleEndian(record[10..]),
            size = BinaryPrimitives.ReadUInt32LittleEndian(record[12..]),
            at = BinaryPrimitives.ReadUInt32LittleEndian(record[16..]);
        long limit = end;
        if (
            end >= Locator64Bytes
            && file.Slice(end - Locator64Bytes, Locator64Bytes) is var locator
            && BinaryPrimitives.ReadUInt32LittleEndian(locator) == Locator64Mark
        )
        {
            limit = BinaryPrimitives.ReadInt64LittleEndian(locator[8..]);
            if (limit < 0 || limit > end - Locator64Bytes - End64Bytes)
                throw Damaged("its end is not where it says");
            record = file.Slice(limit, End64Bytes);
            if (BinaryPrimitives.ReadUInt32LittleEndian(record) != End64Mark)
                throw Damaged("its end is not where it says");
            count = BinaryPrimitives.ReadInt64LittleEndian(record[32..]);
            size = BinaryPrimitives.ReadInt64LittleEndian(record[40..]);
            at = BinaryPrimitives.ReadInt64LittleEndian(record[48..]);
        }

        if (count < 0 || size < 0 || at < 0 || size > limit || at > limit - size)
            throw Damaged("the list of its entries is not in the file");
        return (at, size, count);
    }

    private static long FindEnd(MappedFile file)
    {
        long first = Math.Max(0, file.Length - EndBytes - ushort.MaxValue);
        ReadOnlySpan<byte> tail = file.Slice(first, (int)(file.Length - first));
        for (int i = tail.Length - EndBytes; i >= 0; i--)
        {
            if (
                BinaryPrimitives.ReadUInt32LittleEndian(tail[i..]) == EndMark
                && BinaryPrimitives.ReadUInt16LittleEndian(tail[(i + 20)..]) == tail.Length - i - EndBytes
            )
                return first + i;
        }

        throw Damaged("it has no list of its entries, so it is not whole");
    }

    private void ReadEntry(FileCursor cursor)
    {
        const string what = "the list of its entries";
        ReadOnlySpan<byte> header = cursor.Read(EntryBytes, what);
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != EntryMark)
            throw Damaged("the list of its entries is broken");
        int flags = BinaryPrimitives.ReadUInt16LittleEndian(header[8..]),
            method = BinaryPrimitives.ReadUInt16LittleEndian(header[10..]);
        long packed = BinaryPrimitives.ReadUInt32LittleEndian(header[20..]),
            length = BinaryPrimitives.ReadUInt32LittleEndian(header[24..]),
            offset = BinaryPrimitives.ReadUInt32LittleEndian(header[42..]);
        int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(header[28..]),
            extraLength = BinaryPrimitives.ReadUInt16LittleEndian(header[30..]),
            commentLength = BinaryPrimitives.ReadUInt16LittleEndian(header[32..]);
        string name = cursor.Text(cursor.Read(nameLength, what), "the name of an entry");
        ReadExtra(cursor.Read(extraLength, what), ref length, ref packed, ref offset);
        cursor.Read(commentLength, what);
        if (length < 0 || packed < 0 || offset < 0)
            throw Damaged($"the entry {FileCursor.Quote(name)} has an impossible size");
        if (!_entries.TryAdd(name, new Entry(flags, method, offset, packed, length)))
            throw Damaged($"the entry {FileCursor.Quote(name)} is there twice");
    }

    // The 64-bit numbers stand in the extra field only for those that do not fit into the header.
    private static void ReadExtra(ReadOnlySpan<byte> extra, ref long length, ref long packed, ref long offset)
    {
        while (extra.Length >= 4)
        {
            int id = BinaryPrimitives.ReadUInt16LittleEndian(extra),
                size = BinaryPrimitives.ReadUInt16LittleEndian(extra[2..]);
            if (size > extra.Length - 4)
                break;
            ReadOnlySpan<byte> field = extra.Slice(4, size);
            extra = extra[(4 + size)..];
            if (id != 1)
                continue;
            Take(ref field, ref length);
            Take(ref field, ref packed);
            Take(ref field, ref offset);
            return;
        }

        static void Take(ref ReadOnlySpan<byte> field, ref long value)
        {
            if (value != uint.MaxValue || field.Length < sizeof(long))
                return;
            value = BinaryPrimitives.ReadInt64LittleEndian(field);
            field = field[sizeof(long)..];
        }
    }

    private readonly record struct Entry(int Flags, int Method, long Header, long PackedLength, long Length);
}
