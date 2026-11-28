using System.Buffers;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs;

// Every buffer a codec or a shared sink takes goes through here, so a test can prove a refusal allocated nothing.
internal static class CodecBuffers
{
    [ThreadStatic]
    private static Action<int>? t_acquiredForTests;

    // An int-typed view of AllocationHook.Requested: requests past int.MaxValue bytes reach it clamped.
    internal static Action<int>? AcquiredForTests
    {
        get => t_acquiredForTests;
        set
        {
            t_acquiredForTests = value;
            AllocationHook.Requested = value is null ? null : bytes => value((int)Math.Min(bytes, int.MaxValue));
        }
    }

    public static byte[] Rent(int length)
    {
        AllocationHook.Report(length);
        return ArrayPool<byte>.Shared.Rent(length);
    }

    public static void Return(byte[] buffer) => ArrayPool<byte>.Shared.Return(buffer);

    public static byte[] Allocate(int length)
    {
        AllocationHook.Report(length);
        return GC.AllocateUninitializedArray<byte>(length);
    }
}
