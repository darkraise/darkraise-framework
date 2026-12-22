using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Woff;

// The order of the blocks in a WOFF or WOFF2 file: each starts at the first multiple of four after the one before it, and
// nothing else lies between them, which the formats have every reader check.
internal static class WoffLayout
{
    public static long Padded(long length) => (length + 3) & ~3L;

    // Where the block ends.
    public static long Follow(long end, uint offset, uint length, string name)
    {
        if (offset != Padded(end))
        {
            throw new MalformedFileException($"The packed font's {name} lies at {offset}; the block before it ends at {end}.");
        }

        return (long)offset + length;
    }

    public static void CheckLastBlocks(
        long fileLength,
        long end,
        (uint Offset, uint Length) metadata,
        (uint Offset, uint Length) privateData
    )
    {
        if (metadata != default)
        {
            end = Follow(end, metadata.Offset, metadata.Length, "metadata");
        }

        if (privateData != default)
        {
            end = Follow(end, privateData.Offset, privateData.Length, "private data");
        }

        if (fileLength != end && fileLength != Padded(end))
        {
            throw new MalformedFileException($"The packed font has {fileLength} bytes; its blocks end at {end}.");
        }
    }
}
