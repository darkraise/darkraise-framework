using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Darkraise.IO;

namespace Darkraise.Documents.Zip;

public enum ZipCopyRefusal
{
    DuplicateEntryName,
    EncryptedEntry,
    MultiDisk,
    UnsupportedMethod,
}

/// <summary>The archive or the plan is one the copier will not rewrite; nothing was written.</summary>
public sealed class ZipCopyRefusedException : Exception
{
    public ZipCopyRefusedException(ZipCopyRefusal reason)
        : base(Describe(reason)) => Reason = reason;

    public ZipCopyRefusal Reason { get; }

    private static string Describe(ZipCopyRefusal reason) =>
        reason switch
        {
            ZipCopyRefusal.DuplicateEntryName => "Two entries share one name.",
            ZipCopyRefusal.EncryptedEntry => "The archive holds an encrypted entry.",
            ZipCopyRefusal.MultiDisk => "The archive spans several disks.",
            ZipCopyRefusal.UnsupportedMethod =>
                "The archive holds an entry compressed with a method other than store or deflate.",
            _ => "The archive cannot be copied.",
        };
}

/// <summary>One entry of the output archive, in output order.</summary>
public sealed class ZipEntryPlan
{
    private ZipEntryPlan(string targetName, string? sourceName, ReadOnlyMemory<byte> content, bool stored, DateTime entryTime)
    {
        TargetName = targetName;
        SourceName = sourceName;
        Content = content;
        Stored = stored;
        EntryTime = entryTime;
    }

    public string TargetName { get; }

    /// <summary>The source entry copied verbatim, or null for an entry written from <see cref="Content"/>.</summary>
    public string? SourceName { get; }

    public ReadOnlyMemory<byte> Content { get; }

    public bool Stored { get; }

    public DateTime EntryTime { get; }

    /// <summary>Copies the source entry's local header and compressed bytes unchanged; only a new name rewrites the header.</summary>
    public static ZipEntryPlan Copy(string sourceName, string targetName)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourceName);
        ArgumentException.ThrowIfNullOrEmpty(targetName);
        return new ZipEntryPlan(targetName, sourceName, ReadOnlyMemory<byte>.Empty, stored: false, default);
    }

    /// <summary>
    /// Writes <paramref name="content"/> as a new entry, stored or deflated. <paramref name="entryTime"/> is its DOS
    /// timestamp, passed in so the same plan always produces the same bytes.
    /// </summary>
    public static ZipEntryPlan Write(string targetName, ReadOnlyMemory<byte> content, bool stored, DateTime entryTime)
    {
        ArgumentException.ThrowIfNullOrEmpty(targetName);
        return new ZipEntryPlan(targetName, null, content, stored, entryTime);
    }
}

/// <summary>
/// Writes a new ZIP archive from a plan of entries copied verbatim from a source archive or written fresh. The whole
/// source archive and the plan are validated before the first byte is written; copied data streams in constant
/// memory. Only the store and deflate methods are supported.
/// </summary>
public static class ZipEntryCopier
{
    private const uint LocalSignature = 0x04034b50;
    private const uint CentralSignature = 0x02014b50;
    private const uint EndSignature = 0x06054b50;
    private const uint Zip64EndSignature = 0x06064b50;
    private const uint Zip64LocatorSignature = 0x07064b50;
    private const uint DescriptorSignature = 0x08074b50;
    private const ushort Zip64ExtraId = 0x0001;
    private const ushort Utf8NameFlag = 0x0800;
    private const ushort DataDescriptorFlag = 0x0008;

    // Bit 0 is traditional or AES encryption, bit 6 strong encryption.
    private const ushort EncryptionFlags = 0x0041;
    private const ushort Zip64Version = 45;
    private const int EndRecordSize = 22;
    private const int LocatorSize = 20;
    private const int Zip64EndSize = 56;
    private const int CentralFixedSize = 46;
    private const int LocalFixedSize = 30;
    private const uint Marker32 = 0xFFFFFFFF;
    private const ushort Marker16 = 0xFFFF;
    private const int CopyBufferSize = 81920;

