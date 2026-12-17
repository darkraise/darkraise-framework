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
        return length > LargestShared ? RentLarge(length) : ArrayPool<byte>.Shared.Rent(length);
    }

    public static void Return(byte[] buffer)
    {
        if (buffer.Length > LargestShared)
            ReturnLarge(buffer);
        else
            ArrayPool<byte>.Shared.Return(buffer);
    }

    // The shared pool keeps up to eight arrays of each size for every core, and one more for every thread. For whole
    // pictures that is hundreds of megabytes a program that decodes many of them (thumbnails) holds long after it is
    // done. These are kept in one place instead, the last ones returned, up to a limit in bytes.
    private const int LargestShared = 512 * 1024;

    internal const long LargeLimitBytes = 64L * 1024 * 1024;

    private static readonly Lock s_largeGate = new();
    private static readonly List<byte[]> s_large = [];
    private static long s_largeBytes;

    internal static long LargeBytesForTest => Interlocked.Read(ref s_largeBytes);

    private static byte[] RentLarge(int length)
    {
        lock (s_largeGate)
        {
            for (int i = s_large.Count - 1; i >= 0; i--)
            {
                // One more than twice as long would keep much more alive than is used.
                byte[] kept = s_large[i];
                if (kept.Length < length || kept.Length / 2 > length)
                    continue;
                s_large.RemoveAt(i);
                s_largeBytes -= kept.Length;
                return kept;
            }
        }

        return GC.AllocateUninitializedArray<byte>(length);
    }

    private static void ReturnLarge(byte[] buffer)
    {
        if (buffer.Length > LargeLimitBytes / 2)
            return;
        lock (s_largeGate)
        {
            s_large.Add(buffer);
            s_largeBytes += buffer.Length;
            int old = 0;
            while (s_largeBytes > LargeLimitBytes)
                s_largeBytes -= s_large[old++].Length;
            s_large.RemoveRange(0, old);
        }
    }

    public static byte[] Allocate(int length)
    {
        AllocationHook.Report(length);
        return GC.AllocateUninitializedArray<byte>(length);
    }
}
