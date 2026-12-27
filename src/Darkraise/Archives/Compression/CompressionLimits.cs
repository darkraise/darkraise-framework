using Darkraise.Imaging;

namespace Darkraise.Archives.Compression;

internal static class CompressionLimits
{
    internal static long Window(long size, long max) =>
        size <= max
            ? size
            : throw new ImageLimitExceededException(
                $"A decoder needs {size} bytes of memory for its dictionary, and {max} are allowed."
            );
}
