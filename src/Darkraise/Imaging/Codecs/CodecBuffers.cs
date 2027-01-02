using System.Buffers;
using System.Runtime.CompilerServices;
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
        return length > LargestShared ? Large<byte>.Rent(length) : ArrayPool<byte>.Shared.Rent(length);
    }

    public static void Return(byte[] buffer)
    {
        if (buffer.Length > LargestShared)
            Large<byte>.Return(buffer, LargeLimitBytes);
        else
            ArrayPool<byte>.Shared.Return(buffer);
    }

    public static uint[] RentPixels(int count)
    {
        AllocationHook.Report((long)count * sizeof(uint));
        return count > LargestShared / sizeof(uint) ? Large<uint>.Rent(count) : ArrayPool<uint>.Shared.Rent(count);
    }

    public static void ReturnPixels(uint[] pixels)
    {
        if (pixels.Length > LargestShared / sizeof(uint))
            Large<uint>.Return(pixels, LargePixelsLimitBytes);
        else
            ArrayPool<uint>.Shared.Return(pixels);
    }

    // The shared pool keeps up to eight arrays of each size for every core, and one more for every thread. For whole
    // pictures that is hundreds of megabytes a program that decodes many of them (thumbnails) holds long after it is
    // done. These are kept in one place instead, the last ones returned, up to a limit in bytes.
    private const int LargestShared = 512 * 1024;

    internal const long LargeLimitBytes = 64L * 1024 * 1024;

    private const long LargePixelsLimitBytes = LargeLimitBytes / 2;

    internal static long LargeBytesForTest => Large<byte>.KeptBytes;

    private static class Large<T>
        where T : unmanaged
    {
        private static readonly Lock s_gate = new();
        private static readonly List<T[]> s_kept = [];
        private static long s_keptBytes;

        internal static long KeptBytes => Interlocked.Read(ref s_keptBytes);

        internal static T[] Rent(int length)
        {
            lock (s_gate)
            {
                for (int i = s_kept.Count - 1; i >= 0; i--)
                {
                    // One more than twice as long would keep much more alive than is used.
                    T[] kept = s_kept[i];
                    if (kept.Length < length || kept.Length / 2 > length)
                        continue;
                    s_kept.RemoveAt(i);
                    s_keptBytes -= Bytes(kept);
                    return kept;
                }
            }

            return GC.AllocateUninitializedArray<T>(length);
        }

        internal static void Return(T[] buffer, long limitBytes)
        {
            if (Bytes(buffer) > limitBytes / 2)
                return;
            lock (s_gate)
            {
                s_kept.Add(buffer);
                s_keptBytes += Bytes(buffer);
                int old = 0;
                while (s_keptBytes > limitBytes)
                    s_keptBytes -= Bytes(s_kept[old++]);
                s_kept.RemoveRange(0, old);
            }
        }

        private static long Bytes(T[] buffer) => (long)buffer.Length * Unsafe.SizeOf<T>();
    }

    public static byte[] Allocate(int length)
    {
        AllocationHook.Report(length);
        return GC.AllocateUninitializedArray<byte>(length);
    }
}
