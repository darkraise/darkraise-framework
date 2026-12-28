using Darkraise.Imaging;

namespace Darkraise.Video;

/// <summary>The sizes a video decoder refuses with <see cref="ImageLimitExceededException"/> before allocating for them.</summary>
public sealed record VideoLimits
{
    /// <summary>The limits a decode uses when given none.</summary>
    public static VideoLimits Default { get; } = new();

    /// <summary>The most pixels of a picture.</summary>
    public long MaxPixels { get; init; } = 8192L * 4352;

    /// <summary>The largest compressed packet, in bytes.</summary>
    public int MaxPacketBytes { get; init; } = 67_108_864;

    internal void Check(int width, int height)
    {
        if ((long)width * height > MaxPixels)
            throw new ImageLimitExceededException($"A picture has {width} x {height} pixels, and the limit is {MaxPixels}.");
    }
}
