using System.Buffers.Binary;
using System.IO.Compression;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Git.Objects;

internal enum PackEntryKind
{
    Commit = 1,
    Tree = 2,
    Blob = 3,
    Tag = 4,
    OffsetDelta = 6,
    ReferenceDelta = 7,
}

internal readonly record struct PackEntryHeader(PackEntryKind Kind, long Size, long DataOffset, long BaseOffset, byte[]? BaseId)
{
    public bool IsDelta => Kind is PackEntryKind.OffsetDelta or PackEntryKind.ReferenceDelta;
}

internal sealed class PackFile : IDisposable
{
    private const int HeaderLength = 12;
    private const int MaxEntryHeaderLength = 32;
    private static ReadOnlySpan<byte> Signature => "PACK"u8;

    private readonly SafeFileHandle _handle;
    private readonly long _dataEnd;

    private PackFile(string packPath, PackIndex index, SafeFileHandle handle, long length)
    {
        PackPath = packPath;
        Index = index;
        Checksum = Convert.ToHexString(index.PackChecksum);
        _handle = handle;
        _dataEnd = length - ObjectId.Length;
    }

    public string PackPath { get; }

    // Two PackFile objects with the same checksum read byte-identical packs, so an offset means the same entry in both.
    public string Checksum { get; }

    public PackIndex Index { get; }

    internal long DataEnd => _dataEnd;

    // Returns null when the index or its pack disappeared or cannot be opened, as happens when a repack replaces them.
    public static PackFile? TryOpen(string indexPath) => TryOpen(indexPath, PackIndex.Read);

