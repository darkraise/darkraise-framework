using System.Numerics;

namespace Darkraise.Imaging.Codecs;

internal static class RentedLength
{
    // ArrayPool<T>.Shared hands out arrays of 16 << k elements up to 2^30 and allocates exactly above that, so this is the
    // length CodecBuffers.Rent(length) holds, which is what a budget must count.
    private const long LargestPooled = 1L << 30;

    public static long Of(long length) =>
        length <= 0 ? 0
        : length <= 16 ? 16
        : length <= LargestPooled ? (long)BitOperations.RoundUpToPowerOf2((ulong)length)
        : length;
}
