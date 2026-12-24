using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

// The encoder's block kernels, each behind a dispatcher on HevcSimd.Width; every width gives the scalar path's integers.
// size is 4, 8, 16 or 32 and strides count entries. A block too narrow for a width takes the next narrower one.
internal static partial class HevcEncoderSimd
{
    // The block's first entry, once the span is known to hold its last one.
    private static ref T Block<T>(ReadOnlySpan<T> span, int stride, int size)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((stride * (size - 1)) + size, span.Length);
        return ref MemoryMarshal.GetReference(span);
    }

    // For a block that is written; the read-only form would hide the write from CA1517.
    private static ref T Block<T>(Span<T> span, int stride, int size)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((stride * (size - 1)) + size, span.Length);
        return ref MemoryMarshal.GetReference(span);
    }

    // Four 16-bit entries, in the lower half.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Row4<T>(ref T start)
        where T : unmanaged =>
        Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<T, byte>(ref start))).AsInt16();

    // Two rows of four 16-bit entries.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Rows4<T>(ref T start, int stride)
        where T : unmanaged =>
        Vector128
            .Create(
                Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<T, byte>(ref start)),
                Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<T, byte>(ref Unsafe.Add(ref start, stride)))
            )
            .AsInt16();
}
