using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.JpegXl.Frames;

// D10's running total of one decode's input-sized allocations, charged against DecodeLimits.MaxDecompressedBytes before
// each buffer is requested.
internal sealed class JxlDecodeBudget(DecodeLimits limits)
{
    private long _charged;

    public DecodeLimits Limits { get; } = limits ?? throw new ArgumentNullException(nameof(limits));

    public long Charged => _charged;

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
        Release((long)buffer.Length * System.Runtime.CompilerServices.Unsafe.SizeOf<T>());
    }

    public void Release(long bytes) => _charged -= Math.Clamp(bytes, 0, _charged);

    // Replaces the running total with what the decode still holds, counted by the caller: at a frame's end, so what
    // the frame charged and did not give back one by one does not pile up across an animation's frames.
    public void Settle(long bytes) => _charged = Math.Max(0, bytes);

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
