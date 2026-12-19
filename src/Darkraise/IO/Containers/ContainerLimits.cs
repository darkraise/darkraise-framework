using System.Runtime.CompilerServices;
using Darkraise.Imaging;

namespace Darkraise.IO.Containers;

// MaxItemBytes caps one HEIF item's data and each property payload HeifMeta keeps; MaxInputBytes caps the item data
// one HeifMeta reads in all, an extent counted each time it is read.
internal readonly record struct ContainerLimits(
    int MaxNestingDepth,
    int MaxChainLength,
    long MaxValueBytes,
    long MaxTotalBytes,
    int MaxEntries = 65_535,
    long MaxItemBytes = long.MaxValue,
    long MaxInputBytes = long.MaxValue
);

// One reader's running allocation total. A request is refused before anything is reported or allocated, so a
// declared count that would pass a cap never reaches the allocator.
internal sealed class AllocationBudget(ContainerLimits limits)
{
    private long _allocated;

    public T[] Allocate<T>(long count, string structure, long offset)
        where T : unmanaged
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count > Array.MaxLength)
        {
            throw new ImageLimitExceededException(
                $"{structure} at {offset} declares {count} values, over the Array.MaxLength cap of {Array.MaxLength}"
            );
        }

        long bytes = checked(count * Unsafe.SizeOf<T>());
        if (bytes > limits.MaxValueBytes)
        {
            throw new ImageLimitExceededException(
                $"{structure} at {offset} needs {bytes} bytes, over the MaxValueBytes cap of {limits.MaxValueBytes}"
            );
        }

        if (bytes > limits.MaxTotalBytes - _allocated)
        {
            throw new ImageLimitExceededException(
                $"{structure} at {offset} needs {bytes} bytes with {_allocated} already allocated, over the MaxTotalBytes cap of {limits.MaxTotalBytes}"
            );
        }

        T[] values = AllocationHook.Allocate<T>(count);
        _allocated += bytes;
        return values;
    }
}
