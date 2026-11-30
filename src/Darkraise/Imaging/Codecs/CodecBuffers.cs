using System.Buffers;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs;

// Every buffer a codec or a shared sink takes goes through here, so a test can prove a refusal allocated nothing.
internal static class CodecBuffers
{
    [ThreadStatic]
    private static Action<int>? t_acquiredForTests;

    [ThreadStatic]
    private static Action<long>? t_installed;

    // An int-typed view of AllocationHook.Requested: requests past int.MaxValue bytes reach it clamped. It owns the
    // hook only while the hook is the one it installed, so clearing it leaves a hook set directly in place.
    internal static Action<int>? AcquiredForTests
    {
        get => AllocationHook.Requested is { } hook && hook == t_installed ? t_acquiredForTests : null;
        set
        {
            bool owned = AllocationHook.Requested is { } hook && hook == t_installed;
            t_acquiredForTests = value;
            t_installed = value is null ? null : bytes => value((int)Math.Min(bytes, int.MaxValue));
            if (value is not null || owned)
            {
                AllocationHook.Requested = t_installed;
            }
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
