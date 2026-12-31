using Darkraise.Imaging;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.IO;

/// <summary>Creates <see cref="IByteSource"/> adapters over memory, files and streams.</summary>
public static class ByteSource
{
    /// <summary>A source over <paramref name="memory"/>; disposing it does not touch the memory.</summary>
    /// <param name="memory">The bytes.</param>
    public static IByteSource FromMemory(ReadOnlyMemory<byte> memory) => new MemorySource(memory);

    /// <summary>
    /// A source over the file at <paramref name="path"/>, opened for shared reading until disposed. The file may be replaced or
    /// deleted meanwhile; the source goes on with what was in it.
    /// </summary>
    /// <param name="path">The file path.</param>
    public static IByteSource FromFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return new FileSource(path);
    }

    /// <summary>
    /// A source over <paramref name="stream"/>. A seekable stream is read in place, with offset 0 at the position it
    /// had when wrapped; a non-seekable one is copied into memory, up to <paramref name="maxBufferedBytes"/>.
    /// Disposing the source never disposes the stream.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="maxBufferedBytes">The most bytes a non-seekable stream may buffer.</param>
    /// <exception cref="ImageLimitExceededException">A non-seekable stream holds more than the cap.</exception>
    public static IByteSource FromStream(Stream stream, long maxBufferedBytes)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBufferedBytes);
        return stream.CanSeek ? new SeekableStreamSource(stream) : new MemorySource(CopyToMemory(stream, maxBufferedBytes));
    }

    private static ReadOnlyMemory<byte> CopyToMemory(Stream stream, long maxBufferedBytes)
    {
        int limit = (int)Math.Min(maxBufferedBytes, Array.MaxLength);
        byte[] buffer = new byte[Math.Min(limit, 81920)];
        int total = 0;
        while (true)
        {
            if (total == buffer.Length)
            {
                if (buffer.Length == limit)
                {
                    if (stream.ReadByte() >= 0)
                    {
                        throw new ImageLimitExceededException($"The stream holds more than {limit} bytes.");
                    }

                    break;
                }

                Array.Resize(ref buffer, (int)Math.Min((long)buffer.Length * 2, limit));
            }

            int read = stream.Read(buffer.AsSpan(total));
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return buffer.AsMemory(0, total);
    }

    private static int CheckRead(long offset, long length, int requested)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        return offset >= length ? 0 : (int)Math.Min(requested, length - offset);
    }

    private sealed class MemorySource(ReadOnlyMemory<byte> memory) : IByteSource
    {
        private volatile bool _disposed;

        public long Length => memory.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            int count = CheckRead(offset, memory.Length, destination.Length);
            memory.Span.Slice((int)Math.Min(offset, memory.Length), count).CopyTo(destination);
            return count;
        }

        public void Dispose() => _disposed = true;
    }

    private sealed class FileSource : IByteSource
    {
        private readonly SafeFileHandle _handle;
        private volatile bool _disposed;

        public FileSource(string path)
        {
            _handle = File.OpenHandle(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                FileOptions.RandomAccess
            );
            try
            {
                Length = RandomAccess.GetLength(_handle);
            }
            catch
            {
                _handle.Dispose();
                throw;
            }
        }

        public long Length { get; }

        public int ReadAt(long offset, Span<byte> destination)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            int count = CheckRead(offset, Length, destination.Length);
            int total = 0;
            while (total < count)
            {
                int read = RandomAccess.Read(_handle, destination[total..count], offset + total);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            return total;
        }

        public void Dispose()
        {
            _disposed = true;
            _handle.Dispose();
        }
    }

    private sealed class SeekableStreamSource : IByteSource
    {
        private readonly Stream _stream;
        private readonly long _base;
        private readonly Lock _lock = new();
        private volatile bool _disposed;

        public SeekableStreamSource(Stream stream)
        {
            _stream = stream;
            _base = stream.Position;
            Length = Math.Max(0, stream.Length - _base);
        }

        public long Length { get; }

        public int ReadAt(long offset, Span<byte> destination)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            int count = CheckRead(offset, Length, destination.Length);
            if (count == 0)
                return 0;
            int total = 0;
            lock (_lock)
            {
                _stream.Position = _base + offset;
                while (total < count)
                {
                    int read = _stream.Read(destination[total..count]);
                    if (read == 0)
                    {
                        break;
                    }

                    total += read;
                }
            }

            return total;
        }

        public void Dispose() => _disposed = true;
    }
}
