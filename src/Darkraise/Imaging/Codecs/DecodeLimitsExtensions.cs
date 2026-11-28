using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs;

internal static class DecodeLimitsExtensions
{
    // MaxEntries keeps ContainerLimits' default of 65,535, which also caps the chunks a RiffReader yields: an animated
    // WebP of more than about 30,000 frames needs a higher cap, as WebPContainer's own limits give it.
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
