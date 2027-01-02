using System.Buffers;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Audio.Metadata;

/// <summary>A file whose tags are read, with what they have cost so far.</summary>
internal sealed class TagSource(IByteSource source, AudioTagOptions options)
{
    private long _bytes = options.MaxTagBytes;
    private long _items = options.MaxItems;

    internal IByteSource Bytes => source;

    internal long Length => source.Length;

    /// <summary>The bytes that may be read into memory.</summary>
    internal long MostBytes => options.MaxTagBytes;

    /// <summary>What is left of the bytes that may be read into memory.</summary>
    internal long BytesLeft => _bytes;

    /// <summary>Reads a part of the file that is there and that the limits allow.</summary>
    internal byte[] Read(long offset, long length)
    {
        if (offset < 0 || length < 0 || offset > source.Length - length)
            throw new MalformedFileException("The file ends within its tags.");
        CountBytes(length);
        var bytes = new byte[length];
        if (source.ReadAt(offset, bytes) < bytes.Length)
            throw new MalformedFileException("The file ends within its tags.");
        return bytes;
    }

    /// <summary>Reads a few bytes that need no counting; fewer at the end of the file.</summary>
    internal ReadOnlySpan<byte> Peek(long offset, Span<byte> buffer) =>
        offset < 0 || offset >= source.Length ? [] : buffer[..source.ReadAt(offset, buffer)];

    internal void CountBytes(long count)
    {
        if ((_bytes -= count) < 0)
            throw new AudioLimitExceededException($"The tags have more than {options.MaxTagBytes} bytes, the MaxTagBytes limit.");
    }

    internal void CountItem()
    {
        if (--_items < 0)
            throw new AudioLimitExceededException($"The tags have more than {options.MaxItems} parts, the MaxItems limit.");
    }

    /// <summary>Copies a part of the file as it is.</summary>
    internal void Copy(long offset, long length, Stream destination)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(1 << 16);
        try
        {
            while (length > 0)
            {
                int read = source.ReadAt(offset, buffer.AsSpan(0, (int)Math.Min(buffer.Length, length)));
                if (read == 0)
                    throw new MalformedFileException("The file ends before its data does.");
                destination.Write(buffer, 0, read);
                offset += read;
                length -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
