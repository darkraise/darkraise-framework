namespace Darkraise.IO;

/// <summary>
/// A read-only run of bytes readable at any offset. <see cref="ReadAt"/> is safe to call from several threads at once.
/// </summary>
public interface IByteSource : IDisposable
{
    /// <summary>The number of bytes in the source.</summary>
    long Length { get; }

    /// <summary>
    /// Reads bytes starting at <paramref name="offset"/> into <paramref name="destination"/>. Returns fewer bytes than
    /// the destination holds only at the end of the source, and 0 at or past it.
    /// </summary>
    /// <param name="offset">The offset of the first byte to read.</param>
    /// <param name="destination">Receives the bytes read.</param>
    /// <returns>The number of bytes read.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="offset"/> is negative.</exception>
    /// <exception cref="ObjectDisposedException">The source has been disposed.</exception>
    int ReadAt(long offset, Span<byte> destination);
}
