using Darkraise.Imaging;

namespace Darkraise.Video;

/// <summary>The sizes a video decoder refuses with <see cref="ImageLimitExceededException"/> before allocating for them.</summary>
public sealed record VideoLimits
{
    /// <summary>The limits a decode uses when given none.</summary>
    public static VideoLimits Default { get; } = new();

    /// <summary>
    /// The most pixels of a picture. A decoder of VP9 may hold ten pictures at once, one of AV1 about
    /// fifteen, one of H.264 ten of the default size and some thirty small ones, and one of HEVC six of the default size and sixteen
    /// small ones. Each has two bytes a sample.
    /// </summary>
    public long MaxPixels { get; init; } = 8192L * 4352;

    /// <summary>The largest compressed packet, in bytes.</summary>
    public int MaxPacketBytes { get; init; } = 67_108_864;

    internal void Check(int width, int height)
    {
        if ((long)width * height > MaxPixels)
            throw new ImageLimitExceededException($"A picture has {width} x {height} pixels, and the limit is {MaxPixels}.");
        // Decoders round the size up to squares of 64, and make each plane as one array.
        if ((width + 63L & ~63L) * (height + 63L & ~63L) > Array.MaxLength - 64)
            throw new ImageLimitExceededException($"A picture has {width} x {height} pixels, which is too many.");
    }
}
