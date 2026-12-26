using Darkraise.IO;

namespace Darkraise.Tests.Imaging.Formats.Raw.LibRaw;

// Cancels in the first large read, which is one of samples, and counts the reads that follow it.
internal sealed class CancellingSource(IByteSource inner, CancellationTokenSource cancellation) : IByteSource
{
    private const int Large = 4096;

    public int ReadsAfter { get; private set; }

    public long Length => inner.Length;

    public int ReadAt(long offset, Span<byte> destination)
    {
        if (cancellation.IsCancellationRequested)
            ReadsAfter++;
        else if (destination.Length >= Large)
            cancellation.Cancel();
        return inner.ReadAt(offset, destination);
    }

    public void Dispose() => inner.Dispose();
}
