using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs;

internal static class DecodeLimitsExtensions
{
    internal static ContainerLimits ToContainerLimits(this DecodeLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return new ContainerLimits(
            limits.MaxNestingDepth,
            limits.MaxFrames,
            limits.MaxDecompressedBytes,
            limits.MaxDecompressedBytes
        );
    }
}
