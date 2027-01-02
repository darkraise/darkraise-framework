using Darkraise.IO;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Web;

/// <summary>
/// A file of a page on the disk (<see cref="PageDisk"/>): written once, then read at any offset by any thread. It is gone when the
/// last of its users has disposed it; who makes it is the first.
/// </summary>
internal sealed class DiskFile(FileStream stream, PageDisk disk, bool isFrame) : IByteSource
{
    private readonly SafeFileHandle _handle = stream.SafeFileHandle;
    private int _users = 1;

    public long Length { get; private set; }

    /// <summary>Takes more bytes at the end; false, and none of them, when the page may hold no more or the disk does not take them.</summary>
    public bool TryWrite(ReadOnlySpan<byte> bytes)
    {
        if (!disk.TryHold(bytes.Length, isFrame))
            return false;
        try
        {
            RandomAccess.Write(_handle, bytes, Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            disk.Release(bytes.Length, isFrame);
            return false;
        }
        Length += bytes.Length;
        return true;
    }

    /// <exception cref="DiskFileException">The disk does not give what was written.</exception>
    public int ReadAt(long offset, Span<byte> destination)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        int count = (int)Math.Clamp(Length - offset, 0, destination.Length);
        try
        {
            for (int done = 0; done < count; )
            {
                int read = RandomAccess.Read(_handle, destination[done..count], offset + done);
                if (read == 0)
                    throw new DiskFileException(null);
                done += read;
            }
        }
        catch (Exception e) when (e is IOException and not DiskFileException or UnauthorizedAccessException)
        {
            throw new DiskFileException(e);
        }
        return count;
    }

    /// <summary>Adds a user, while there is one.</summary>
    public DiskFile Use()
    {
        Interlocked.Increment(ref _users);
        return this;
    }

    /// <summary>One user less.</summary>
    public void Dispose()
    {
        if (Interlocked.Decrement(ref _users) != 0)
            return;
        stream.Dispose();
        disk.Release(Length, isFrame);
    }
}

/// <summary>A file that was put on the disk could not be read from there.</summary>
internal sealed class DiskFileException(Exception? innerException)
    : IOException("The file could not be read back from the disk.", innerException);
