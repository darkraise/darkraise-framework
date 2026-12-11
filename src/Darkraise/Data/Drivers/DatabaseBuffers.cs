using System.Buffers;

namespace Darkraise.Data.Drivers;

// Every buffer a driver sizes from server input comes from here, so a test or fuzz target can see each request
// before it is granted.
internal static class DatabaseBuffers
{
    [ThreadStatic]
    internal static Action<long>? RequestedForTests;

    public static byte[] Rent(int length)
    {
        RequestedForTests?.Invoke(length);
        return ArrayPool<byte>.Shared.Rent(length);
    }

    public static void Return(byte[] buffer) => ArrayPool<byte>.Shared.Return(buffer);
}
