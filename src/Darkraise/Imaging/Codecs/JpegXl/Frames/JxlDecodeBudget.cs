using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.JpegXl.Frames;

// D10's running total of one decode's input-sized allocations, charged against DecodeLimits.MaxDecompressedBytes before
// each buffer is requested.
internal sealed class JxlDecodeBudget(DecodeLimits limits)
{
    private long _charged;

    public DecodeLimits Limits { get; } = limits ?? throw new ArgumentNullException(nameof(limits));

    public void Charge(long bytes, string what)
    {
        if (bytes < 0 || bytes > Limits.MaxDecompressedBytes - _charged)
        {
            throw new ImageLimitExceededException(
                $"The JPEG XL {what} needs {bytes} bytes beyond the {_charged} already charged; the limit is {Limits.MaxDecompressedBytes}."
            );
        }

        _charged += bytes;
    }

    // Gives back what a buffer the decode no longer holds was charged, so the total follows the live buffers, as the
    // transforms replace channels.
    public void Release<T>(T[] buffer)
        where T : unmanaged
    {
        long bytes = (long)buffer.Length * System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
        _charged -= Math.Min(bytes, _charged);
    }

    // A zeroed array of count elements, charged first.
    public T[] Allocate<T>(long count, string what)
        where T : unmanaged
    {
        if (count > Array.MaxLength)
        {
            throw new ImageLimitExceededException($"The JPEG XL {what} needs {count} elements.");
        }

        Charge(count * System.Runtime.CompilerServices.Unsafe.SizeOf<T>(), what);
        return AllocationHook.Allocate<T>(count);
    }
}