    public static async Task CopyAsync(
        Stream source,
        Stream destination,
        IReadOnlyList<ZipEntryPlan> plan,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(plan);
        if (!source.CanRead || !source.CanSeek)
            throw new ArgumentException("The source archive must be readable and seekable.", nameof(source));
        if (!destination.CanWrite)
            throw new ArgumentException("The destination must be writable.", nameof(destination));

        var entries = await ReadCentralDirectoryAsync(source, cancellationToken);
        var steps = await PrepareAsync(source, entries, plan, cancellationToken);

        var position = 0L;
        var central = new List<byte[]>(steps.Count);
        var buffer = new byte[CopyBufferSize];
        foreach (var step in steps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var offset = position;
            if (step.Source is { } entry)
            {
                var header = step.LocalHeader!;
                await destination.WriteAsync(header, cancellationToken);
                position += header.Length;
                position += await CopyRangeAsync(
                    source,
                    destination,
                    step.DataStart,
                    entry.CompressedSize + step.DescriptorLength,
                    buffer,
                    cancellationToken
                );
                central.Add(CopiedCentralRecord(entry, step.TargetNameBytes, step.Flags, offset));
            }
            else
            {
                var written = Compose(step.Plan);
                var header = LocalHeader(written, step.TargetNameBytes, step.Flags);
                await destination.WriteAsync(header, cancellationToken);
                await destination.WriteAsync(written.Data, cancellationToken);
                position += header.Length + written.Data.Length;
                central.Add(WrittenCentralRecord(written, step.TargetNameBytes, step.Flags, offset));
            }
        }

        var centralStart = position;
        foreach (var record in central)
        {
            await destination.WriteAsync(record, cancellationToken);
            position += record.Length;
        }

        await destination.WriteAsync(EndRecords(central.Count, centralStart, position - centralStart), cancellationToken);
    }

    private sealed record CentralEntry(
        string Name,
        byte[] NameBytes,
        ushort VersionMadeBy,
        ushort VersionNeeded,
        ushort Flags,
        ushort Method,
        ushort Time,
        ushort Date,
        uint Crc,
        long CompressedSize,
        long UncompressedSize,
        bool CompressedIsZip64,
        bool UncompressedIsZip64,
        byte[] ExtraWithoutZip64,
        byte[] Comment,
        ushort InternalAttributes,
        uint ExternalAttributes,
        long LocalHeaderOffset
    );

    private sealed record Step(
        ZipEntryPlan Plan,
        CentralEntry? Source,
        byte[] TargetNameBytes,
        ushort Flags,
        byte[]? LocalHeader,
        long DataStart,
        int DescriptorLength
    );

    private sealed record WrittenEntry(ushort Method, ushort Time, ushort Date, uint Crc, int UncompressedSize, byte[] Data);