    // readIndex lets an ObjectDatabase hand out an index it already parsed; it throws what PackIndex.Read throws.
    internal static PackFile? TryOpen(string indexPath, Func<string, PackIndex> readIndex)
    {
        ArgumentNullException.ThrowIfNull(indexPath);

        var packPath = Path.ChangeExtension(indexPath, ".pack");
        PackIndex index;
        SafeFileHandle handle;
        try
        {
            index = readIndex(indexPath);
            // Sharing Delete lets git gc and repack delete or replace the pack while this handle is open.
            handle = File.OpenHandle(
                packPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                FileOptions.RandomAccess
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        try
        {
            var length = RandomAccess.GetLength(handle);
            Validate(handle, length, index, packPath);
            return new PackFile(packPath, index, handle, length);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public bool TryFindOffset(ReadOnlySpan<byte> id, out long offset) => Index.TryFindOffset(id, out offset);

    public PackEntryHeader ReadHeader(long offset)
    {
        if (offset < HeaderLength || offset >= _dataEnd)
            throw new InvalidDataException($"Pack offset {offset} is outside '{PackPath}'.");

        Span<byte> buffer = stackalloc byte[MaxEntryHeaderLength];
        var available = RandomAccess.Read(_handle, buffer, offset);
        return ParseHeader(buffer[..available], offset);
    }

    // Parses the entry header at the start of bytes, which hold the pack from offset on.
    internal PackEntryHeader ParseHeader(ReadOnlySpan<byte> bytes, long offset)
    {
        var position = 0;

        var current = Next(bytes, ref position);
        var kind = (PackEntryKind)((current >> 4) & 0x7);
        long size = current & 0x0F;
        var shift = 4;
        while ((current & 0x80) != 0)
        {
            current = Next(bytes, ref position);
            if (shift > 56)
                throw new InvalidDataException($"Entry at {offset} in '{PackPath}' has an oversized length.");
            size |= (long)(current & 0x7F) << shift;
            shift += 7;
        }

        long baseOffset = 0;
        byte[]? baseId = null;
        switch (kind)
        {
            case PackEntryKind.Commit or PackEntryKind.Tree or PackEntryKind.Blob or PackEntryKind.Tag:
                break;
            case PackEntryKind.OffsetDelta:
                current = Next(bytes, ref position);
                long distance = current & 0x7F;
                while ((current & 0x80) != 0)
                {
                    current = Next(bytes, ref position);
                    if (distance > (long.MaxValue >> 7) - 1)
                        throw new InvalidDataException($"Entry at {offset} in '{PackPath}' has an oversized base distance.");
                    distance = ((distance + 1) << 7) | (long)(current & 0x7F);
                }
                baseOffset = offset - distance;
                if (distance == 0 || baseOffset < HeaderLength)
                    throw new InvalidDataException($"Entry at {offset} in '{PackPath}' has an invalid base distance.");
                break;
            case PackEntryKind.ReferenceDelta:
                if (position + ObjectId.Length > bytes.Length)
                    throw new InvalidDataException($"Entry at {offset} in '{PackPath}' is truncated.");
                baseId = bytes.Slice(position, ObjectId.Length).ToArray();
                position += ObjectId.Length;
                break;
            default:
                throw new InvalidDataException($"Entry at {offset} in '{PackPath}' has invalid type {(int)kind}.");
        }

        return new PackEntryHeader(kind, size, offset + position, baseOffset, baseId);

        byte Next(ReadOnlySpan<byte> data, ref int index)
        {
            if (index >= data.Length)
                throw new InvalidDataException($"Entry at {offset} in '{PackPath}' is truncated.");
            return data[index++];
        }
    }

    public byte[] Inflate(long dataOffset, long size)
    {
        if (size > Array.MaxLength)
            throw new InvalidDataException($"Entry of {size} bytes in '{PackPath}' is too large.");

        using var zlib = OpenEntryData(dataOffset);
        return InflateBuffer.Read(
            zlib,
            (int)size,
            () => OpenEntryData(dataOffset),
            $"Entry data at {dataOffset} in '{PackPath}'"
        );
    }

    private ZLibStream OpenEntryData(long dataOffset) =>
        new(new PositionedReadStream(_handle, dataOffset, _dataEnd), CompressionMode.Decompress);

    // Inflates an entry from a run already read into memory; start and length bound its compressed data.
    internal byte[] Inflate(byte[] source, int start, int length, long dataOffset, long size)
    {
        if (size > Array.MaxLength)
            throw new InvalidDataException($"Entry of {size} bytes in '{PackPath}' is too large.");

        using var zlib = OpenBuffered(source, start, length);
        return InflateBuffer.Read(
            zlib,
            (int)size,
            () => OpenBuffered(source, start, length),
            $"Entry data at {dataOffset} in '{PackPath}'"
        );
    }

    private static ZLibStream OpenBuffered(byte[] source, int start, int length) =>
        new(new MemoryStream(source, start, length, writable: false), CompressionMode.Decompress);

    // One positional read over a run of neighbouring entries.
    internal void ReadExactlyAt(long offset, Span<byte> buffer)
    {
        if (offset < HeaderLength || buffer.Length > _dataEnd - offset)
            throw new InvalidDataException($"Pack range {offset}+{buffer.Length} is outside '{PackPath}'.");
        var done = 0;
        while (done < buffer.Length)
        {
            var read = RandomAccess.Read(_handle, buffer[done..], offset + done);
            if (read == 0)
                throw new InvalidDataException($"Pack '{PackPath}' is truncated.");
            done += read;
        }
    }

    public void Dispose() => _handle.Dispose();

    private static void Validate(SafeFileHandle handle, long length, PackIndex index, string packPath)
    {
        Span<byte> header = stackalloc byte[HeaderLength];
        if (length < HeaderLength + ObjectId.Length || RandomAccess.Read(handle, header, 0) != HeaderLength)
            throw new InvalidDataException($"'{packPath}' is too short to be a pack.");
        if (!header[..4].SequenceEqual(Signature))
            throw new InvalidDataException($"'{packPath}' is not a pack file.");

        var version = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
        if (version is not (2 or 3))
            throw new InvalidDataException($"Pack '{packPath}' has unsupported version {version}.");
        var count = BinaryPrimitives.ReadUInt32BigEndian(header[8..]);
        if (count != (uint)index.Count)
            throw new InvalidDataException($"Pack '{packPath}' holds {count} objects but its index lists {index.Count}.");

        Span<byte> trailer = stackalloc byte[ObjectId.Length];
        if (RandomAccess.Read(handle, trailer, length - ObjectId.Length) != ObjectId.Length)
            throw new InvalidDataException($"Pack '{packPath}' is truncated.");
        if (!trailer.SequenceEqual(index.PackChecksum))
            throw new InvalidDataException($"Pack '{packPath}' does not match its index.");
    }

    // Reads through the handle at explicit offsets, so concurrent entries never share a file position.
    private sealed class PositionedReadStream(SafeFileHandle handle, long position, long end) : Stream
    {
        private long _position = position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var remaining = end - _position;
            if (remaining <= 0)
                return 0;
            if (buffer.Length > remaining)
                buffer = buffer[..(int)remaining];
            var read = RandomAccess.Read(handle, buffer, _position);
            _position += read;
            return read;
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
