using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Kernels;

internal struct InvertKernel : IPixelRowKernel<NoArgs>
{
    public static bool HasV128 => true;
    public static bool HasV256 => true;

    public static void ProcessRow(ReadOnlySpan<byte> src, Span<byte> dst, in NoArgs args)
    {
        for (int i = 0; i < src.Length; i++)
            dst[i] = (byte)(255 - src[i]);
    }

    public static void ProcessRowV128(ReadOnlySpan<byte> src, Span<byte> dst, in NoArgs args)
    {
        ref byte s = ref MemoryMarshal.GetReference(src);
        ref byte d = ref MemoryMarshal.GetReference(dst);
        int i = 0;
        for (; i + Vector128<byte>.Count <= src.Length; i += Vector128<byte>.Count)
            (~Vector128.LoadUnsafe(ref s, (nuint)i)).StoreUnsafe(ref d, (nuint)i);
        for (; i < src.Length; i++)
            dst[i] = (byte)(255 - src[i]); // 255-x == ~x for bytes
    }

    public static void ProcessRowV256(ReadOnlySpan<byte> src, Span<byte> dst, in NoArgs args)
    {
        ref byte s = ref MemoryMarshal.GetReference(src);
        ref byte d = ref MemoryMarshal.GetReference(dst);
        int i = 0;
        for (; i + Vector256<byte>.Count <= src.Length; i += Vector256<byte>.Count)
            (~Vector256.LoadUnsafe(ref s, (nuint)i)).StoreUnsafe(ref d, (nuint)i);
        for (; i < src.Length; i++)
            dst[i] = (byte)(255 - src[i]);
    }
}