    private static async Task<List<CentralEntry>> ReadCentralDirectoryAsync(Stream source, CancellationToken cancellationToken)
    {
        var length = source.Length;
        var tailLength = (int)Math.Min(length, EndRecordSize + ushort.MaxValue + LocatorSize);
        var tail = new byte[tailLength];
        source.Position = length - tailLength;
        await source.ReadExactlyAsync(tail, cancellationToken);

        var end = -1;
        for (var candidate = tailLength - EndRecordSize; candidate >= 0; candidate--)
        {
            if (
                BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(candidate)) == EndSignature
                && candidate + EndRecordSize + BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(candidate + 20)) == tailLength
            )
            {
                end = candidate;
                break;
            }
        }

        if (end < 0)
            throw new InvalidDataException("The archive has no end of central directory record.");

        var record = tail.AsSpan(end);
        long diskNumber = BinaryPrimitives.ReadUInt16LittleEndian(record[4..]);
        long centralDisk = BinaryPrimitives.ReadUInt16LittleEndian(record[6..]);
        long entriesOnDisk = BinaryPrimitives.ReadUInt16LittleEndian(record[8..]);
        long entryCount = BinaryPrimitives.ReadUInt16LittleEndian(record[10..]);
        long centralSize = BinaryPrimitives.ReadUInt32LittleEndian(record[12..]);
        long centralOffset = BinaryPrimitives.ReadUInt32LittleEndian(record[16..]);

        if (
            end >= LocatorSize
            && BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end - LocatorSize)) == Zip64LocatorSignature
        )
        {
            var locator = tail.AsSpan(end - LocatorSize);
            if (
                BinaryPrimitives.ReadUInt32LittleEndian(locator[4..]) != 0
                || BinaryPrimitives.ReadUInt32LittleEndian(locator[16..]) > 1
            )
                throw new ZipCopyRefusedException(ZipCopyRefusal.MultiDisk);
            var zip64Offset = checked((long)BinaryPrimitives.ReadUInt64LittleEndian(locator[8..]));
            var zip64End = await ReadAtAsync(source, zip64Offset, Zip64EndSize, cancellationToken);
            if (BinaryPrimitives.ReadUInt32LittleEndian(zip64End) != Zip64EndSignature)
                throw new InvalidDataException("The ZIP64 end of central directory record is missing.");
            diskNumber = BinaryPrimitives.ReadUInt32LittleEndian(zip64End.AsSpan(16));
            centralDisk = BinaryPrimitives.ReadUInt32LittleEndian(zip64End.AsSpan(20));
            entriesOnDisk = checked((long)BinaryPrimitives.ReadUInt64LittleEndian(zip64End.AsSpan(24)));
            entryCount = checked((long)BinaryPrimitives.ReadUInt64LittleEndian(zip64End.AsSpan(32)));
            centralSize = checked((long)BinaryPrimitives.ReadUInt64LittleEndian(zip64End.AsSpan(40)));
            centralOffset = checked((long)BinaryPrimitives.ReadUInt64LittleEndian(zip64End.AsSpan(48)));
        }

        if (diskNumber != 0 || centralDisk != 0 || entriesOnDisk != entryCount)
            throw new ZipCopyRefusedException(ZipCopyRefusal.MultiDisk);
        // ZIP64 values reach long.MaxValue, so every bound subtracts rather than adds.
        if (centralSize > int.MaxValue || centralOffset > length || centralSize > length - centralOffset)
            throw new InvalidDataException("The central directory lies outside the archive.");

        var directory = await ReadAtAsync(source, centralOffset, (int)centralSize, cancellationToken);
        var entries = new List<CentralEntry>((int)Math.Min(entryCount, 65536));
        var names = new HashSet<string>(StringComparer.Ordinal);
        var position = 0;
        for (var index = 0L; index < entryCount; index++)
        {
            var entry = ParseCentralEntry(directory, ref position, length);
            if ((entry.Flags & EncryptionFlags) != 0)
                throw new ZipCopyRefusedException(ZipCopyRefusal.EncryptedEntry);
            if (entry.Method is not (0 or 8))
                throw new ZipCopyRefusedException(ZipCopyRefusal.UnsupportedMethod);
            if (!names.Add(entry.Name))
                throw new ZipCopyRefusedException(ZipCopyRefusal.DuplicateEntryName);
            entries.Add(entry);
        }

        return entries;
    }

    private static CentralEntry ParseCentralEntry(byte[] directory, ref int position, long archiveLength)
    {
        if (
            position + CentralFixedSize > directory.Length
            || BinaryPrimitives.ReadUInt32LittleEndian(directory.AsSpan(position)) != CentralSignature
        )
            throw new InvalidDataException("A central directory record is malformed.");

        var record = directory.AsSpan(position);
        var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(record[28..]);
        var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(record[30..]);
        var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(record[32..]);
        var size = CentralFixedSize + nameLength + extraLength + commentLength;
        if (position + size > directory.Length)
            throw new InvalidDataException("A central directory record runs past the directory.");

        uint compressed32 = BinaryPrimitives.ReadUInt32LittleEndian(record[20..]);
        uint uncompressed32 = BinaryPrimitives.ReadUInt32LittleEndian(record[24..]);
        uint offset32 = BinaryPrimitives.ReadUInt32LittleEndian(record[42..]);
        long diskStart = BinaryPrimitives.ReadUInt16LittleEndian(record[34..]);
        long compressed = compressed32;
        long uncompressed = uncompressed32;
        long offset = offset32;

        var extra = record.Slice(CentralFixedSize + nameLength, extraLength);
        var kept = new List<byte>(extraLength);
        var cursor = 0;
        while (cursor + 4 <= extra.Length)
        {
            var id = BinaryPrimitives.ReadUInt16LittleEndian(extra[cursor..]);
            var fieldSize = BinaryPrimitives.ReadUInt16LittleEndian(extra[(cursor + 2)..]);
            if (cursor + 4 + fieldSize > extra.Length)
                break;
            var field = extra.Slice(cursor + 4, fieldSize);
            if (id == Zip64ExtraId)
            {
                var read = 0;
                if (uncompressed32 == Marker32)
                    uncompressed = ReadZip64Field(field, ref read);
                if (compressed32 == Marker32)
                    compressed = ReadZip64Field(field, ref read);
                if (offset32 == Marker32)
                    offset = ReadZip64Field(field, ref read);
                if (diskStart == Marker16 && read + 4 <= field.Length)
                    diskStart = BinaryPrimitives.ReadUInt32LittleEndian(field[read..]);
            }
            else
            {
                kept.AddRange(extra.Slice(cursor, 4 + fieldSize));
            }

            cursor += 4 + fieldSize;
        }

        if (diskStart != 0)
            throw new ZipCopyRefusedException(ZipCopyRefusal.MultiDisk);
        if (offset < 0 || compressed < 0 || offset > archiveLength || compressed > archiveLength - offset)
            throw new InvalidDataException("A central directory record points outside the archive.");

        var entry = new CentralEntry(
            Encoding.UTF8.GetString(record.Slice(CentralFixedSize, nameLength)),
            record.Slice(CentralFixedSize, nameLength).ToArray(),
            BinaryPrimitives.ReadUInt16LittleEndian(record[4..]),
            BinaryPrimitives.ReadUInt16LittleEndian(record[6..]),
            BinaryPrimitives.ReadUInt16LittleEndian(record[8..]),
            BinaryPrimitives.ReadUInt16LittleEndian(record[10..]),
            BinaryPrimitives.ReadUInt16LittleEndian(record[12..]),
            BinaryPrimitives.ReadUInt16LittleEndian(record[14..]),
            BinaryPrimitives.ReadUInt32LittleEndian(record[16..]),
            compressed,
            uncompressed,
            compressed32 == Marker32,
            uncompressed32 == Marker32,
            [.. kept],
            record.Slice(CentralFixedSize + nameLength + extraLength, commentLength).ToArray(),
            BinaryPrimitives.ReadUInt16LittleEndian(record[36..]),
            BinaryPrimitives.ReadUInt32LittleEndian(record[38..]),
            offset
        );
        position += size;
        return entry;
    }

    private static long ReadZip64Field(ReadOnlySpan<byte> field, ref int read)
    {
        if (read + 8 > field.Length)
            throw new InvalidDataException("A ZIP64 extra field is too short.");
        var value = BinaryPrimitives.ReadUInt64LittleEndian(field[read..]);
        read += 8;
        return value > long.MaxValue ? throw new InvalidDataException("A ZIP64 size is out of range.") : (long)value;
    }

    private static async Task<List<Step>> PrepareAsync(
        Stream source,
        List<CentralEntry> entries,
        IReadOnlyList<ZipEntryPlan> plan,
        CancellationToken cancellationToken
    )
    {
        var byName = entries.ToDictionary(entry => entry.Name, StringComparer.Ordinal);
        var targets = new HashSet<string>(StringComparer.Ordinal);
        var steps = new List<Step>(plan.Count);
        foreach (var item in plan)
        {
            if (item is null)
                throw new ArgumentException("The plan holds a null entry.", nameof(plan));
            if (!targets.Add(item.TargetName))
                throw new ZipCopyRefusedException(ZipCopyRefusal.DuplicateEntryName);

            var nameBytes = Encoding.UTF8.GetBytes(item.TargetName);
            if (nameBytes.Length > ushort.MaxValue)
                throw new ArgumentException($"The entry name '{item.TargetName}' is too long.", nameof(plan));
            var nameFlag = IsAscii(nameBytes) ? (ushort)0 : Utf8NameFlag;
            if (item.SourceName is null)
            {
                steps.Add(new Step(item, null, nameBytes, nameFlag, null, 0, 0));
                continue;
            }

            if (!byName.TryGetValue(item.SourceName, out var entry))
                throw new ArgumentException($"The source archive has no entry named '{item.SourceName}'.", nameof(plan));
            steps.Add(await PrepareCopyAsync(source, item, entry, nameBytes, nameFlag, cancellationToken));
        }

        return steps;
    }

    private static async Task<Step> PrepareCopyAsync(
        Stream source,
        ZipEntryPlan item,
        CentralEntry entry,
        byte[] nameBytes,
        ushort nameFlag,
        CancellationToken cancellationToken
    )
    {
        var fixedPart = await ReadAtAsync(source, entry.LocalHeaderOffset, LocalFixedSize, cancellationToken);
        if (BinaryPrimitives.ReadUInt32LittleEndian(fixedPart) != LocalSignature)
            throw new InvalidDataException($"The local header of '{entry.Name}' is missing.");
        var localNameLength = BinaryPrimitives.ReadUInt16LittleEndian(fixedPart.AsSpan(26));
        var localExtraLength = BinaryPrimitives.ReadUInt16LittleEndian(fixedPart.AsSpan(28));
        var variable = await ReadAtAsync(
            source,
            entry.LocalHeaderOffset + LocalFixedSize,
            localNameLength + localExtraLength,
            cancellationToken
        );
        var localFlags = BinaryPrimitives.ReadUInt16LittleEndian(fixedPart.AsSpan(6));
        var dataStart = entry.LocalHeaderOffset + LocalFixedSize + localNameLength + localExtraLength;

        var descriptorLength = 0;
        if ((localFlags & DataDescriptorFlag) != 0)
        {
            var sizeWidth = HasZip64Field(variable.AsSpan(localNameLength)) ? 8 : 4;
            var start = dataStart + entry.CompressedSize;
            var probe = await ReadAtAsync(source, start, 4, cancellationToken);
            var signed = BinaryPrimitives.ReadUInt32LittleEndian(probe) == DescriptorSignature;
            descriptorLength = (signed ? 4 : 0) + 4 + (2 * sizeWidth);
        }

        if (dataStart > source.Length || entry.CompressedSize > source.Length - dataStart - descriptorLength)
            throw new InvalidDataException($"The data of '{entry.Name}' runs past the archive.");

        if (string.Equals(item.TargetName, entry.Name, StringComparison.Ordinal))
            return new Step(item, entry, entry.NameBytes, entry.Flags, [.. fixedPart, .. variable], dataStart, descriptorLength);

        var header = new byte[LocalFixedSize + nameBytes.Length + localExtraLength];
        fixedPart.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), (ushort)(localFlags | nameFlag));
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(26), (ushort)nameBytes.Length);
        nameBytes.CopyTo(header, LocalFixedSize);
        variable.AsSpan(localNameLength).CopyTo(header.AsSpan(LocalFixedSize + nameBytes.Length));
        return new Step(item, entry, nameBytes, (ushort)(entry.Flags | nameFlag), header, dataStart, descriptorLength);
    }

    private static bool HasZip64Field(ReadOnlySpan<byte> extra)
    {
        var cursor = 0;
        while (cursor + 4 <= extra.Length)
        {
            if (BinaryPrimitives.ReadUInt16LittleEndian(extra[cursor..]) == Zip64ExtraId)
                return true;
            cursor += 4 + BinaryPrimitives.ReadUInt16LittleEndian(extra[(cursor + 2)..]);
        }

        return false;
    }

    private static bool IsAscii(byte[] bytes) => Array.TrueForAll(bytes, value => value < 0x80);

    private static async Task<long> CopyRangeAsync(
        Stream source,
        Stream destination,
        long start,
        long count,
        byte[] buffer,
        CancellationToken cancellationToken
    )
    {
        source.Position = start;
        var remaining = count;
        while (remaining > 0)
        {
            var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken);
            if (read == 0)
                throw new EndOfStreamException("The source archive ended inside an entry.");
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            remaining -= read;
        }

        return count;
    }

    private static async Task<byte[]> ReadAtAsync(Stream source, long offset, int count, CancellationToken cancellationToken)
    {
        if (offset < 0 || count < 0 || offset > source.Length || count > source.Length - offset)
            throw new InvalidDataException("A record lies outside the archive.");
        var bytes = new byte[count];
        source.Position = offset;
        await source.ReadExactlyAsync(bytes, cancellationToken);
        return bytes;
    }

    private static WrittenEntry Compose(ZipEntryPlan plan)
    {
        var (time, date) = DosDateTime(plan.EntryTime);
        var content = plan.Content.Span;
        var crc = Crc32.Compute(content);
        if (plan.Stored)
            return new WrittenEntry(0, time, date, crc, content.Length, content.ToArray());

        using var compressed = new MemoryStream();
        using (var deflate = new DeflateStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write(content);
        return new WrittenEntry(8, time, date, crc, content.Length, compressed.ToArray());
    }

    private static (ushort Time, ushort Date) DosDateTime(DateTime value)
    {
        if (value.Year < 1980)
            value = new DateTime(1980, 1, 1, 0, 0, 0, value.Kind);
        else if (value.Year > 2107)
            value = new DateTime(2107, 12, 31, 23, 59, 58, value.Kind);
        var date = (ushort)(((value.Year - 1980) << 9) | (value.Month << 5) | value.Day);
        var time = (ushort)((value.Hour << 11) | (value.Minute << 5) | (value.Second / 2));
        return (time, date);
    }

    private static byte[] LocalHeader(WrittenEntry entry, byte[] name, ushort flags)
    {
        var header = new byte[LocalFixedSize + name.Length];
        var span = header.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, LocalSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], VersionNeeded(entry.Method));
        BinaryPrimitives.WriteUInt16LittleEndian(span[6..], flags);
        BinaryPrimitives.WriteUInt16LittleEndian(span[8..], entry.Method);
        BinaryPrimitives.WriteUInt16LittleEndian(span[10..], entry.Time);
        BinaryPrimitives.WriteUInt16LittleEndian(span[12..], entry.Date);
        BinaryPrimitives.WriteUInt32LittleEndian(span[14..], entry.Crc);
        BinaryPrimitives.WriteUInt32LittleEndian(span[18..], (uint)entry.Data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[22..], (uint)entry.UncompressedSize);
        BinaryPrimitives.WriteUInt16LittleEndian(span[26..], (ushort)name.Length);
        name.CopyTo(span[LocalFixedSize..]);
        return header;
    }

    private static ushort VersionNeeded(ushort method) => method == 8 ? (ushort)20 : (ushort)10;

    private static byte[] WrittenCentralRecord(WrittenEntry entry, byte[] name, ushort flags, long offset) =>
        CentralRecord(
            versionMadeBy: 20,
            VersionNeeded(entry.Method),
            flags,
            entry.Method,
            entry.Time,
            entry.Date,
            entry.Crc,
            entry.Data.Length,
            entry.UncompressedSize,
            compressedAsZip64: false,
            uncompressedAsZip64: false,
            name,
            extra: [],
            comment: [],
            internalAttributes: 0,
            externalAttributes: 0,
            offset
        );

    private static byte[] CopiedCentralRecord(CentralEntry entry, byte[] name, ushort flags, long offset) =>
        CentralRecord(
            entry.VersionMadeBy,
            entry.VersionNeeded,
            flags,
            entry.Method,
            entry.Time,
            entry.Date,
            entry.Crc,
            entry.CompressedSize,
            entry.UncompressedSize,
            entry.CompressedIsZip64,
            entry.UncompressedIsZip64,
            name,
            entry.ExtraWithoutZip64,
            entry.Comment,
            entry.InternalAttributes,
            entry.ExternalAttributes,
            offset
        );

    /// <summary>
    /// Sizes go to the ZIP64 field when they do not fit or the source already kept them there (so a copied local
    /// header's ZIP64 sizes stay consistent with its central record); the offset only when it does not fit.
    /// </summary>
    private static byte[] CentralRecord(
        ushort versionMadeBy,
        ushort versionNeeded,
        ushort flags,
        ushort method,
        ushort time,
        ushort date,
        uint crc,
        long compressedSize,
        long uncompressedSize,
        bool compressedAsZip64,
        bool uncompressedAsZip64,
        byte[] name,
        byte[] extra,
        byte[] comment,
        ushort internalAttributes,
        uint externalAttributes,
        long offset
    )
    {
        var zip64Uncompressed = uncompressedAsZip64 || uncompressedSize >= Marker32;
        var zip64Compressed = compressedAsZip64 || compressedSize >= Marker32;
        var zip64Offset = offset >= Marker32;
        var zip64Size = 8 * ((zip64Uncompressed ? 1 : 0) + (zip64Compressed ? 1 : 0) + (zip64Offset ? 1 : 0));
        var zip64Length = zip64Size == 0 ? 0 : 4 + zip64Size;
        if (extra.Length + zip64Length > ushort.MaxValue)
            throw new InvalidDataException("An entry's extra field is too long to rewrite.");

        var record = new byte[CentralFixedSize + name.Length + extra.Length + zip64Length + comment.Length];
        var span = record.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, CentralSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], versionMadeBy);
        BinaryPrimitives.WriteUInt16LittleEndian(
            span[6..],
            zip64Length == 0 ? versionNeeded : Math.Max(versionNeeded, Zip64Version)
        );
        BinaryPrimitives.WriteUInt16LittleEndian(span[8..], flags);
        BinaryPrimitives.WriteUInt16LittleEndian(span[10..], method);
        BinaryPrimitives.WriteUInt16LittleEndian(span[12..], time);
        BinaryPrimitives.WriteUInt16LittleEndian(span[14..], date);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], crc);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..], zip64Compressed ? Marker32 : (uint)compressedSize);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], zip64Uncompressed ? Marker32 : (uint)uncompressedSize);
        BinaryPrimitives.WriteUInt16LittleEndian(span[28..], (ushort)name.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(span[30..], (ushort)(extra.Length + zip64Length));
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..], (ushort)comment.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(span[36..], internalAttributes);
        BinaryPrimitives.WriteUInt32LittleEndian(span[38..], externalAttributes);
        BinaryPrimitives.WriteUInt32LittleEndian(span[42..], zip64Offset ? Marker32 : (uint)offset);

        var cursor = CentralFixedSize;
        name.CopyTo(span[cursor..]);
        cursor += name.Length;
        if (zip64Length > 0)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(span[cursor..], Zip64ExtraId);
            BinaryPrimitives.WriteUInt16LittleEndian(span[(cursor + 2)..], (ushort)zip64Size);
            cursor += 4;
            if (zip64Uncompressed)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(span[cursor..], (ulong)uncompressedSize);
                cursor += 8;
            }
            if (zip64Compressed)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(span[cursor..], (ulong)compressedSize);
                cursor += 8;
            }
            if (zip64Offset)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(span[cursor..], (ulong)offset);
                cursor += 8;
            }
        }

        extra.CopyTo(span[cursor..]);
        cursor += extra.Length;
        comment.CopyTo(span[cursor..]);
        return record;
    }

    private static byte[] EndRecords(int count, long centralStart, long centralSize)
    {
        var zip64 = count >= Marker16 || centralStart >= Marker32 || centralSize >= Marker32;
        var records = new byte[(zip64 ? Zip64EndSize + LocatorSize : 0) + EndRecordSize];
        var span = records.AsSpan();
        if (zip64)
        {
            var zip64End = centralStart + centralSize;
            BinaryPrimitives.WriteUInt32LittleEndian(span, Zip64EndSignature);
            BinaryPrimitives.WriteUInt64LittleEndian(span[4..], Zip64EndSize - 12);
            BinaryPrimitives.WriteUInt16LittleEndian(span[12..], Zip64Version);
            BinaryPrimitives.WriteUInt16LittleEndian(span[14..], Zip64Version);
            BinaryPrimitives.WriteUInt64LittleEndian(span[24..], (ulong)count);
            BinaryPrimitives.WriteUInt64LittleEndian(span[32..], (ulong)count);
            BinaryPrimitives.WriteUInt64LittleEndian(span[40..], (ulong)centralSize);
            BinaryPrimitives.WriteUInt64LittleEndian(span[48..], (ulong)centralStart);
            var locator = span[Zip64EndSize..];
            BinaryPrimitives.WriteUInt32LittleEndian(locator, Zip64LocatorSignature);
            BinaryPrimitives.WriteUInt64LittleEndian(locator[8..], (ulong)zip64End);
            BinaryPrimitives.WriteUInt32LittleEndian(locator[16..], 1);
            span = span[(Zip64EndSize + LocatorSize)..];
        }

        BinaryPrimitives.WriteUInt32LittleEndian(span, EndSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(span[8..], zip64 ? Marker16 : (ushort)count);
        BinaryPrimitives.WriteUInt16LittleEndian(span[10..], zip64 ? Marker16 : (ushort)count);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], zip64 ? Marker32 : (uint)centralSize);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], zip64 ? Marker32 : (uint)centralStart);
        return records;
    }
}
