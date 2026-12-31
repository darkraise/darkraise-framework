using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The memory one decode holds, charged before each allocation the input sizes and released when the array is let go.
// Not thread-safe: one decode owns it.
internal sealed class Jpeg2000Budget(DecodeLimits limits)
{
    // What the records of one code-block, and of one precinct with its two tag trees, are charged besides the arrays
    // they refer to.
    internal const int BlockBytes = 64;
    internal const int PrecinctBytes = 96;

    internal long Held { get; private set; }

    // bytes: what the caller is about to allocate. Throws ImageLimitExceededException when that and what is held pass
    // DecodeLimits.MaxDecompressedBytes.
    internal void Charge(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (bytes > limits.MaxDecompressedBytes - Held)
            throw new ImageLimitExceededException(
                $"The JPEG 2000 image needs more than the limit of {limits.MaxDecompressedBytes} bytes of memory."
            );
        AllocationHook.Report(bytes);
        Held += bytes;
    }

    internal void Release(long bytes) => Held -= bytes;
}
