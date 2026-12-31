using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Media;

/// <summary>The bytes of a file that is read within limits.</summary>
internal sealed class MediaSource(IByteSource source, MediaLimits limits)
{
    private const int WindowBytes = 1 << 16;

    private readonly byte[] _window = new byte[WindowBytes];
    private long _windowStart;
    private int _windowLength;
    private long _indexBytes;

    internal IByteSource Bytes => source;

    internal long Length => source.Length;

    internal MediaLimits Limits => limits;

    /// <summary>Counts bytes that stay in memory as long as the reader does.</summary>
    internal void Charge(long bytes)
    {
        _indexBytes += bytes;
        if (_indexBytes > limits.MaxIndexBytes)
            throw new ImageLimitExceededException($"The tables of the media file take more than {limits.MaxIndexBytes} bytes.");
    }

    /// <summary>Reads a part that is kept.</summary>
    internal byte[] ReadKept(long offset, long length, string what)
    {
        Check(offset, length, what);
        Charge(length);
        return ReadAll(offset, length);
    }

    /// <summary>Reads a packet, or a part of one.</summary>
    internal byte[] ReadPacket(long offset, long length)
    {
        if (length > limits.MaxPacketBytes)
            throw new ImageLimitExceededException($"A packet of the media file has more than {limits.MaxPacketBytes} bytes.");
        Check(offset, length, "a packet");
        return ReadAll(offset, length);
    }

    /// <summary>Reads a packet, or a part of one, that is near what was read before.</summary>
    internal byte[] ReadPacketNear(long offset, long length)
    {
        if (length > WindowBytes)
            return ReadPacket(offset, length);
        if (length > limits.MaxPacketBytes)
            throw new ImageLimitExceededException($"A packet of the media file has more than {limits.MaxPacketBytes} bytes.");
        Check(offset, length, "a packet");
        var data = new byte[length];
        if (ReadNear(offset, data) != data.Length)
            throw new MalformedFileException("The media file ended while it was read.");
        return data;
    }

    /// <summary>Reads a few bytes that are near what was read before, as many as there are up to the end of the file.</summary>
    internal int ReadNear(long offset, Span<byte> data)
    {
        if (offset < 0 || offset >= source.Length)
            return 0;
        int wanted = (int)Math.Min(data.Length, source.Length - offset);
        if (offset < _windowStart || offset + wanted > _windowStart + _windowLength)
        {
            // Whoever goes backward goes on so.
            _windowStart = offset < _windowStart ? Math.Max(offset + wanted - WindowBytes, 0) : offset;
            _windowLength = 0;
            _windowLength = source.ReadAt(_windowStart, _window);
        }

        wanted = Math.Clamp(_windowLength - (int)(offset - _windowStart), 0, wanted);
        _window.AsSpan((int)(offset - _windowStart), wanted).CopyTo(data);
        return wanted;
    }

    private void Check(long offset, long length, string what)
    {
        if (offset < 0 || length < 0 || offset > source.Length - length)
            throw new MalformedFileException($"The media file is damaged: {what} is not whole.");
    }

    private byte[] ReadAll(long offset, long length)
    {
        byte[] data = AllocationHook.Allocate<byte>(length);
        if (source.ReadAt(offset, data) != data.Length)
            throw new MalformedFileException("The media file ended while it was read.");
        return data;
    }
}
