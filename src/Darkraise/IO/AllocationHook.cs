using System.Runtime.CompilerServices;

namespace Darkraise.IO;

// Every buffer a parser sizes from its input is requested through here first, so a test or the fuzz oracle sees the
// request before the allocation can fail.
internal static class AllocationHook
{
    [ThreadStatic]
    internal static Action<long>? Requested;

    internal static T[] Allocate<T>(long count)
        where T : unmanaged
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Array.MaxLength);
        Report(count * Unsafe.SizeOf<T>());
        return new T[(int)count];
    }

    internal static void Report(long bytes) => Requested?.Invoke(bytes);
}
