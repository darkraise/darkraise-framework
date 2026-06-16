using System;
using System.IO;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Pkg;

/// <summary>
/// Random-access byte source backing a <see cref="PkgArchive"/>. Lets the reader walk the
/// directory tree and extract entries by reading only the regions it needs, so a large PKG
/// never has to be resident in managed memory all at once.
/// </summary>
internal interface IPkgByteSource : IDisposable
{
    long Length { get; }

    /// <summary>Fills <paramref name="dest"/> with bytes starting at absolute <paramref name="offset"/>.</summary>
    void Read(long offset, Span<byte> dest);

    /// <summary>
    /// The whole archive as a single array, or null when the source is not array-backed. Only the
    /// in-memory (built/packed) source can satisfy this; file-backed archives return null so callers
    /// fall back to streaming reads.
    /// </summary>
    byte[]? TryGetArray();
}

/// <summary>
/// In-memory source over a byte array. Used for archives produced by <see cref="PkgBuilder"/> and
/// for the <see cref="ReadOnlySpan{T}"/> read overloads (round-trip tests, synthetic archives).
/// </summary>
internal sealed class ArrayPkgByteSource : IPkgByteSource
{
    private readonly byte[] _data;

    public ArrayPkgByteSource(byte[] data) => _data = data;

    public long Length => _data.Length;

    public void Read(long offset, Span<byte> dest) => _data.AsSpan(checked((int)offset), dest.Length).CopyTo(dest);

    public byte[]? TryGetArray() => _data;

    public void Dispose() { }
}

/// <summary>
/// File-backed source using positioned reads (<see cref="RandomAccess"/>) over a read-only handle.
/// Keeps only the open handle resident; the OS file cache supplies the bytes touched during a walk
/// or extraction, so the working set tracks what the user actually views rather than the file size.
/// </summary>
internal sealed class FileHandlePkgByteSource : IPkgByteSource
{
    private readonly SafeFileHandle _handle;
    private readonly long _length;

    public FileHandlePkgByteSource(string path)
    {
        _handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
        _length = RandomAccess.GetLength(_handle);
    }

    public long Length => _length;

    public void Read(long offset, Span<byte> dest)
    {
        int total = 0;
        while (total < dest.Length)
        {
            int n = RandomAccess.Read(_handle, dest.Slice(total), offset + total);
            if (n == 0)
            {
                throw new EndOfStreamException($"PKG source ended {dest.Length - total} bytes early at offset {offset + total}.");
            }
            total += n;
        }
    }

    public byte[]? TryGetArray() => null;

    public void Dispose() => _handle.Dispose();
}
