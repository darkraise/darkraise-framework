using System.Buffers;

namespace Darkraise.Imaging.Codecs;

// Every buffer a codec or a shared sink takes goes through here, so a test can prove a refusal allocated nothing.
internal static class CodecBuffers
{
    [ThreadStatic]
    internal static Action<int>? AcquiredForTests;

    public static byte[] Rent(int length)
    {
        AcquiredForTests?.Invoke(length);
        return ArrayPool<byte>.Shared.Rent(length);
    }

    public static void Return(byte[] buffer) => ArrayPool<byte>.Shared.Return(buffer);

    public static byte[] Allocate(int length)
    {
        AcquiredForTests?.Invoke(length);
        return GC.AllocateUninitializedArray<byte>(length);
    }
}
