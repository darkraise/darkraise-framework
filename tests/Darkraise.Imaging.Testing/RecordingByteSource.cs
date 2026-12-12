using Darkraise.IO;

namespace Darkraise.Imaging.Testing;

// The read-offset seam: wraps a source and records the offset and the count requested by every read, in call order.
public sealed class RecordingByteSource(IByteSource inner) : IByteSource
{
    private readonly IByteSource _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    private readonly List<(long Offset, int Count)> _reads = [];

    public IReadOnlyList<(long Offset, int Count)> Reads
    {
        get
        {
            lock (_reads)
                return [.. _reads];
        }
    }

    public long Length => _inner.Length;

    public int ReadAt(long offset, Span<byte> destination)
    {
        lock (_reads)
            _reads.Add((offset, destination.Length));
        return _inner.ReadAt(offset, destination);
    }

    public void Dispose() => _inner.Dispose();
}
